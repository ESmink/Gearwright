"""Physical selection, preserved targeting and review-only output boundaries."""
from pathlib import Path
import json
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT/'tools/graphics'))

import numpy as np
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.compiler import json_bytes
from graphics.models.parts import cartography_gearbox as approved
from graphics.review import cartography_drive_options as options
from graphics.review.cartography_astra import posed_boxes


class CartographyDriveOptionsTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.designs = {c: options.design(c) for c in options.CANDIDATES}
        cls.compiled = {c: compile_shape(d.shape) for c, d in cls.designs.items()}
        cls.reference = compile_shape(approved.design().shape)

    def test_both_options_preserve_the_accepted_map_and_arm_path(self):
        names = {'chart-parchment', 'upper-arm-near-rail', 'forearm-near-rail', 'stamp-sole'}
        for candidate, shape in self.compiled.items():
            for target, (u, v) in options.arm.TARGETS.items():
                code = f'stamp-{target}'
                animation = next(a for a in shape['animations'] if a['code'] == code)
                for frame in np.linspace(0, animation['quantityframes']-1, 9):
                    source = options.selector_source_frame(frame, u, v) if candidate == options.CANDIDATES[1] else frame
                    expected = {b[0]: b for b in posed_boxes(self.reference, source, code) if b[0] in names}
                    actual = {b[0]: b for b in posed_boxes(shape, frame, code) if b[0] in names}
                    for name in names:
                        np.testing.assert_allclose(actual[name][2], expected[name][2], atol=2e-5)
                        np.testing.assert_allclose(actual[name][3], expected[name][3], atol=2e-5)

    def test_three_sources_are_keyed_to_the_three_retained_outputs(self):
        d = self.designs[options.CANDIDATES[0]]
        elements = {e.name: e for e in d.shape.elements}
        self.assertNotIn('temporal-source', elements)
        for axis in approved.CENTRES:
            self.assertEqual(f'gb-{axis}-output', elements[f'direct-{axis}-wheel'].parent)
            self.assertEqual(f'direct-{axis}-wheel', elements[f'direct-{axis}-hub'].parent)
            self.assertIn(f'gb-{axis}-bearing-rear-left', elements)
            self.assertNotIn(f'gb-{axis}-free-gear', elements)

    def test_compiled_pose_order_does_not_depend_on_evaluator_dictionary_order(self):
        original = options.evaluate_animation
        def reversed_order(*args, **kwargs):
            pose = original(*args, **kwargs)
            return {n: dict(reversed(list(p.items()))) for n, p in reversed(list(pose.items()))}
        with patch.object(options, 'evaluate_animation', side_effect=reversed_order):
            other = compile_shape(options.design(options.CANDIDATES[1]).shape)
        self.assertEqual(json_bytes(self.compiled[options.CANDIDATES[1]]), json_bytes(other))

    def test_selector_cams_select_only_the_required_powered_outputs(self):
        shape = self.compiled[options.CANDIDATES[1]]
        for target, (u, v) in options.arm.TARGETS.items():
            animation = next(a for a in shape['animations'] if a['code'] == f'stamp-{target}')
            for frame in range(animation['quantityframes']-1):
                pose, after = evaluate_animation(animation, frame), evaluate_animation(animation, frame+1)
                if abs(after['temporal-source']['rotationZ']-pose['temporal-source']['rotationZ']) < 1e-7:
                    continue
                self.assertAlmostEqual(pose['selector-camshaft']['rotationX'], after['selector-camshaft']['rotationX'])
                for axis in approved.CENTRES:
                    moving = abs(after[f'gb-{axis}-output']['rotationZ']-pose[f'gb-{axis}-output']['rotationZ']) > 1e-7
                    if moving:
                        self.assertAlmostEqual(.65, pose[f'gb-{axis}-clutch-collar']['offsetZ'], places=5)
                        self.assertAlmostEqual(-.06, pose[f'gb-{axis}-brake-shoe']['offsetZ'], places=5)
                    else:
                        self.assertAlmostEqual(0, pose[f'gb-{axis}-brake-shoe']['offsetZ'], delta=.005)

    def test_full_stops_have_real_cam_contact_and_brake_before_clutch_release(self):
        for angle in range(0, 360):
            for axis in approved.CENTRES:
                clutch = options.cam_contact(axis, 'clutch', angle)
                brake = options.cam_contact(axis, 'brake', angle)
                if brake > .005:
                    self.assertGreater(clutch, .64)
        for axis, stops in options.STOPS.items():
            for stop in stops:
                self.assertAlmostEqual(.65, options.cam_contact(axis, 'clutch', stop))
                self.assertAlmostEqual(.06, options.cam_contact(axis, 'brake', stop))

    def test_return_leaves_keep_length_and_remain_attached_to_their_forks_and_shoes(self):
        shape = self.compiled[options.CANDIDATES[1]]
        animation = next(a for a in shape['animations'] if a['code'] == 'stamp-centre')
        for frame in np.linspace(0, animation['quantityframes']-1, 9):
            boxes = {b[0]: b for b in posed_boxes(shape, frame, 'stamp-centre')}
            for axis in approved.CENTRES:
                for kind, length in (('clutch', 1.2), ('brake', .12)):
                    a, b = (boxes[f'selector-{axis}-{kind}-spring-leaf-{i}'] for i in range(2))
                    end_a = a[2]+a[3][:, 1]*a[4][1]
                    start_b = b[2]-b[3][:, 1]*b[4][1]
                    np.testing.assert_allclose(end_a, start_b, atol=1e-10)
                    self.assertAlmostEqual(length, a[4][1]*32)
                    self.assertAlmostEqual(length, b[4][1]*32)
                    tip = b[2]+b[3][:, 1]*b[4][1]
                    if kind == 'clutch':
                        fork = boxes[f'gb-{axis}-fork-back']
                        target = fork[2]+fork[3][:, 1]*fork[4][1]
                    else:
                        pad = boxes[f'gb-{axis}-brake-pad']
                        target = pad[2]+pad[3]@np.array([.07, .085, -.035])/16
                    np.testing.assert_allclose(tip, target, atol=2e-6)

    def test_interpolated_cam_followers_stay_within_the_disclosed_local_relief(self):
        report = options.selector_sampling_report(self.designs[options.CANDIDATES[1]])
        for kind, contact in report['contacts'].items():
            self.assertLessEqual(contact['overlapUnits'], report['contactAllowanceUnits'][kind])
            self.assertLessEqual(contact['gapUnits'], report['contactAllowanceUnits'][kind])

    def test_builder_replaces_one_managed_review_without_touching_runtime(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary).resolve()
            runtime = root/'assets/gearwright/sentinel.txt'
            runtime.parent.mkdir(parents=True)
            runtime.write_bytes(b'accepted runtime')
            stage = options.build_staging(root)
            self.assertEqual((root/options.REVIEW_ROOT/'.current-build').resolve(), stage.resolve())
            manifest = json.loads((stage/'.gearwright-review.json').read_text())
            self.assertFalse(manifest['decision']['runtimePromotion'])
            self.assertEqual(set(options.CANDIDATES), set(manifest['candidates']))
            self.assertEqual(4, len(list(stage.rglob('*.shape.json'))))
            targets = json.loads((stage/'targets.json').read_text())
            for candidate in options.CANDIDATES:
                for target, metadata in targets[candidate].items():
                    self.assertAlmostEqual(metadata['lastFrame']/30, metadata['durationSeconds'])
                    self.assertEqual(metadata['lastFrame'], metadata['phases'][-1]['lastFrame'])
            stale = stage/'stale.txt'
            stale.write_text('discarded review')
            self.assertEqual(stage.resolve(), options.build_staging(root).resolve())
            self.assertFalse(stale.exists())
            self.assertEqual(b'accepted runtime', runtime.read_bytes())
            self.assertEqual([runtime], list((root/'assets').rglob('*.*')))


if __name__ == '__main__': unittest.main()
