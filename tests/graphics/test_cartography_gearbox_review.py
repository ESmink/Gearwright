"""Power distribution and preserved waypoint motion in the lower gearbox study."""
from __future__ import annotations

from copy import deepcopy
import hashlib
import json
from pathlib import Path
import re
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / 'tools/graphics'))

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.reviewer import ReviewCatalog
from graphics.review import cartography_astra_arm as arm
from graphics.review import cartography_astra_gearbox as gearbox
from graphics.review.cartography_astra import paper_projection, posed_boxes


def walk(elements):
    for element in elements:
        yield element
        yield from walk(element.get('children', []))


class CartographyGearboxReviewTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.design = gearbox.design()
        cls.compiled = compile_shape(cls.design.shape)
        cls.reference = compile_shape(arm.arm_geometry().shape)

    def test_base_geometry_matches_the_last_reviewed_arm(self):
        self.assertEqual('2563958b6c8edfc6acb50585ac03d3ec5af6f39daaa9a2dd328cd470b1169042',
                         hashlib.sha256(json_bytes(self.reference)).hexdigest())

    def test_actual_teeth_match_the_input_to_output_ratio(self):
        names = [element['name'] for element in walk(self.compiled['elements'])]
        def teeth(prefix):
            return {int(match.group(1)) for name in names
                    if (match := re.match(re.escape(prefix) + r'-tooth-(\d+)(?:$|-)', name))}
        input_count = len(teeth('gb-input'))
        self.assertEqual(12, input_count)
        for axis in ('a', 'b', 'z'):
            count = len(teeth(f'gb-{axis}'))
            self.assertEqual(24, count)
            self.assertEqual(gearbox.GEAR_RATIO, count / input_count)

    def test_local_mesh_has_contact_with_only_small_tooth_faceting_error(self):
        report = gearbox.mesh_report(step_degrees=.5)
        self.assertGreaterEqual(report['samples'], 31)
        self.assertEqual(30, report['inputPeriodDegrees'])
        self.assertEqual(15, report['outputPeriodDegrees'])
        for axis in ('a', 'b', 'z'):
            self.assertLessEqual(report['maximumSeparationUnits'][axis], .005)
            self.assertGreaterEqual(report['maximumOverlapUnits'][axis], 0)
            self.assertLessEqual(report['maximumOverlapUnits'][axis], .015001)
        self.assertGreater(len(report['overlappingPairs']), 0)
        names = {element['name'] for element in walk(self.compiled['elements'])}
        for contact in report['overlappingPairs']:
            self.assertLessEqual(contact['depth'], .015001)
            self.assertTrue(set(contact['parts']) <= names)
            self.assertTrue(all(re.match(r'gb-(?:input|a|b|z)-tooth-\d+', name)
                                for name in contact['parts']))

    def test_rendered_input_reductions_and_selected_shafts_follow_the_same_drive(self):
        for name, (u, v) in arm.TARGETS.items():
            animation = next(a for a in self.compiled['animations'] if a['code'] == f'stamp-{name}')
            elapsed = 0
            for segment in arm.sequence(u, v):
                frame = elapsed + segment.frames * .375
                pose = evaluate_animation(animation, frame)
                after = evaluate_animation(animation, frame + .01)
                source = pose['gb-a-free-gear']['rotationZ']
                self.assertAlmostEqual(-gearbox.GEAR_RATIO * source,
                                       pose['temporal-source']['rotationZ'], places=5)
                for axis in ('a', 'b', 'z'):
                    self.assertAlmostEqual(source, pose[f'gb-{axis}-free-gear']['rotationZ'], places=5)
                    lower = f'gb-{axis}-output'
                    upper = f'{axis}-fixed-output'
                    self.assertAlmostEqual(after[upper]['rotationZ'] - pose[upper]['rotationZ'],
                                           after[lower]['rotationZ'] - pose[lower]['rotationZ'], places=5)
                    self.assertAlmostEqual(pose[f'{axis}-input-pulley']['rotationZ'],
                                           pose[lower]['rotationZ'], places=5)
                    if axis not in segment.drive or not segment.delta:
                        self.assertAlmostEqual(0, after[lower]['rotationZ'] - pose[lower]['rotationZ'], places=5)
                elapsed += segment.frames

    def test_upper_arm_and_paper_poses_are_preserved(self):
        names = ('chart-parchment', 'upper-arm-near-rail', 'upper-arm-far-rail',
                 'forearm-near-rail', 'forearm-far-rail', 'stamp-sole')
        for target, metadata in arm.target_metadata().items():
            frames = (0, metadata['seatedFrames'][1], metadata['lastFrame'])
            for frame in frames:
                actual = {box[0]: box for box in posed_boxes(self.compiled, frame, f'stamp-{target}')}
                expected = {box[0]: box for box in posed_boxes(self.reference, frame, f'stamp-{target}')}
                for name in names:
                    np.testing.assert_allclose(actual[name][2], expected[name][2], atol=1e-8)
                    np.testing.assert_allclose(actual[name][3], expected[name][3], atol=1e-8)
                if frame == metadata['seatedFrames'][1]:
                    lo, hi = paper_projection(actual['stamp-sole'])
                    np.testing.assert_allclose((lo[:2] + hi[:2]) / 2,
                                               ((1 - metadata['u']) * 23.8, metadata['v'] * 11.9), atol=1e-5)
                    self.assertAlmostEqual(0, lo[2], delta=.01)

    def test_lower_clutch_brake_and_fork_faces_match_their_control_state(self):
        elapsed = 0
        frames = [0]
        for segment in arm.sequence(.5, .5):
            frames.append(elapsed + segment.frames / 2)
            elapsed += segment.frames
        for frame in frames:
            state = gearbox.drive_state(frame, .5, .5)
            boxes = {box[0]: box for box in posed_boxes(self.compiled, frame, 'stamp-centre')}
            def normal(name):
                lo, hi = paper_projection(boxes[name])
                return lo[2], hi[2]
            for axis in ('a', 'b', 'z'):
                prefix = f'gb-{axis}'
                clutch = normal(f'{prefix}-clutch-face-0')
                free_hub = normal(f'{prefix}-hub-0')
                self.assertAlmostEqual(.1 * (1 - state['clutch'][axis]),
                                       clutch[0] - free_hub[1], delta=1e-5)
                lining = normal(f'{prefix}-brake-lining')
                disc = normal(f'{prefix}-brake-disc-0')
                self.assertAlmostEqual(.06 * (1 - state['brake'][axis]),
                                       lining[0] - disc[1], delta=1e-5)
                fork = normal(f'{prefix}-fork-near')
                near = normal(f'{prefix}-fork-groove-near-0')
                far = normal(f'{prefix}-fork-groove-far-0')
                self.assertAlmostEqual(fork[0], far[1], delta=1e-5)
                self.assertAlmostEqual(fork[1], near[0], delta=1e-5)

    def test_whole_machine_clearance_and_park_include_the_lower_mechanism(self):
        report = gearbox.audit(step=30, compiled=self.compiled)
        self.assertEqual([], report['collisions'])
        self.assertEqual([], report['parkedPaperObstructions'])
        low, high = np.array(report['boundsUnits'])
        self.assertTrue(np.all(low >= 0), report['boundsUnits'])
        self.assertTrue(np.all(high <= (32, 32, 16)), report['boundsUnits'])

    def test_audit_detects_static_and_lower_same_owner_overlap(self):
        compiled = deepcopy(self.compiled)
        foot = deepcopy(next(e for e in compiled['elements'] if e['name'] == 'left-foot'))
        foot['name'] = 'injected-gearbox-static-overlap'
        compiled['elements'].append(foot)
        owner = next(e for e in walk(compiled['elements']) if e['name'] == 'gb-a-free-gear')
        part = next(e for e in owner['children'] if e.get('faces'))
        duplicate = deepcopy(part)
        duplicate['name'] = 'injected-gearbox-same-owner-overlap'
        owner['children'].append(duplicate)
        report = gearbox.audit(step=10000, targets=('centre',), compiled=compiled)
        pairs = {tuple(item['parts']) for item in report['collisions']}
        self.assertIn(tuple(sorted(('left-foot', 'injected-gearbox-static-overlap'))), pairs)
        self.assertIn(tuple(sorted((part['name'], 'injected-gearbox-same-owner-overlap'))), pairs)

    def test_package_replacement_and_publication_gate_keep_runtime_untouched(self):
        # Synthetic physics reports isolate directory ownership; other tests check the real mechanism.
        evidence = {'stepFrames': .5, 'collisions': [], 'parkedPaperObstructions': [],
                    'shapeSha256': hashlib.sha256(json_bytes(self.compiled)).hexdigest()}
        mesh = {'maximumOverlapUnits': dict.fromkeys(('a', 'b', 'z'), 0)}
        with tempfile.TemporaryDirectory() as temporary, \
                patch.object(gearbox, 'mesh_report', return_value=mesh), \
                patch.object(arm, 'reach_report', return_value={'scope': 'ownership test'}), \
                patch.object(arm, 'cam_sampling_report', return_value={'scope': 'ownership test'}):
            root = Path(temporary)
            managed = gearbox.build_review(root, evidence=evidence)
            sentinel = managed / 'stale.txt'
            sentinel.write_text('old')
            with self.assertRaisesRegex(ValueError, 'half-frame'):
                gearbox.build_review(root, evidence=dict(evidence, stepFrames=1))
            self.assertTrue(sentinel.exists())
            self.assertEqual(managed.resolve(), gearbox.build_review(root, evidence=evidence).resolve())
            self.assertFalse(sentinel.exists())
            self.assertFalse((root / 'assets').exists())
            self.assertFalse((managed.parent / '.current-build').exists())
            catalog = ReviewCatalog(root, managed)
            self.assertEqual({gearbox.CANDIDATE}, {item['id'] for item in catalog.candidates})
            manifest = json.loads((managed / '.gearwright-review.json').read_text())
            self.assertEqual('graphics/review/cartography_astra_gearbox.py', manifest['source'])
            self.assertEqual('awaiting-maintainer', manifest['decision']['status'])
            self.assertFalse(manifest['decision']['runtimePromotion'])
            self.assertEqual(json.loads(json_bytes(arm.SURFACE)), manifest['surface'])
            self.assertEqual(hashlib.sha256(Path(arm.__file__).read_bytes()).hexdigest(), manifest['baseSourceSha256'])


if __name__ == '__main__':
    unittest.main()
