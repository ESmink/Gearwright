"""Approved geometry, immutable map plane, partition ownership and runtime motion samples."""
from copy import deepcopy
import hashlib
from pathlib import Path
import sys
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / 'tools/graphics'))
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.cartography_table import build
from graphics.models.parts import cartography_table as runtime
from graphics.models.parts import cartography_arm as arm, cartography_direct as direct
from graphics.review.cartography_astra import posed_boxes


class CartographyRuntimeRigTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.approved = compile_shape(runtime.candidate_shape())
        cls.shapes = runtime.runtime_shapes()

    def test_promoted_geometry_matches_the_exact_approved_reference(self):
        self.assertEqual('4cf31102b6142a22b97336df9493fbe79c1524f9083ae594fce1b429cc7093ca',
                         hashlib.sha256(json_bytes(self.approved)).hexdigest())
        self.assertEqual(runtime.METADATA['reviewedAssemblySha256'],
                         hashlib.sha256(json_bytes(self.approved)).hexdigest())
        for name in ('cartography_table', 'cartography_direct', 'cartography_arm', 'cartography_gearbox', 'cartography_frame'):
            source = (ROOT / 'graphics/models/parts' / (name + '.py')).read_text()
            self.assertNotIn('from graphics.review', source)

    def test_runtime_pose_equations_reproduce_all_approved_joint_samples(self):
        for animation in self.approved['animations']:
            u, v = arm.TARGETS[animation['code'].removeprefix('stamp-')]
            for frame in np.linspace(0, animation['quantityframes'] - 1, 19):
                expected = evaluate_animation(animation, float(frame))
                actual = runtime.sampled_pose(float(frame), u, v)
                self.assertEqual(set(expected), set(actual))
                for name, pose in expected.items():
                    for prop, value in pose.items():
                        self.assertAlmostEqual(value, actual[name].get(prop, 0), places=7, msg=(name, prop, frame))

    def test_partition_faces_are_unique_and_inventory_is_really_parked(self):
        rendered = lambda shape: {e.name for e in shape.elements if e.faces}
        frame, mechanism, inventory = (rendered(self.shapes[name]) for name in ('frame', 'mechanism', 'inventory'))
        self.assertFalse(frame & mechanism)
        self.assertEqual(frame | mechanism, inventory)
        self.assertIn('chart-parchment', frame)
        self.assertIn('d-a-temporal-tooth-0', mechanism)
        self.assertIn('d-rear-frame-rail', frame)
        expected = {box[0]: box for box in posed_boxes(self.approved, 0, 'stamp-centre')}
        compiled = compile_shape(self.shapes['inventory'])
        compiled['animations'] = [{'code': 'park', 'quantityframes': 1, 'keyframes': [{'frame': 0, 'elements': {}}]}]
        for box in posed_boxes(compiled, 0, 'park'):
            np.testing.assert_allclose(box[2], expected[box[0]][2], atol=1e-8)
            np.testing.assert_allclose(box[3], expected[box[0]][3], atol=1e-8)

    def test_native_profile_carries_exact_authored_cam_support(self):
        compiled = compile_shape(self.shapes['mechanism'])
        self.assertEqual({'register', 'copy', 'release'}, {a['code'] for a in compiled['animations']})
        for animation in compiled['animations']:
            self.assertEqual(73, len(animation['keyframes']))
            for key in animation['keyframes']:
                t = key['frame'] / 72
                expected = .6 * t ** 3 * (10 + t * (-15 + 6 * t))
                self.assertAlmostEqual(expected, key['elements']['lift-platform']['offsetZ'], places=8)
        package = build()
        self.assertEqual({f'assets/gearwright/shapes/block/cartography-table-{kind}.json'
                          for kind in ('frame', 'mechanism', 'inventory')}, set(package.outputs))


if __name__ == '__main__':
    unittest.main()
