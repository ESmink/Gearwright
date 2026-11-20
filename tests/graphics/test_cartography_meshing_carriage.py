"""Functional contact and review-scope checks for the compact two-source revision."""
from pathlib import Path
import json
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT)); sys.path.insert(0, str(ROOT/'tools/graphics'))
from graphics.review import cartography_meshing_carriage as c
from gearwright_graphics.model import Shape


class MeshingCarriageTests(unittest.TestCase):
    def test_independent_travel_and_arm_power_with_correct_ratios(self):
        for u, v in c.arm.TARGETS.values():
            self.assertLessEqual(c.duration(u, v), 6*30)
            elapsed = 0
            for phase in c.timeline(u, v):
                f = elapsed+phase.frames*.41
                a, b = c.state_at(f, u, v), c.state_at(f+.01, u, v)
                self.assertAlmostEqual(c.ROW_Y-3.3, a['head'])
                self.assertAlmostEqual(a['head'], b['head'])
                if phase.kind == 'work':
                    self.assertAlmostEqual(c.CENTRES[phase.axis], a['x'])
                    self.assertAlmostEqual(c.ROW_Y-3.3, a['head'])
                    self.assertAlmostEqual(-2*(c.shaft(b, phase.axis)-c.shaft(a, phase.axis)), b['theta']-a['theta'], places=6)
                    self.assertAlmostEqual(a['walk'], b['walk'])
                if phase.kind == 'travel':
                    self.assertAlmostEqual(-c.RADIUS*c.radians(b['walk']-a['walk']), b['x']-a['x'], places=6)
                    self.assertAlmostEqual(a['ab'], b['ab']); self.assertAlmostEqual(a['z'], b['z'])
                    self.assertEqual(1, a['capture'])
                elapsed += phase.frames
            parked = c.state_at(elapsed, u, v)
            self.assertAlmostEqual(c.PARK, parked['x'])
            self.assertAlmostEqual(0, parked['ab']); self.assertAlmostEqual(0, parked['z'])
            self.assertAlmostEqual(0, (parked['theta']+180)%360-180, places=6)

    def test_freewheel_phase_matches_held_teeth_before_taking_load(self):
        for u, v in c.arm.TARGETS.values():
            for frame in range(c.duration(u, v)):
                st = c.state_at(frame+.5, u, v)
                if st['kind'] != 'travel': continue
                axis = c.nearest(st['x'])
                distance = c.hypot(st['x']-c.CENTRES[axis], st['head']-c.ROW_Y)
                if distance > 3.55: continue
                phase = st['theta']+2*c.shaft(st, axis)-3*(c.polar(st['x'], axis)-90)
                self.assertAlmostEqual(0, (phase+15)%30-15, places=6)

    def test_dense_contact_checks_cover_meshing_approach_and_rack(self):
        report = c.mesh_report()
        self.assertEqual([], report['invalidContacts'])
        self.assertLessEqual(report['maximumOverlapUnits'], .015)
        self.assertLessEqual(report['maximumSeatedSeparationUnits'], .003)
        rack = c.previous.rack_report()
        self.assertLessEqual(rack['maximumOverlapUnits'], .003)
        self.assertLessEqual(rack['maximumSeparationUnits'], .025)
        cam = c.stamp_cam_report()
        self.assertLessEqual(cam['maximumOverlapUnits'], c.arm.CAM_INTERPOLATION_ALLOWANCE)
        self.assertLessEqual(cam['maximumReliefUnits'], c.FAST_CAM_RELIEF)

    def test_shelf_is_retained_and_the_old_coupling_and_cam_are_removed(self):
        d = c.design(animate=False); names = {e.name for e in d.shape.elements}
        shelf = [e for e in c.arm.arm_geometry().shape.elements if e.name.startswith('archive-')]
        self.assertEqual(shelf, [e for e in d.shape.elements if e.name.startswith('archive-')])
        self.assertFalse(any(n.startswith(('c-', 'gb-', 'source-', 'm-gang-', 'm-clutch-', 'm-ramp-', 'm-follower-', 'm-floating-')) for n in names))
        head = next(e for e in d.shape.elements if e.name == 'm-drive-head')
        self.assertAlmostEqual(c.ROW_Y-3.3, head.from_.y)
        self.assertEqual(12, len([n for n in names if n.startswith('m-arm-temporal-tooth-')]))
        self.assertEqual(12, len([n for n in names if n.startswith('m-walk-tooth-')]))
        self.assertEqual([], [p for p in d.contacts if not set(p) <= names])
        for axis in c.CENTRES:
            self.assertEqual(24, len([n for n in names if n.startswith(f'm-{axis}-tooth-')]))

    def test_builder_is_review_only_and_replaces_a_single_managed_stage(self):
        def fixture(*args, **kwargs):
            shape = Shape('scope-fixture'); shape.texture('oak', 'game:block/wood/planks/oak1', size=(32, 32))
            shape.box('piece', (0, 0, 0), (1, 1, 1), texture='#oak')
            return SimpleNamespace(shape=shape)
        with tempfile.TemporaryDirectory() as temporary, patch.object(c, 'design', side_effect=fixture):
            root = Path(temporary).resolve(); runtime = root/'assets/gearwright/accepted.txt'
            runtime.parent.mkdir(parents=True); runtime.write_text('accepted')
            stage = c.build_staging(root)
            self.assertEqual((root/c.REVIEW_ROOT/'.current-build').resolve(), stage.resolve())
            self.assertFalse(json.loads((stage/'.gearwright-review.json').read_text())['decision']['runtimePromotion'])
            (stage/'stale.txt').write_text('stale'); c.build_staging(root)
            self.assertFalse((stage/'stale.txt').exists()); self.assertEqual('accepted', runtime.read_text())


if __name__ == '__main__': unittest.main()
