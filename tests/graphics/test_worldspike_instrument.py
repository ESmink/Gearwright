"""Approved flat gear insert, vanilla shaft profile, and six material inlays."""
import json
from copy import copy
from dataclasses import replace
import math
from pathlib import Path
import unittest
import numpy as np
from PIL import Image

from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.model import Vec3
from graphics.models.parts.worldspike_instrument import GROUPS, STOPS, build_shape
from graphics.review.cartography_astra import penetration, posed_boxes


ROOT = Path(__file__).resolve().parents[2]


class WorldspikeInstrumentTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.fitted = build_shape(review=True)
        cls.empty = build_shape(fitted=False)

    def test_reloading_replaces_only_the_gear(self):
        loaded = {e.name for e in self.fitted.elements}
        empty = {e.name for e in self.empty.elements}
        self.assertFalse(empty-loaded)
        self.assertEqual(loaded-empty, {e.name for e in self.fitted.elements
                                      if e.name.startswith(("gear-lattice-", "strike-temporal-gear"))})
        compiled = compile_shape(self.fitted)
        for frame,lift in ((0,0),(50,9),(100,18)):
            boxes = {b[0]: b for b in posed_boxes(compiled,frame,"charge-travel")}
            self.assertAlmostEqual(boxes["gear-lattice-cross-1"][5][1]*16, 3+lift)
            self.assertAlmostEqual(boxes["strike-holder"][5][1]*16, 4.12+lift)
            self.assertAlmostEqual(boxes["ground-shoe"][6][1]*16,3)
        self.assertTrue(all(f.texture!="#temporal" for e in self.empty.elements for f in e.faces.values()))

    def test_working_screw_lead_matches_one_hour_of_native_axle_travel(self):
        clip = next(a for a in compile_shape(self.fitted)["animations"] if a["code"] == "charge-travel")
        full = evaluate_animation(clip,100)
        self.assertAlmostEqual(math.radians(full["shaft-0"]["rotationX"]),3600*5)
        turns = -full["lifting-screw"]["rotationY"]/360
        pieces = {e.name:e for e in self.fitted.elements}
        lead = pieces["screw-thread-48"].from_.y - pieces["screw-thread-0"].from_.y
        self.assertAlmostEqual(lead*turns,full["striker"]["offsetY"])
        self.assertEqual(pieces["screw-thread-0-1"].rotation.y,180)
        for side in (-1,1):
            jaw = pieces[f"jaw-body-{side}"]
            for j in range(2):
                pad = pieces[f"nut-lug-{j}-{side}"]
                self.assertGreater(pad.from_.y,jaw.from_.y)
                self.assertLess(pad.to.y,jaw.to.y)

    def test_axle_and_dial_match_their_visible_controls(self):
        parts=[e for e in self.fitted.elements if e.name.startswith("input-wood-")]
        self.assertEqual({(e.from_.y,e.from_.z,e.to.y,e.to.z) for e in parts},
                         {(-1,-2,1,2), (1,-1,2,1), (-2,-1,-1,1)})
        self.assertTrue(all(e.from_.x==0 and e.parent=="shaft-0" for e in parts))
        detents = {e.name for e in self.fitted.elements if e.name.startswith("detent-") and e.pivot}
        self.assertEqual(detents, {f"detent-{i}{suffix}" for i in range(len(STOPS)) for suffix in ("","-rear")})
        for i, members in enumerate(GROUPS.values()):
            chips=[e for e in self.fitted.elements if e.name.startswith(f"inlay-{i}-")]
            self.assertEqual({f.texture[1:] for e in chips for f in e.faces.values()},set(members))
        for asset in ("ground-surveyor","ground-surveyor-oriented"):
            bindings=json.loads((ROOT/f"assets/gearwright/blocktypes/{asset}.json").read_text())["textures"]
            self.assertTrue(all(bindings[k]["base"]==t.location for k,t in self.fitted.textures.items()))
        for stop in STOPS:
            with Image.open(ROOT/f"assets/gearwright/textures/gui/worldspike/{stop}.png") as face:
                self.assertEqual(face.size,(1016,586))
                self.assertEqual(face.getpixel((0,0))[3],0)

    def test_ground_dial_has_two_sights_and_one_handle_at_every_stop(self):
        shape = copy(self.fitted)
        for stop in range(len(STOPS)):
            angle = 90 - 180 * (stop + .5) / len(STOPS)
            shape.elements = [replace(e,rotation=Vec3(0,angle,0)) if e.name == "selector-lever"
                              else e for e in self.fitted.elements]
            boxes = {b[0]: b for b in posed_boxes(compile_shape(shape),100,"charge-travel")}
            self.assertNotIn("station-post", boxes)
            self.assertNotIn("station-foot", boxes)
            self.assertNotIn("oxblood-grip-rear", boxes)
            self.assertAlmostEqual(boxes["selector-sole"][5][1],boxes["bed-tie-5"][6][1])
            self.assertAlmostEqual(boxes["fan-stave-10"][5][1],boxes["selector-sole"][6][1])
            self.assertAlmostEqual(boxes["fan-stave-10"][5][2],boxes["fan-lining-10"][6][2])
            self.assertAlmostEqual(boxes["fan-stave-10"][6][2],boxes["fan-lining-10-rear"][5][2])
            self.assertGreater((boxes["fan-stave-10"][6][2]-boxes["fan-stave-10"][5][2])*16,3)
            tips = []
            for suffix in ("","-rear"):
                sample = boxes[f"sample-brass-{stop}{suffix}"]
                ring = [boxes[f"sight-bezel-{i}{suffix}"] for i in range(8)]
                center = sum(b[2] for b in ring) / len(ring)
                self.assertAlmostEqual(center[0], sample[2][0])
                self.assertAlmostEqual(center[1], sample[2][1])
                if suffix:
                    self.assertGreater(min(b[5][2] for b in ring),sample[6][2])
                else:
                    self.assertLess(max(b[6][2] for b in ring),sample[5][2])
                fork = boxes["lever-fork"+suffix]
                tips.append(fork[2]+fork[3][:,2]*(fork[4][2]-.12/16))
            np.testing.assert_allclose(tips[0],tips[1],atol=1e-7)
            socket = boxes["handle-ferrule"]
            self.assertTrue((np.abs(socket[3].T @ (tips[0]-socket[2])) < socket[4]).all())
            body_radius = boxes["fan-stave-10"][6][1] * 16 - 3.36
            socket_radius = np.linalg.norm(tips[0]-boxes["selector-through-spindle"][2])*16
            self.assertGreater(socket_radius,body_radius)
            self.assertLess(socket_radius-body_radius,2)

            moving = [b for name,b in boxes.items() if name.startswith(
                ("sight-bezel-","sight-lip-","lever-spine","lever-shank","lever-fork","handle-ferrule","oxblood-grip"))]
            hardware = [b for name,b in boxes.items() if name.startswith(
                ("arbor-","bearing-","journal-","worm-","wheel-","station-tread-","ground-shoe","fan-stave-"))]
            for arm in moving:
                for part in hardware:
                    if (arm[5]<part[6]).all() and (part[5]<arm[6]).all():
                        self.assertAlmostEqual(penetration(arm,part),0,msg=f"Stop {stop}: {arm[0]} touches {part[0]}")
