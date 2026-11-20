"""Variable waypoint reach, source transmission and review geometry checks."""
from __future__ import annotations

from copy import deepcopy
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / 'tools/graphics'))

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.reviewer import ReviewCatalog
from graphics.review import cartography_astra_arm as arm
from graphics.review.cartography_astra import paper_projection, penetration, posed_boxes


class CartographyAstraArmReviewTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.design = arm.arm_geometry()
        cls.compiled = compile_shape(cls.design.shape)

    def test_full_paper_reach_includes_corners_and_both_elbow_branches(self):
        for u in np.linspace(0, 1, 25):
            for v in np.linspace(0, 1, 25):
                target = arm.map_target(float(u), float(v))
                a, b = arm.inverse_kinematics(*target)
                np.testing.assert_allclose(arm.endpoints(a, b)[2], target, atol=1e-10)
        self.assertEqual((11.9, 12.9), arm.map_target(*arm.TARGETS['upper-left']))
        self.assertEqual((-11.9, 1), arm.map_target(*arm.TARGETS['lower-right']))
        for target in ((-0.01, .5), (1.01, .5), (.5, -0.01), (.5, 1.01), (float('nan'), .5)):
            with self.assertRaises(ValueError):
                arm.map_target(*target)

    def test_powered_axes_follow_source_and_handoffs_remain_held(self):
        for u, v in arm.TARGETS.values():
            elapsed = 0
            for segment in arm.sequence(u, v):
                for fraction in (.125, .375, .625, .875):
                    frame = elapsed + segment.frames * fraction
                    before = arm.drive_state(frame, u, v)
                    after = arm.drive_state(frame + .001, u, v)
                    source_delta = after['source'] - before['source']
                    for axis in ('a', 'b', 'z'):
                        delta = after[axis] - before[axis]
                        if segment.delta and axis in segment.drive:
                            self.assertAlmostEqual(source_delta, delta, places=9)
                            self.assertEqual(1, before['clutch'][axis])
                            self.assertEqual(0, before['brake'][axis])
                        else:
                            self.assertAlmostEqual(0, delta, places=9)
                        self.assertGreaterEqual(max(before['clutch'][axis], before['brake'][axis]), 1)
                    if not segment.delta:
                        self.assertAlmostEqual(0, source_delta, places=9)
                elapsed += segment.frames
            end = arm.drive_state(elapsed, u, v)
            for key, value in (('a', 0), ('b', 180), ('z', 0), ('source', 0), ('lift', 0)):
                self.assertAlmostEqual(value, end[key], places=9)

    def test_rendered_stamp_seats_at_each_target_with_stationary_xy(self):
        for name, (u, v) in arm.TARGETS.items():
            elapsed = 0
            dwell = None
            for segment in arm.sequence(u, v):
                if segment.label == 'supported contact dwell':
                    dwell = (elapsed, elapsed + segment.frames)
                    break
                elapsed += segment.frames
            self.assertIsNotNone(dwell)
            reference = None
            for frame in np.linspace(dwell[0] + .5, dwell[1] - .5, 3):
                state = arm.drive_state(float(frame), u, v)
                xy = state['a'], state['b']
                if reference is None:
                    reference = xy
                np.testing.assert_allclose(xy, reference, atol=1e-12)
                self.assertEqual(1, state['brake']['a'])
                self.assertEqual(1, state['brake']['b'])
                boxes = posed_boxes(self.compiled, float(frame), f'stamp-{name}')
                sole = next(box for box in boxes if box[0] == 'stamp-sole')
                lo, hi = paper_projection(sole)
                # The review surface's intrinsic U is +X; runtime screen U is -X.
                np.testing.assert_allclose((lo[:2] + hi[:2]) / 2,
                                           ((1 - u) * 23.8, v * 11.9), atol=1e-5)
                self.assertAlmostEqual(0, lo[2], delta=.01)
                self.assertAlmostEqual(arm.LIFT_STROKE, state['lift'], places=9)

    def test_coarse_whole_machine_audit_keeps_park_clear_and_bounds_valid(self):
        report = arm.audit(step=30, compiled=self.compiled)
        self.assertEqual([], report['collisions'])
        self.assertEqual([], report['parkedPaperObstructions'])
        self.assertGreater(len(report['observedContacts']), 0)
        lo, hi = np.array(report['boundsUnits'])
        self.assertTrue(np.all(lo >= 0), report['boundsUnits'])
        self.assertTrue(np.all(hi <= (32, 32, 16)), report['boundsUnits'])

    def test_audit_rejects_static_and_same_animated_owner_overlap(self):
        compiled = deepcopy(self.compiled)
        foot = deepcopy(next(e for e in compiled['elements'] if e['name'] == 'left-foot'))
        foot['name'] = 'injected-static-overlap'
        compiled['elements'].append(foot)

        def find(elements, name):
            for element in elements:
                if element['name'] == name:
                    return element
                result = find(element.get('children', []), name)
                if result is not None:
                    return result
            return None

        owner = find(compiled['elements'], 'stamp-wrist')
        duplicate = deepcopy(next(e for e in owner['children'] if e['name'] == 'stamp-sole'))
        duplicate['name'] = 'injected-same-owner-overlap'
        owner['children'].append(duplicate)
        report = arm.audit(step=10000, targets=('centre',), compiled=compiled)
        pairs = {tuple(item['parts']) for item in report['collisions']}
        self.assertIn(tuple(sorted(('injected-static-overlap', 'left-foot'))), pairs)
        self.assertIn(tuple(sorted(('injected-same-owner-overlap', 'stamp-sole'))), pairs)

    def test_vectorized_collision_check_matches_independent_sat(self):
        boxes = posed_boxes(self.compiled, 35.5, 'stamp-centre')
        generator = np.random.default_rng(812)
        pairs = [(int(a), int(b)) for a, b in generator.integers(0, len(boxes), (80, 2)) if a != b]
        # Include neighboring geometry so this comparison has actual penetrations.
        pairs += [(i, i + 1) for i in range(min(80, len(boxes) - 1))]
        expected = [penetration(boxes[a], boxes[b]) for a, b in pairs]
        expected = [value if value > 1e-6 else 0 for value in expected]
        np.testing.assert_allclose(arm.pair_penetrations(boxes, pairs), expected, atol=1e-8)

    def test_clutches_brakes_and_captured_forks_have_real_face_contact(self):
        u, v = arm.TARGETS['centre']
        frames = [0]
        elapsed = 0
        for segment in arm.sequence(u, v):
            frames.append(elapsed + segment.frames / 2)
            elapsed += segment.frames
        for frame in frames:
            state = arm.drive_state(frame, u, v)
            boxes = {box[0]: box for box in posed_boxes(self.compiled, frame, 'stamp-centre')}
            for axis in ('a', 'b', 'z'):
                def normal(name):
                    lo, hi = paper_projection(boxes[name])
                    return lo[2], hi[2]
                # Opposed, concentric annular faces must touch when engaged and clear when released.
                clutch = normal(f'{axis}-clutch-face-0')
                wheel = normal(f'{axis}-input-wheel-0')
                self.assertAlmostEqual(.1 * (1 - state['clutch'][axis]), clutch[0] - wheel[1], delta=1e-5)
                lining = normal(f'{axis}-brake-lining')
                disc = normal(f'{axis}-brake-disc-0')
                self.assertAlmostEqual(.06 * (1 - state['brake'][axis]), lining[0] - disc[1], delta=1e-5)
                fork = normal(f'{axis}-fork-near')
                near = normal(f'{axis}-fork-groove-near-0')
                far = normal(f'{axis}-fork-groove-far-0')
                self.assertAlmostEqual(fork[0], far[1], delta=1e-5)
                self.assertAlmostEqual(fork[1], near[0], delta=1e-5)

    def test_managed_package_replaces_one_review_path_and_rejects_coarse_publication(self):
        # Synthetic audit evidence isolates directory ownership; this is not a clearance certificate.
        evidence = {'stepFrames': .5, 'collisions': [], 'parkedPaperObstructions': [],
                    'shapeSha256': hashlib.sha256(json_bytes(self.compiled)).hexdigest()}
        with tempfile.TemporaryDirectory() as temporary, patch.object(arm, 'reach_report', return_value={'scope': 'ownership test'}):
            root = Path(temporary)
            managed = arm.build_review(root, evidence=evidence)
            sentinel = managed / 'stale.txt'
            sentinel.write_text('old')
            coarse = dict(evidence, stepFrames=1)
            with self.assertRaisesRegex(ValueError, 'half-frame'):
                arm.build_review(root, evidence=coarse)
            self.assertTrue(sentinel.exists())
            repeated = arm.build_review(root, evidence=evidence)
            self.assertEqual(managed.resolve(), repeated.resolve())
            self.assertFalse(sentinel.exists())
            self.assertFalse((root / 'assets').exists())
            self.assertFalse((managed.parent / '.current-build').exists())
            self.assertFalse((managed.parent / '.current-old').exists())
            catalog = ReviewCatalog(root, managed)
            self.assertEqual({arm.CANDIDATE}, {item['id'] for item in catalog.candidates})
            metadata = json.loads((managed / '.gearwright-review.json').read_text())
            self.assertEqual('awaiting-maintainer', metadata['decision']['status'])
            self.assertFalse(metadata['decision']['runtimePromotion'])
            self.assertEqual(json.loads(json_bytes(arm.SURFACE)), metadata['surface'])


if __name__ == '__main__':
    unittest.main()
