"""Verify modular crank seating and the review-only engine assembly."""

import json
from itertools import product
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models.parts.modular_steam_engine import BORES, FINISHES, STROKES
from graphics.review.lateral_drive_clearance import posed_boxes
from graphics.review.modular_steam_engine import (
    DESIGNS, WEB, MIXED, REVIEW, SCENES, build_review, engine_shape,
)


class ModularSteamEngineReviewTests(unittest.TestCase):
    def test_all_craftable_sizes_have_inventory_models_and_the_approved_mount(self):
        assets = ROOT/"assets/gearwright"
        shapes = assets/"shapes/block/steam"
        def document(path):
            return json.loads(path.read_bytes())
        def ends(state):
            return {b[0]:b for b in posed_boxes(state,12.5)}
        recipes = document(assets/"recipes/grid/modular-steam-engine.json")
        outputs = set()
        for recipe in recipes:
            output = recipe["output"]["code"]
            for ingredient in recipe["ingredients"].values():
                if "name" in ingredient:
                    outputs.update(output.replace("{bore}",bore) for bore in ingredient["allowedVariants"])
                    break
            else:
                outputs.add(output)
        for blockcode,example in (("steamshaft","*-we"),("steamcylinder","*-south"),("steamreceiver","*-south")):
            definition = document(assets/f"blocktypes/{blockcode}.json")
            for tab in ("gearwright","general"):
                self.assertIn(example,definition["creativeinventory"][tab])
        for stroke,bore,finish in product(STROKES,BORES,FINISHES):
            self.assertIn(f"gearwright:steamcylinder-{stroke}-{bore}-{finish}-south",outputs)
            self.assertTrue((shapes/f"cylinder-{stroke}-{bore}-{finish}.json").is_file())
        shaft = ends(document(shapes/"shaft-standard.json"))
        body = ends(document(shapes/"cylinder-standard-standard-bronze.json"))
        reference = ends(compile_shape(engine_shape(WEB,"starter")))
        for name,box in reference.items():
            if name in shaft:
                placed=shaft[name][2]
            else:
                placed=body["mount-"+name][2]+(0,0,1)
            np.testing.assert_allclose(placed,box[2],atol=1e-8)

    def test_mixed_strokes_share_a_phase_reference_and_rods_stay_seated(self):
        for design in DESIGNS:
            shape = compile_shape(engine_shape(design, "mixed"))
            travel = [[], []]
            for frame in np.arange(0, 60.1, .5):
                boxes = {b[0]: b for b in posed_boxes(shape, frame)}
                pins = []
                for i, spec in enumerate(MIXED):
                    bay = f"bay-{i+1}-"
                    piston = bay+"trunnion-barrel-piston-"
                    pin = boxes[bay+"shaft-mount-crank-journal"][2]*16
                    pins.append(pin[1:] - (8,8))
                    self.assertAlmostEqual(np.linalg.norm(pins[-1]), spec.throw, places=6)
                    eye = (boxes[piston+"rod-eye-0"][2] + boxes[piston+"rod-eye-4"][2])*8
                    np.testing.assert_allclose(pin, eye, atol=.006)
                    axis = boxes[piston+"rod"][3][:,2]
                    head = boxes[piston+"piston-head-row-0"][2]*16
                    displacement = head - (8+16*i,8,26)
                    stroke_pos = displacement @ axis
                    np.testing.assert_allclose(displacement, axis*stroke_pos, atol=1e-7)
                    self.assertGreater(stroke_pos-.32, -9.30)
                    self.assertLess(stroke_pos+.32, .70)
                    travel[i].append(stroke_pos)
                self.assertAlmostEqual(pins[0] @ pins[1], 0, places=6)
            np.testing.assert_allclose(np.ptp(travel,axis=1), [2*spec.throw for spec in MIXED])
            np.testing.assert_allclose(np.array(travel)[:,0], np.array(travel)[:,-1])

    def test_bare_and_fitted_shafts_join_at_the_axle_centerline(self):
        for design in DESIGNS:
            empty = {b[0]: b for b in posed_boxes(compile_shape(engine_shape(design,"shaft")), 9)}
            axle = empty["bay-1-shaft-mount-crank-through-shaft"]
            np.testing.assert_allclose(axle[2], (.5,.5,.5))
            np.testing.assert_allclose([axle[5][0],axle[6][0]], [0,1])
            twin = {b[0]: b for b in posed_boxes(compile_shape(engine_shape(design,"mixed")), 9)}
            for index in (1,2):
                left = twin[f"bay-{index}-shaft-mount-crank-left-shaft"]
                right = twin[f"bay-{index}-shaft-mount-crank-right-shaft"]
                np.testing.assert_allclose([left[5][0],right[6][0]], [index-1,index])
                np.testing.assert_allclose([left[2][1:],right[2][1:]], [[.5,.5],[.5,.5]])
            self.assertFalse(any("piston" in key for key in empty))

    def test_bore_material_and_neighbour_leave_the_first_throw_alone(self):
        shape = compile_shape(engine_shape(WEB,"starter"))
        animation = shape["animations"][0]["keyframes"]
        for state in ("iron","ceramic","wide","compound"):
            other = compile_shape(engine_shape(WEB,state))
            for reference,frame in zip(animation,other["animations"][0]["keyframes"], strict=True):
                for joint,values in reference["elements"].items():
                    self.assertEqual(values,frame["elements"][joint])
        def body(state):
            return {b[0]: b for b in posed_boxes(compile_shape(engine_shape(WEB,state)),0)}
        standard, wide, clad = map(body, ("starter","wide","ceramic"))
        self.assertGreater(wide["bay-1-trunnion-barrel-shell-0"][4][0],
                           standard["bay-1-trunnion-barrel-shell-0"][4][0])
        self.assertIn("bay-1-trunnion-barrel-jacket-0", clad)
        self.assertNotIn("bay-1-trunnion-barrel-jacket-0", standard)

    def test_packing_clears_the_diagonal_flats_of_each_bore(self):
        boxes = {b[0]: b for b in posed_boxes(compile_shape(engine_shape(WEB,"mixed")), 8.75)}
        for i,spec in enumerate(MIXED):
            prefix = f"bay-{i+1}-trunnion-barrel-piston-piston-head-row-"
            center = boxes[prefix+"0"][2]
            for name, _, location, axes, half, *_ in boxes.values():
                if not name.startswith(prefix):
                    continue
                x,y,_ = np.abs(axes.T @ (location-center))*16 + half*16
                self.assertLess(max(x,y,(x+y)/np.sqrt(2)), spec.bore_radius)

    def test_static_review_pose_is_already_assembled(self):
        for design in DESIGNS:
            shape = compile_shape(engine_shape(design,"mixed"))
            static = posed_boxes(dict(shape, animations=[{}]), 0)
            moving = posed_boxes(shape, 0)
            for base,start in zip(static,moving,strict=True):
                self.assertEqual(base[0],start[0])
                np.testing.assert_allclose(base[2],start[2],atol=1e-9)
                np.testing.assert_allclose(base[3],start[3],atol=1e-9)

    def test_receiver_joins_exhaust_to_second_live_inlet(self):
        boxes = posed_boxes(compile_shape(engine_shape(WEB,"compound")), 0)
        def bounds(prefix):
            group = [b for b in boxes if b[0].startswith(prefix)]
            return np.min([b[5] for b in group], axis=0)*16, np.max([b[6] for b in group], axis=0)*16
        self.assertAlmostEqual(bounds("interstage-feed-run-0-")[0][1], bounds("bay-1-vent-lip-")[1][1])
        self.assertAlmostEqual(bounds("interstage-feed-run-3-")[1][0], bounds("receiver-head-15-")[0][0])
        self.assertAlmostEqual(bounds("interstage-delivery-run-0-")[0][0], bounds("receiver-head-21.8-")[1][0])
        low,high = bounds("interstage-delivery-run-2-")
        inlet_low,inlet_high = bounds("bay-2-union-face-")
        self.assertAlmostEqual(low[2], inlet_high[2])
        np.testing.assert_allclose((low+high)[:2]/2, (inlet_low+inlet_high)[:2]/2)

    def test_fixed_managed_package_contains_approved_design_and_all_poses(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp).resolve()
            current = root/REVIEW/"current"
            current.mkdir(parents=True)
            (current/"old.txt").write_text("previous package", encoding="utf-8")
            self.assertEqual(build_review(root,None), current)
            self.assertEqual({current}, set(current.parent.iterdir()))
            self.assertFalse((current/"old.txt").exists())
            self.assertFalse((root/"assets").exists())
            manifest = json.loads((current/".gearwright-review.json").read_bytes())
            self.assertEqual(manifest["managedPath"], (REVIEW/"current").as_posix())
            self.assertEqual(manifest["candidates"], [WEB])
            self.assertEqual(manifest["decision"], {"status":"approved","candidate":WEB,"runtimePromotion":True})
            for design in DESIGNS:
                self.assertEqual(set(manifest["states"][design]), set(SCENES))
                for state in SCENES:
                    data = json.loads((current/design/(state+".shape.json")).read_bytes())
                    self.assertEqual(data["animations"][0]["code"], "run")
                    self.assertEqual([k["frame"] for k in data["animations"][0]["keyframes"]],list(range(61)))
