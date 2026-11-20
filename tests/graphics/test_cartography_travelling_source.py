"""A single moving source powers its own withdrawal and walking drive."""
from pathlib import Path
import json
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT/'tools/graphics'))
from graphics.review import cartography_travelling_source as c
from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.model import Shape


class TravellingCartographySourceTests(unittest.TestCase):
    def test_one_source_reaches_all_three_ports_and_couples_the_folded_swing(self):
        for u, v in c.arm.TARGETS.values():
            elapsed = 0; seen = set()
            for phase in c.timeline(u, v):
                st = c.state_at(elapsed+phase.frames*.51, u, v)
                if phase.power:
                    seen.add(phase.power)
                    self.assertAlmostEqual(c.CENTRES[phase.power], st['x'])
                    self.assertAlmostEqual(c.head_offset(0), st['head'])
                    self.assertAlmostEqual(0, st['plug'])
                    upper = c.arm.drive_state(st['old'], u, v)
                    angle = upper[phase.power]-(180 if phase.power == 'b' else 0)
                    self.assertAlmostEqual(0, (st['nose']-angle+45)%90-45, places=6)
                    if phase.power == 'a':
                        self.assertAlmostEqual(.2, c.gang_at(st))
                        self.assertAlmostEqual(upper['a'], upper['b']-180)
                elapsed += phase.frames
            self.assertEqual({'a', 'b', 'z'}, seen)
            parked = c.state_at(elapsed, u, v)
            self.assertAlmostEqual(90, parked['cam'])
            self.assertAlmostEqual(0, c.gang_at(parked))

    def test_source_powers_the_cam_rack_or_key_with_the_actual_motion_ratio(self):
        for u, v in c.arm.TARGETS.values():
            elapsed = 0
            for phase in c.timeline(u, v):
                frame = elapsed+phase.frames*.37
                a, b = c.state_at(frame, u, v), c.state_at(frame+.01, u, v)
                dtheta = b['theta']-a['theta']
                if abs(b['cam']-a['cam']) > 1e-8:
                    self.assertAlmostEqual(dtheta, b['cam']-a['cam'], places=6)
                    self.assertAlmostEqual(.1, a['camClutch'])
                    self.assertAlmostEqual(.55, a['plug'])
                if abs(b['x']-a['x']) > 1e-8:
                    self.assertAlmostEqual(dtheta, b['rack']-a['rack'], places=6)
                    self.assertAlmostEqual(-c.RACK_RADIUS*c.radians(dtheta), b['x']-a['x'], places=6)
                    self.assertAlmostEqual(.1, a['rackClutch'])
                    self.assertGreater(a['head'], 1)
                if phase.power:
                    self.assertAlmostEqual(dtheta, b['nose']-a['nose'], places=6)
                elapsed += phase.frames

    def test_nose_is_aligned_before_it_enters_a_socket(self):
        for u, v in c.arm.TARGETS.values():
            for frame in range(0, c.duration(u, v), 3):
                st = c.state_at(frame, u, v)
                if st['head'] > .43: continue
                axis = min(c.CENTRES, key=lambda a: abs(c.CENTRES[a]-st['x']))
                self.assertAlmostEqual(c.CENTRES[axis], st['x'])
                output = c.arm.drive_state(st['old'], u, v)[axis]-(180 if axis == 'b' else 0)
                self.assertAlmostEqual(0, (st['nose']-output+45)%90-45, places=6)

    def test_rack_and_cam_have_measured_contact_without_gear_pair_exclusions(self):
        rack = c.rack_report()
        self.assertLessEqual(rack['maximumOverlapUnits'], .003)
        self.assertLessEqual(rack['maximumSeparationUnits'], .025)
        cam = c.contact_report()
        self.assertLessEqual(cam['maximumOverlapUnits'], c.CAM_ALLOWANCE)
        self.assertLessEqual(cam['maximumReliefUnits'], c.CAM_ALLOWANCE)

    def test_geometry_replaces_the_old_gearbox_and_every_declared_contact_exists(self):
        d = c.design(animate=False)
        names = {e.name for e in d.shape.elements}
        self.assertFalse(any(n.startswith(('gb-', 'selector-temporal', 'direct-', 'archive-')) for n in names))
        self.assertEqual(12, len([n for n in names if n.startswith('c-temporal-tooth-')]))
        self.assertEqual([], [pair for pair in d.contacts if not set(pair) <= names])
        for axis in c.CENTRES:
            self.assertIn(f'c-{axis}-female-key-left', names)
            self.assertIn(f'c-{axis}-bearing-rear-left', names)

    def test_builder_is_review_only_and_replaces_one_stage(self):
        def fixture(*args, **kwargs):
            shape = Shape('scope-fixture')
            shape.texture('oak', 'game:block/wood/planks/oak1', size=(32, 32))
            shape.box('piece', (0, 0, 0), (1, 1, 1), texture='#oak')
            return SimpleNamespace(shape=shape)
        with tempfile.TemporaryDirectory() as temporary, patch.object(c, 'design', side_effect=fixture):
            root = Path(temporary).resolve()
            runtime = root/'assets/gearwright/accepted.txt'
            runtime.parent.mkdir(parents=True); runtime.write_text('accepted')
            stage = c.build_staging(root)
            self.assertEqual((root/c.REVIEW_ROOT/'.current-build').resolve(), stage.resolve())
            self.assertEqual(2, len(list(stage.rglob('*.shape.json'))))
            manifest = json.loads((stage/'.gearwright-review.json').read_text())
            self.assertFalse(manifest['decision']['runtimePromotion'])
            (stage/'stale.txt').write_text('stale')
            c.build_staging(root)
            self.assertFalse((stage/'stale.txt').exists())
            self.assertEqual('accepted', runtime.read_text())


if __name__ == '__main__': unittest.main()
