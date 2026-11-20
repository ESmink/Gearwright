"""Safety and motion contracts for the review-only tournament finalists."""
from __future__ import annotations

import json
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / 'tools/graphics'))

from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.reviewer import ReviewCatalog
from graphics.review.cartography_table import FINALISTS, audit, build_review, entrant, intersects, posed_boxes


class CartographyReviewTests(unittest.TestCase):
    def test_rebuild_replaces_one_managed_catalog_without_runtime_outputs(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            managed = build_review(root)
            (managed / 'stale.shape.json').write_text('{}')
            rebuilt = build_review(root)
            self.assertEqual(managed.resolve(), rebuilt.resolve())
            self.assertFalse((rebuilt / 'stale.shape.json').exists())
            self.assertFalse((root / 'assets').exists())
            self.assertFalse((managed.parent / '.current-build').exists())
            self.assertFalse((managed.parent / '.current-old').exists())
            catalog = ReviewCatalog(root, managed)
            self.assertEqual(set(FINALISTS), {c['id'] for c in catalog.candidates})
            manifest = json.loads((managed / '.gearwright-review.json').read_text())
            self.assertFalse(manifest['decision']['runtimePromotion'])
            self.assertEqual('awaiting-maintainer', manifest['decision']['status'])

    def test_finalists_clear_frame_and_each_other_during_complete_cycles(self):
        for candidate in FINALISTS:
            with self.subTest(candidate=candidate):
                report = audit(candidate, step=5)
                self.assertEqual([], report['collisions'])
                low, high = np.array(report['boundsUnits'])
                self.assertTrue(np.all(low >= -1e-5), report['boundsUnits'])
                self.assertTrue(np.all(high <= (32, 32, 16)), report['boundsUnits'])
                self.assertGreaterEqual(report['seconds'], 40)
                self.assertLessEqual(report['seconds'], 60)

    def test_visible_parts_animate_and_loop_without_named_pose_jump(self):
        for candidate in FINALISTS:
            compiled = compile_shape(entrant(candidate).candidate_shape())
            quantity = compiled['animations'][0]['quantityframes']
            start = {b[0]: b for b in posed_boxes(compiled, 0)}
            finish = {b[0]: b for b in posed_boxes(compiled, quantity - 1)}
            changed = False
            for frame in (quantity / 4, quantity / 2, quantity * 3 / 4):
                for box in posed_boxes(compiled, frame):
                    if box[1] != '__static__' and not np.allclose(box[2], start[box[0]][2]):
                        changed = True
            self.assertTrue(changed, 'survey must move visible parts')
            for name, box in start.items():
                # Identical named cuboids at both endpoints, not just a wheel's
                # symmetric silhouette hiding a discontinuous joint transform.
                np.testing.assert_allclose(box[2], finish[name][2], atol=1e-6, err_msg=name)
                np.testing.assert_allclose(box[3], finish[name][3], atol=1e-6, err_msg=name)

    def test_obb_check_distinguishes_real_penetration_from_contact(self):
        axes, half = np.eye(3), np.array((.5, .5, .5))
        def box(x):
            center = np.array((x, 0, 0))
            return ('box', 'moving', center, axes, half, center - half, center + half)
        self.assertFalse(intersects(box(0), box(1)))
        self.assertTrue(intersects(box(0), box(.99)))
        self.assertFalse(intersects(box(0), box(2)))

    def test_record_drawer_has_a_static_support_path_to_a_foot(self):
        compiled = compile_shape(entrant('a-drafting').candidate_shape())
        boxes = {b[0]: b for b in posed_boxes(compiled, 0) if b[1] == '__static__'}
        # Construction joints may meet exactly, so expand by a tiny tolerance
        # before the separating-axis check. This still rejects visible gaps.
        def expanded(box):
            result = list(box)
            result[4] = result[4] + 1e-6
            return tuple(result)
        reached, pending = {'register-drawer'}, ['register-drawer']
        while pending:
            current = expanded(boxes[pending.pop()])
            for name, other in boxes.items():
                if name not in reached and intersects(current, expanded(other)):
                    reached.add(name)
                    pending.append(name)
        self.assertTrue({'left-foot', 'right-foot'} & reached,
            'Record storage must be physically supported by the frame, not suspended in air')


if __name__ == '__main__':
    unittest.main()
