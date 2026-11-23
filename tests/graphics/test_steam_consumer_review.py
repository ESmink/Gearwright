import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools/graphics"))
sys.path.insert(0, str(ROOT))

from gearwright_graphics.compiler import compile_shape
from graphics.review.lateral_drive_clearance import posed_boxes
from graphics.review import steam_consumers as review
from graphics.models.parts.steam_consumers import COOKING_COIL, GRILLE_TUBES, TUBE_ROWS


def boxes_for(shape):
    return posed_boxes(dict(compile_shape(shape), animations=[{}]), 0)


class SteamConsumerReviewTests(unittest.TestCase):
    def assert_open(self, boxes, points):
        for p, q in zip(points, points[1:]):
            samples = np.linspace(p, q, 21) / 16
            for name, _, center, axes, half, _, _ in boxes:
                inside = np.all(abs((samples-center) @ axes) < half-1e-7, axis=1)
                self.assertFalse(np.any(inside), f"{name} blocks the route between {p} and {q}")

    def test_heat_exchangers_fit_flush_and_vent_into_the_room(self):
        for wall in (True, False):
            boxes = boxes_for(review.heater(wall))
            lows, highs = np.min([b[5] for b in boxes], axis=0), np.max([b[6] for b in boxes], axis=0)
            self.assertTrue(np.all(lows >= -1e-8) and np.all(highs <= 1+1e-8), (lows, highs))
            if wall:
                self.assertAlmostEqual(1, highs[2])
                self.assertGreater(lows[2], .6)
            else:
                self.assertAlmostEqual(0, lows[1])
                self.assertLess(highs[1], .4)
            for x in GRILLE_TUBES:
                route = [(8,0,8), (8,1.98,8), (8,1.98,3.5), (x,2.58,3.5),
                         (x,2.58,12), (x,5.1,12)]
                self.assert_open(boxes, [(x,z,16-y) for x,y,z in route] if wall else route)

    def test_five_cooker_sockets_connect_to_the_jacket_and_corner_exhaust(self):
        inputs = {"east": (16,8,8), "west": (0,8,8), "north": (8,8,0),
                  "south": (8,8,16), "floor": (8,0,8)}
        for face, inlet in inputs.items():
            boxes = boxes_for(review.brick_stove(connected=(face,)))
            self.assert_open(boxes, [inlet, (8,8,8), (3.05,8,3.2), *COOKING_COIL])
            self.assertEqual(4, sum(b[0].endswith("-plug") for b in boxes))
            self.assertEqual(4, sum("-rivet-" in b[0] for b in boxes))
            self.assertTrue(any(b[0].startswith("firebrick-plinth") for b in boxes))
        names = [b[0] for b in boxes_for(review.brick_stove(cutaway=True))]
        self.assertFalse(any(name.startswith("slotted-top") for name in names))
        self.assertTrue(any(name.startswith("copper-coil-run-") for name in names))

    def test_only_one_managed_decision_package_is_replaced(self):
        def write_scene(staging, root, game):
            staging.mkdir(parents=True)
        with tempfile.TemporaryDirectory() as directory, patch.object(review, "render_package", write_scene):
            root = Path(directory).resolve()
            current = review.build_review(root, None)
            self.assertEqual(root / "generated/steam-consumers-review/current", current)
            (current / "stale").touch()
            review.build_review(root, None)
            self.assertEqual([current], list(current.parent.iterdir()))
            self.assertFalse((current / "stale").exists())
            self.assertFalse((root / "assets").exists())
            decision = json.loads((current / ".gearwright-review.json").read_text())["decision"]
            self.assertTrue(decision["runtimePromotion"])
            self.assertEqual(("approved", review.GRILLE, review.BOLTED),
                             (decision["status"], decision["heater"], decision["cooker"]))
            self.assertTrue(decision["newTop"]["runtimePromotion"])
            self.assertEqual(review.CROSS_SLOTS, decision["newTop"]["candidate"])

    def test_cross_slotted_grate_exposes_the_copper_coil_and_supports_the_vanilla_pot(self):
        boxes = boxes_for(review.brick_stove(connected=("floor",)))
        self.assertFalse(any(b[0].startswith("pot-stop") for b in boxes))
        surface = [(b[5]*16,b[6]*16) for b in boxes if b[0].startswith("slotted-top")]
        area = sum((hi[0]-lo[0])*(hi[2]-lo[2]) for lo,hi in surface)
        self.assertGreater(1-area/(13.2**2), .60)
        # The installed pot's six-by-six base rests at height 11.2. Check contact in every quadrant.
        for x in (5,8):
            for z in (5,8):
                contact = sum(max(0,min(hi[0],x+3)-max(lo[0],x))*max(0,min(hi[2],z+3)-max(lo[2],z))
                              for lo,hi in surface if abs(hi[1]-11.2) < 1e-6)
                self.assertGreater(contact, 1)
        for x in (3.43,6.48,9.53,12.58):
            for z in TUBE_ROWS:
                at = [b for b in boxes if b[5][0]*16 < x < b[6][0]*16 and b[5][2]*16 < z < b[6][2]*16]
                self.assertIn("copper-coil", max(at,key=lambda b:b[6][1])[0])


if __name__ == "__main__":
    unittest.main()
