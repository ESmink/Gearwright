"""Check the reviewed boiler dimensions, configurable ports and engine linkage."""

from pathlib import Path
from itertools import combinations
import json
import sys
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.review.lateral_drive_clearance import posed_boxes
from graphics.review.steam_workshop import (
    BOILER_STATES, boiler, boiler_performance, charge_life_at_draw, engine, firing_cost, kettle_rectangles,
)


class SteamWorkshopReviewTests(unittest.TestCase):
    def test_dished_jackets_close_at_every_corner_and_leave_full_height_flues(self):
        folder = ROOT/"assets/gearwright/shapes/block/steam"
        for size in (1,2):
            for height in (1,2):
                doc = json.loads((folder/f"kettle-ceramic-clad-{size}-{height}.json").read_bytes())
                boxes = posed_boxes(dict(doc,animations=[{}]),0)
                lo,hi = (np.array([box[i] for box in boxes]) for i in (5,6))
                for x in range(size):
                    for z in range(size):
                        self.assertFalse(np.any((lo[:,0]<x+.5)&(hi[:,0]>x+.5)&
                                                (lo[:,2]<z+.5)&(hi[:,2]>z+.5)), "blocked flue")
                # No intermediate tube sheet, roof or floor through the water space.
                centerline = ((lo[:,0] < .4*size)&(hi[:,0] > .4*size)&
                              (lo[:,2] < .41*size)&(hi[:,2] > .41*size))
                self.assertFalse(np.any(centerline & (lo[:,1]>.04) & (hi[:,1]<height-.02)))
                # Cast outwards from inside the jacket at multiple heights, including every corner.
                skin = np.array([not any(s in b[0] for s in ("exchanger","outlet","rivet")) for b in boxes])
                for y in np.linspace(.04,height-.002,47):
                    at = skin & (lo[:,1]<=y) & (hi[:,1]>=y)
                    for angle in np.arange(0,360,5)+.5:
                        ray = np.array([np.cos(np.radians(angle)),np.sin(np.radians(angle))])
                        near = (lo[at][:,[0,2]]-size/2)/ray
                        far = (hi[at][:,[0,2]]-size/2)/ray
                        hits = np.minimum(near,far).max(axis=1) <= np.maximum(near,far).min(axis=1)
                        self.assertTrue(np.any(hits & (np.maximum(near,far).min(axis=1)>0)),
                                        (size,height,y,angle))

    def test_ceramic_courses_follow_world_height_on_each_face(self):
        from gearwright_graphics.geometry import triangles
        folder = ROOT/"assets/gearwright/shapes/block/steam"
        doc = json.loads((folder/"kettle-ceramic-clad-2-2.json").read_bytes())
        normals = set()
        for tri in triangles(doc):
            if tri.texture != "refractory" or abs(tri.normal[1])>.01:
                continue
            normals.add(tuple(tri.normal.round().astype(int)))
            # One block of height spans exactly one tile. Each patch meets the next at the same stripe.
            phase = tri.uvs[:,1] - tri.vertices[:,1]
            np.testing.assert_allclose(phase,np.rint(phase),atol=1e-6)
        self.assertEqual(normals,{(-1,0,0),(1,0,0),(0,0,1),(0,0,-1)})

    def test_runtime_hearth_keeps_a_single_grate_and_seats_the_boiler_on_it(self):
        folder = ROOT/"assets/gearwright/shapes/block/steam"
        def boxes(name):
            shape = json.loads((folder/(name+".json")).read_bytes())
            return posed_boxes(dict(shape,animations=[{}]),0)
        floor = boxes("hearth-cold")
        for a,b in combinations(floor,2):
            overlap = np.minimum(a[6],b[6])-np.maximum(a[5],b[5])
            self.assertFalse(np.all(overlap>1e-7),(a[0],b[0]))
        def grate(state):
            return {b[0]:(tuple(b[5]),tuple(b[6])) for b in state if b[0].startswith("heating-grate-")}
        self.assertEqual(7,len(grate(floor)))
        self.assertEqual(grate(floor),grate(boxes("hearth-bed")))
        self.assertEqual(grate(floor),grate(boxes("hearth-loaded")))
        self.assertTrue(all(abs(hi[1]-1)<1e-7 for _,hi in grate(floor).values()))
        for finish in ("copper","riveted-iron","ceramic-clad"):
            for size in (1,2):
                for height in (1,2):
                    shell = boxes(f"kettle-{finish}-{size}-{height}")
                    sole = [b[5][1] for b in shell if b[0].startswith("vessel-sole-")]
                    np.testing.assert_allclose(sole,0,atol=1e-7)
                    self.assertTrue(sole and not any("foot-seam" in b[0] for b in shell))

    def test_starter_and_merged_floors_have_one_grate_per_cell_and_only_perimeter_walls(self):
        for state, size in (("starter", (1,1,1)), ("assembly", (2,2,1)), ("tall", (2,2,2))):
            self.assertEqual(size, BOILER_STATES[state])
            nx, nz, levels = size
            boxes = posed_boxes(dict(compile_shape(boiler(state)), animations=[{}]), 0)
            grates = [box[2] for box in boxes if box[0].endswith("-hearth")]
            self.assertEqual({(x+.5,z+.5) for x in range(nx) for z in range(nz)},
                             {(p[0],p[2]) for p in grates})
            self.assertEqual(1, sum(b[0].endswith("-door") for b in boxes))
            for name, _, _, _, _, lo, hi in boxes:
                if name.startswith("merged-firebox-") and "-brickwork" in name:
                    self.assertTrue(hi[0] <= .1 or hi[2] <= .1 or lo[0] >= nx-.1 or lo[2] >= nz-.1, name)
            self.assertLess(max(b[6][1] for b in boxes), levels+1.05)
            self.assertGreater(max(b[6][1] for b in boxes), levels+.9)
            # There is no lid or floor where the two boiler courses meet.
            horizontal = [b for b in boxes if "-bottom-" in b[0] or "-lid-" in b[0]]
            self.assertTrue(all(b[2][1] < 1.05 or b[2][1] > 1+levels-.1 for b in horizontal))

    def test_wrench_swaps_the_inlet_and_outlet_on_the_same_blocks(self):
        for state, expected_x in (("assembly", (.5,1.5)), ("ports-swapped", (1.5,.5))):
            boxes = posed_boxes(dict(compile_shape(boiler(state)), animations=[{}]), 0)
            for mode, x in zip(("water","steam"), expected_x):
                ring = [b[2] for b in boxes if f"-port-{mode}-" in b[0]]
                self.assertEqual(8, len(ring))
                np.testing.assert_allclose(np.mean(ring, axis=0), (x,1.5,.6/16))

    def test_shape_tradeoffs_with_four_lit_fireboxes(self):
        compact, long, tall = (boiler_performance(*BOILER_STATES[key]) for key in ("compact","long","tall"))
        self.assertEqual({4}, {p["fireboxes"] for p in (compact,long,tall)})
        self.assertEqual(long, boiler_performance(4,1,1))
        self.assertLess(long["warmupHours"], compact["warmupHours"])
        self.assertEqual([500,400,300], [p["steamPerHour"] for p in (long,compact,tall)])
        self.assertGreater(tall["warmupHours"], compact["warmupHours"])
        half_full = boiler_performance(2,2,2,fill=.5)
        self.assertEqual(compact["warmupHours"], half_full["warmupHours"])
        self.assertEqual(tall["steamPerHour"], half_full["steamPerHour"])
        self.assertEqual(2*compact["reserveLitres"], tall["reserveLitres"])
        self.assertAlmostEqual(9.6, tall["reserveLitres"]/(350-tall["steamPerHour"]))
        yields = []
        for p in (long,compact,tall):
            rate = p["steamPerHour"]/p["fireboxes"]
            yields.append(24*rate*charge_life_at_draw(p,rate))
        np.testing.assert_allclose(yields, [4000,4800,5400])
        large = boiler_performance(4,4,1)
        self.assertLess(large["steamPerHour"]/16, compact["steamPerHour"]/4)
        self.assertGreater(large["reserveLitres"]/16, compact["reserveLitres"]/4)
        self.assertLess(large["workCost"], compact["workCost"])
        for size in ((0,4,1), (3,0,2), (3,4,3)):
            with self.assertRaises(ValueError):
                boiler_performance(*size)

    def test_a_second_row_merges_the_kettles_without_occupying_missing_tiles(self):
        line = {(0,z) for z in range(4)}
        self.assertEqual([(0,z,1,1) for z in range(4)], list(kettle_rectangles(line)))
        self.assertEqual([(0,0,2,4)], list(kettle_rectangles(line | {(1,z) for z in range(4)})))
        self.assertEqual([(0,0,2,2),(0,2,1,1),(0,3,1,1)], list(kettle_rectangles(line | {(1,0),(1,1)})))
        boxes = posed_boxes(dict(compile_shape(boiler("long")), animations=[{}]), 0)
        self.assertEqual(4,sum(b[0].endswith("-hearth") for b in boxes))
        self.assertEqual(4,sum(b[0].endswith("-fuel-bed") for b in boxes))

    def test_starter_has_separate_accessible_water_and_steam_faces(self):
        boxes = posed_boxes(dict(compile_shape(boiler("starter")), animations=[{}]), 0)
        for mode, expected in (("water", (.5,1.5,.6/16)), ("steam", (.6/16,1.5,.5))):
            ring = [b[2] for b in boxes if f"-port-{mode}-" in b[0]]
            self.assertEqual(8, len(ring))
            np.testing.assert_allclose(np.mean(ring, axis=0), expected)

    def test_same_water_demand_has_distinct_material_and_draft_costs(self):
        copper, clad, iron = (boiler_performance(2,2,1,key) for key in ("copper","ceramic-clad","riveted-iron"))
        for draw, days in ((0,12),(25,16/3),(100,2),(200,12/11)):
            self.assertAlmostEqual(days, charge_life_at_draw(copper, draw))
        self.assertEqual(0, firing_cost(copper, 48, 0, 0, 0))
        self.assertGreater(clad["warmupHours"], copper["warmupHours"])
        self.assertGreater(charge_life_at_draw(clad,100), charge_life_at_draw(copper,100))
        self.assertLess(charge_life_at_draw(iron,100), charge_life_at_draw(copper,100))
        self.assertGreater(iron["workingGaugeKPa"], copper["workingGaugeKPa"])
        self.assertGreater(iron["reserveLitres"], copper["reserveLitres"])
        # A hot top-up costs only its remaining temperature rise; transferring stored steam costs no work.
        cold = firing_cost(copper,1,80,1,4)
        hot = firing_cost(copper,1,20,1,4)
        self.assertLess(hot, cold)
        self.assertAlmostEqual(cold, firing_cost(copper,.3,80,0,4) + firing_cost(copper,.7,0,1,4))

    def test_twin_cylinder_rods_follow_the_journals_and_stay_in_the_bores(self):
        shape = compile_shape(engine("twin-cylinder"))
        for frame in np.arange(0, 60.5, .5):
            boxes = {box[0]: box for box in posed_boxes(shape, frame)}
            throws = []
            for unit in (1, 2):
                prefix = f"unit-{unit}-"
                journal = boxes[prefix+"crank-journal"][2] * 16
                throws.append(journal[1:] - (8,8))
                piston = prefix+"cylinder-piston-"
                eye = (boxes[piston+"big-end-0"][2] + boxes[piston+"big-end-4"][2]) * 8
                # Between six-degree authored poses, interpolation is nearly linear.
                np.testing.assert_allclose(eye, journal, atol=.006, err_msg=f"unit {unit}, frame {frame}")
                rod_axis = boxes[piston+"rod"][3][:,2]
                head = boxes[piston+"piston-head-2-0-0"][2] * 16
                pivot = np.array([8 + (unit-1)*16, 8, 26])
                distance = (head-pivot) @ rod_axis
                np.testing.assert_allclose(head-pivot, distance*rod_axis, atol=1e-6)
                self.assertGreater(distance-.32, -9.7)
                self.assertLess(distance+.32, .7)
            self.assertAlmostEqual(float(throws[0] @ throws[1]), 0, places=5)
