"""Direct source selection and short stamp motion preserve C3 arm timing."""
from pathlib import Path
import json
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT)); sys.path.insert(0, str(ROOT/'tools/graphics'))
from graphics.review import cartography_direct_pulse as d
from gearwright_graphics.model import Shape


class DirectPulseTests(unittest.TestCase):
    def test_arm_actions_keep_c3_timing_while_switching_and_stamp_are_short(self):
        for uv in d.arm.TARGETS.values():
            old = [(p.label, p.frames) for p in d.baseline.timeline(*uv) if p.kind == 'work' and p.axis != 'z']
            new = [(p.label, p.frames) for p in d.timeline(*uv) if p.delta and p.axes != ('z',)]
            self.assertEqual(old, new)
            self.assertLessEqual(d.duration(*uv), 90)
            stamps = [p for p in d.timeline(*uv) if p.delta and p.axes == ('z',)]
            self.assertEqual([5, 5], [p.frames for p in stamps])
            dwell = next(p for p in d.timeline(*uv) if p.label == 'supported contact dwell')
            self.assertEqual(2, dwell.frames)
            self.assertTrue(all(p.frames == 1 for p in d.timeline(*uv) if not p.delta and p is not dwell))

    def test_helical_cam_has_close_support_and_exact_end_positions(self):
        report = d.cam_report()
        self.assertLessEqual(report['maximumOverlapUnits'], d.CAM_ALLOWANCE)
        self.assertLessEqual(report['maximumReliefUnits'], d.CAM_ALLOWANCE)
        self.assertAlmostEqual(0, report['restLiftUnits'])
        self.assertAlmostEqual(.6, report['seatedLiftUnits'])
        for uv in d.arm.TARGETS.values():
            for f in range(d.duration(*uv)+1):
                st = d.state_at(f, *uv)
                self.assertAlmostEqual(st['z']*.6/90, st['lift'])

    def test_three_sources_are_keyed_to_rods_without_carriage_or_shared_drive(self):
        model = d.design(animate=False); names = {e.name for e in model.shape.elements}
        self.assertEqual([], [p for p in model.contacts if not set(p) <= names])
        self.assertFalse(any(n.startswith(('m-carriage', 'm-rack-', 'm-shared-', 'cam-sector-', 'cam-rise-')) for n in names))
        for axis in d.baseline.CENTRES:
            self.assertEqual(12, len([n for n in names if n.startswith(f'd-{axis}-temporal-tooth-')]))
            self.assertIn(f'm-{axis}-shaft', names)
            self.assertIn(f'm-{axis}-bearing-rear-left', names)
        shelf = [e for e in d.arm.arm_geometry().shape.elements if e.name.startswith('archive-')]
        self.assertEqual(shelf, [e for e in model.shape.elements if e.name.startswith('archive-')])

    def test_pylons_and_frame_braces_have_actual_connected_joints(self):
        report = d.support_report()
        self.assertEqual([], report['separatedJoints'])
        self.assertEqual([], report['paperObstructions'])
        self.assertLessEqual(report['maximumSeparationUnits'], .005)
        pairs = {frozenset(j['parts']) for j in report['joints']}
        for axis in d.baseline.CENTRES:
            self.assertIn(frozenset((f'd-{axis}-rear-stay', 'd-rear-frame-rail')), pairs)
            self.assertIn(frozenset((f'd-{axis}-rear-stay', f'd-{axis}-backstrap')), pairs)
            self.assertIn(frozenset((f'd-{axis}-left-upper-mount', 'd-tabletop-header')), pairs)
        for side in ('left', 'right'):
            self.assertIn(frozenset(('d-rear-frame-rail', f'{side}-rear-leg')), pairs)
            self.assertIn(frozenset((f'd-{side}-bed-knee', f'd-{side}-bed-post')), pairs)

    def test_review_builder_never_writes_runtime_assets(self):
        def fixture(*args, **kwargs):
            shape = Shape('scope-fixture'); shape.texture('oak', 'game:block/wood/planks/oak1', size=(32, 32))
            shape.box('piece', (0, 0, 0), (1, 1, 1), texture='#oak')
            return SimpleNamespace(shape=shape)
        with tempfile.TemporaryDirectory() as temporary, patch.object(d, 'design', side_effect=fixture):
            root = Path(temporary).resolve(); runtime = root/'assets/gearwright/accepted.txt'
            runtime.parent.mkdir(parents=True); runtime.write_text('accepted')
            stage = d.build_staging(root)
            self.assertEqual((root/d.REVIEW_ROOT/'.current-build').resolve(), stage.resolve())
            self.assertFalse(json.loads((stage/'.gearwright-review.json').read_text())['decision']['runtimePromotion'])
            (stage/'stale.txt').write_text('stale'); d.build_staging(root)
            self.assertFalse((stage/'stale.txt').exists()); self.assertEqual('accepted', runtime.read_text())


if __name__ == '__main__': unittest.main()
