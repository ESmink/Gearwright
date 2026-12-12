from pathlib import Path
import sys
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models.shaking_table import build
from graphics.review.lateral_drive_clearance import intersects, posed_boxes
from graphics.review.shaking_table import OPTIONS, table


class ShakingTableReviewTests(unittest.TestCase):
    def test_supply_side_reflects_the_whole_assembly_throughout_the_stroke(self):
        package = build()
        root = "assets/gearwright/shapes/block/shaking-table-"
        for mode in ("dry", "wet"):
            body = compile_shape(package.outputs[root+mode+".json"])
            mirrored = compile_shape(package.outputs[root+mode+"-mirrored.json"])
            for frame in (0, 3.5, 8, 16, 23.5, 32):
                front = {box[0]:box for box in posed_boxes(body, frame)}
                back = {box[0]:box for box in posed_boxes(mirrored, frame)}
                self.assertEqual(front.keys(), back.keys())
                for name, part in front.items():
                    # The occupied cells and feed positions stay fixed. Each cuboid's
                    # low and high Z bounds exchange sides around the block centre.
                    np.testing.assert_allclose(back[name][5], [*part[5][:2], 1-part[6][2]], atol=1e-8, err_msg=name)
                    np.testing.assert_allclose(back[name][6], [*part[6][:2], 1-part[5][2]], atol=1e-8, err_msg=name)

    def test_fine_deck_and_waste_gutter_discharge_into_separate_pockets(self):
        package = build()
        root = "assets/gearwright/shapes/block/shaking-table-"
        wet = compile_shape(package.outputs[root+"wet.json"])
        dry = {box[0] for box in posed_boxes(compile_shape(package.outputs[root+"dry.json"]), 0)}
        self.assertNotIn("carriage-deck-2-launder-flow", dry)
        self.assertIn("carriage-deck-2-launder-invert", dry)
        for frame in (0, 8, 16, 24):
            parts = {b[0]: b for b in posed_boxes(wet, frame)}
            bed = parts["carriage-deck-2-lining-1"]
            self.assertLess(bed[3][1, 0], -.06)  # Down the stroke
            self.assertLess(bed[3][1, 2], -.06)  # Across the stroke
            ridge = parts["carriage-deck-2-riffle-0"]
            # Project the end of the high-side channel onto the drawer.
            outlet = bed[2] + bed[3][:, 0]*bed[4][0]
            for name, x, z in (("concentrate", outlet[0], ridge[2][2]),
                               ("settling", *parts["carriage-spill-12.6-0"][2][[0, 2]])):
                pocket = parts[name+"-bed"]
                self.assertLess(pocket[5][0], x)
                self.assertLess(x, pocket[6][0])
                self.assertLess(pocket[5][2], z)
                self.assertLess(z, pocket[6][2])

    def test_both_vanilla_drop_points_and_chute_bore_land_on_fixed_feed_shoe(self):
        for option in OPTIONS:
            compiled = compile_shape(table(option, "hopper-chute"))
            parts = {box[0]: box for box in posed_boxes(compiled, 0)}
            sole = parts["feed-shoe-sole"]
            # The two pounders eject at local (+/- .25 * .999, .1, .8)
            # relative to the elevated block's horizontal centre.
            samples = [(4.8, 17.6, 8+sign*4*.999) for sign in (-1, 1)]
            samples.extend((x, 16, z) for x in (5, 11) for z in (5, 11))
            for x, y, z in samples:
                position = np.array((x, y, z))/16
                normal = sole[3][:, 1]
                distance = ((position-sole[2]) @ normal - sole[4][1])/normal[1]
                local = sole[3].T @ (position-[0, distance, 0]-sole[2])
                self.assertGreater(distance, 0)
                self.assertTrue(np.all(np.abs(local[[0, 2]]) < sole[4][[0, 2]]), (option, x, z))
            for seat in ("chute-seat-0", "chute-seat-1"):
                self.assertAlmostEqual(parts[seat][6][1]*16, 16)
            self.assertLess(parts["chute-seat-0"][6][2]*16, 5)
            self.assertGreater(parts["chute-seat-1"][5][2]*16, 11)

    def test_pin_tracks_shoe_and_moving_assembly_clears_fixed_hardware(self):
        for option in OPTIONS:
            compiled = compile_shape(table(option, "hopper-chute"))
            for frame in np.arange(0, 32, .5):
                boxes = posed_boxes(compiled, frame)
                by_name = {box[0]: box for box in boxes}
                np.testing.assert_allclose(by_name["crank-pin"][2][:2],
                                           by_name["carriage-pin-shoe-slider"][2][:2],
                                           atol=.004/16, err_msg=f"{option} at frame {frame}")
                moving = [b for b in boxes if b[0].startswith(("crank-", "carriage-"))]
                fixed = [b for b in boxes if not b[0].startswith(("crank-", "carriage-", "pour-"))]
                low, high = np.array([b[5] for b in fixed]), np.array([b[6] for b in fixed])
                for part in moving:
                    overlaps = np.all(np.minimum(high, part[6])-np.maximum(low, part[5]) > 1e-8, axis=1)
                    for idx in np.flatnonzero(overlaps):
                        self.assertFalse(intersects(part, fixed[idx]), (option, frame, part[0], fixed[idx][0]))


if __name__ == "__main__":
    unittest.main()
