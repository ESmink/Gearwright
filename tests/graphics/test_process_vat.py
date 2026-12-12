from pathlib import Path
import sys
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models.process_vat import vat
from graphics.review.lateral_drive_clearance import intersects, posed_boxes


class ProcessVatTests(unittest.TestCase):
    def test_external_axle_and_pipe_meet_the_block_faces(self):
        boxes = {part[0]: part for part in posed_boxes(compile_shape(vat()), 0)}
        shaft = boxes["line-shaft-stub"]
        np.testing.assert_allclose(shaft[2][:2], [.5, 1.5])
        self.assertAlmostEqual(shaft[6][2], 1)
        flange = [part for key, part in boxes.items() if key.startswith("steam-union-")]
        self.assertEqual(len(flange), 8)
        np.testing.assert_allclose(np.mean([part[2][1:] for part in flange], axis=0), [.5, .5])
        for panel in flange:
            self.assertAlmostEqual(panel[5][0], 0)

    def test_rotating_blades_stay_inside_the_inner_kettle(self):
        compiled = compile_shape(vat())
        centers = []
        for frame in (0, 4, 8, 12, 16, 20, 24, 28, 32):
            boxes = posed_boxes(compiled, frame)
            blades = [part for part in boxes if "-blade-" in part[0]]
            kettle = [part for part in boxes if part[0].endswith("-inner-kettle")]
            self.assertEqual((len(blades), len(kettle)), (6, 12))
            self.assertFalse(any(intersects(blade, wall) for blade in blades for wall in kettle))
            centers.append(blades[0][2])
        self.assertGreater(np.linalg.norm(centers[0]-centers[2]), .2)
        np.testing.assert_allclose(centers[-1], centers[0], atol=1e-8)
