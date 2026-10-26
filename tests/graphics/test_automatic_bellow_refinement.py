"""Mechanical closure, fitting clearance and review-only ownership."""
from pathlib import Path
import copy
import json
import math
import os
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / 'tools/graphics'))
from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.model import Animation, Keyframe, Shape
from graphics.review.automatic_bellow_refinement import (
    DESCRIPTIONS, REVIEW_ROOT, STATES, audit, bottom_pose, build_review,
    candidate_shape, link_length, lower_link_length, mark_anchors,
    pose, surface_contacts, travel, leather_overlap, read_source,
)
from graphics.review.lateral_drive_clearance import posed_boxes
from tests.graphics.test_large_bellows_review import source_fixture


class AutomaticBellowRefinementTests(unittest.TestCase):
    def test_native_leather_stays_overlapped_before_frame_50_and_at_maximum_opening(self):
        game = Path(os.environ.get('VINTAGE_STORY', Path(os.environ.get('APPDATA', '')) / 'Vintagestory'))
        if not (game / 'assets').is_dir():
            self.skipTest('Installed game assets unavailable for the leather seam regression')
        shape = candidate_shape(read_source(game), 'a-forged-draw-straps', 'top-connected')
        compiled = compile_shape(shape)
        for phase in (*range(51), *range(345, 361)):
            self.assertGreater(leather_overlap(shape, phase, compiled), .2, phase)
        overstretched = copy.deepcopy(shape)
        for frame in overstretched.animations[0].keyframes:
            for name in ('Fold4-PIVOT-top', 'Fold5-PIVOT-top', 'Fold6-PIVOT-top', 'TopPlate-PIVOT'):
                frame.elements[name]['rotationZ'] *= 1.5
        self.assertLess(leather_overlap(overstretched, 0), 0,
                        'The regression must detect the rejected overextended leather')

    def test_links_close_in_reverse_and_forward_without_leaving_chamber_limits(self):
        for phase in np.arange(-360, 721, .5):
            for solve, length in ((pose, link_length()), (bottom_pose, lower_link_length())):
                journal, pin, output, plate, _, value = solve(phase)
                self.assertAlmostEqual(7, math.dist(journal, pin), places=9)
                self.assertAlmostEqual(length, math.dist(output, plate), places=9)
                np.testing.assert_allclose(plate, solve(phase + 360)[3], atol=1e-9)
                self.assertGreater(value, 0 if solve == pose else -12)
                self.assertLess(value, 1 if solve == pose else -1.5)
        improved = travel('a-forged-draw-straps')
        self.assertGreater(improved['upperDegrees'], 10)
        self.assertLess(improved['upperDegrees'], 11.5)
        self.assertGreater(improved['lowerDegrees'], 9)
        # Reject the reviewed 1.5x opening that pulled the native leather apart.
        compiled = compile_shape(candidate_shape(source_fixture(), 'a-forged-draw-straps', 'top-connected'))
        for frame in compiled['animations'][0]['keyframes']:
            self.assertLess(pose(frame['frame'])[-1], .98)

    def test_compiled_eyes_follow_the_actual_pins_and_loop(self):
        for candidate in list(DESCRIPTIONS)[:2]:
            for state in STATES:
                top = state == 'top-connected'
                compiled = compile_shape(candidate_shape(mark_anchors(source_fixture(), candidate), candidate, state))
                for phase in (0, 43, 90, 173, 180, 270, 360):
                    boxes = {b[0]: b for b in posed_boxes(compiled, phase)}
                    _, _, output, plate, _, _ = (pose if top else bottom_pose)(phase)
                    for side in ('front', 'back'):
                        for end, point in (('low', plate if top else output), ('high', output if top else plate)):
                            eye = (boxes[f'gw-bellows-lift-eye-{side}-{end}-top'][2] +
                                   boxes[f'gw-bellows-lift-eye-{side}-{end}-bottom'][2]) / 2
                            np.testing.assert_allclose(eye[:2] * 16, point, atol=1e-8)
                    if not top:
                        np.testing.assert_allclose(boxes['BottomPlatePIVOT-attachment-probe'][2],
                                                   boxes['gw-bellows-pin'][2], atol=1e-9)
                start = {b[0]: b[2] for b in posed_boxes(compiled, 0)}
                for box in posed_boxes(compiled, 360):
                    np.testing.assert_allclose(start[box[0]], box[2], atol=1e-9)

    def test_surface_detector_finds_overlapping_faces_but_allows_butt_joints(self):
        def fixture(offset):
            shape = Shape('surface-test', 16, 16)
            shape.texture('oak', 'game:block/wood/plainoak')
            shape.box('gw-bellows-first', (0, 0, 0), (2, 2, 2), texture='#oak')
            shape.box('other', offset, tuple(v + 2 for v in offset), texture='#oak')
            shape.add_animation(Animation('Static', 'shaft-bellows', 2, (Keyframe(0, {}),)))
            return compile_shape(shape)
        self.assertTrue(surface_contacts(fixture((1, 0, 0)), 0))
        self.assertFalse(surface_contacts(fixture((2, 0, 0)), 0))
        self.assertFalse(surface_contacts(fixture((1, .1, .1)), 0))

    def test_new_fittings_and_frame_have_no_competing_surfaces(self):
        for candidate in list(DESCRIPTIONS)[:2]:
            for state in STATES:
                compiled = compile_shape(candidate_shape(source_fixture(), candidate, state))
                for phase in (0, 43, 90, 173, 180, 270):
                    self.assertEqual([], surface_contacts(compiled, phase), (candidate, state, phase))

    def test_builder_cannot_emit_runtime_assets_and_records_selection(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            # The installed-body clearance sweep is run by the real builder;
            # this focused contract verifies path ownership and decision state.
            with patch('graphics.review.automatic_bellow_refinement.audit', return_value={
                    'collisions': [], 'coplanarFaces': [], 'sampleDegrees': 1}):
                managed = build_review(root, source_fixture())
                (managed / 'stale.txt').write_text('stale')
                self.assertEqual(managed, build_review(root, source_fixture()))
            self.assertEqual((root / REVIEW_ROOT).resolve(), managed.resolve())
            self.assertFalse((managed / 'stale.txt').exists())
            self.assertFalse((root / 'assets').exists())
            manifest = json.loads((managed / '.gearwright-review.json').read_text())
            self.assertEqual('approved', manifest['decision']['status'])
            self.assertTrue(manifest['decision']['runtimePromotion'])
            self.assertEqual('a-forged-draw-straps', manifest['decision']['approvedCandidate'])
            self.assertEqual([], manifest['decision']['pendingCandidates'])


if __name__ == '__main__':
    unittest.main()
