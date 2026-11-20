"""Geneva kinematics, seated dwell, all-pair collision and review-only ownership."""
from __future__ import annotations

from copy import deepcopy
import json
from math import cos, radians, sin, sqrt
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np

ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT))
sys.path.insert(0,str(ROOT/'tools/graphics'))

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.reviewer import ReviewCatalog
from graphics.review.cartography_astra import (
    CANDIDATE, FRAMES, OPERATIONS, RECORD_X, STATES, SURFACE, audit,
    build_review, candidate_shape, design, index_angle, paper_projection,
    phase, posed_boxes, spring_pose, work_pose,
)


class CartographyAstraReviewTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.compiled=compile_shape(candidate_shape())

    def test_geneva_pin_stays_in_real_slot_and_index_has_real_dwell(self):
        for frame in np.arange(0,60.01,.5):
            boxes={b[0]:b for b in posed_boxes(self.compiled,float(frame))}
            pin=boxes['geneva-drive-pin'][2]*16
            angle=radians(45+index_angle(phase(frame)))
            relative=pin[:2]-np.array((RECORD_X,9))
            local=np.array(((cos(angle),sin(angle)),(-sin(angle),cos(angle))))@relative
            self.assertLess(abs(local[1]),.0011,(frame,local))
            self.assertGreaterEqual(abs(local[0]),3*(sqrt(2)-1)-.001)
            self.assertLessEqual(abs(local[0]),3.001)
        self.assertEqual(0,index_angle(-45))
        self.assertEqual(-90,index_angle(45))
        for frame in np.arange(60,241,.5):
            self.assertEqual(-90,work_pose(frame)['record-index']['rotationZ'])
        # Ending at another station is intentional, not silently "fixed" to frame zero.
        self.assertNotEqual(work_pose(0)['record-index'],work_pose(240)['record-index'])

    def test_finite_head_contact_occurs_only_after_indexing_and_then_releases(self):
        seated=[]
        for frame in np.arange(0,241,.5):
            boxes={b[0]:b for b in posed_boxes(self.compiled,float(frame))}
            bottom=boxes['read-shoe'][5][1]*16
            self.assertGreaterEqual(bottom,12.18-1e-6)
            if abs(bottom-12.18)<1e-6:
                seated.append(frame)
                self.assertEqual(-90,work_pose(frame)['record-index']['rotationZ'])
        self.assertGreater(len(seated),100)
        self.assertGreater(min(seated),60)
        self.assertLess(max(seated),240)
        self.assertGreater(work_pose(240)['compliant-shoe']['offsetY'],-1e-9)
        for driver,shoe in ((13.5,13.5),(11.8,12.18)):
            spring=spring_pose(shoe,driver)
            # Each leaf chord retains its true length and reaches the folded joint.
            for lower,upper in ((spring[0],spring[1]),(spring[2],spring[3])):
                endpoint=np.array(lower[:2])+.5*np.array((cos(radians(lower[2])),sin(radians(lower[2]))))
                np.testing.assert_allclose(endpoint,upper[:2],atol=1e-12)
                top=np.array(upper[:2])+.5*np.array((cos(radians(upper[2])),sin(radians(upper[2]))))
                self.assertAlmostEqual(driver+.85,top[1])

    def test_every_pair_audit_and_live_map_clearance(self):
        report=audit(step=.5,compiled=self.compiled)
        self.assertEqual([],report['collisions'])
        self.assertEqual([],report['paperObstructionsAllPhases'])
        self.assertEqual(481,report['samplesPerOperation'])
        lo,hi=np.array(report['boundsUnits'])
        self.assertTrue(np.all(lo>=0),report['boundsUnits'])
        self.assertTrue(np.all(hi<=(32,32,16)),report['boundsUnits'])
        self.assertGreater(report['staticBroadphasePairs'],0)
        self.assertGreater(report['movingBroadphasePairs'],0)
        paper=next(b for b in posed_boxes(self.compiled,0) if b[0]=='chart-parchment')
        lo,hi=paper_projection(paper)
        np.testing.assert_allclose(lo[:2],(0,0),atol=1e-10)
        np.testing.assert_allclose(hi[:2],(23.8,11.9),atol=1e-10)
        self.assertAlmostEqual(-.005,hi[2])

    def test_driven_return_has_face_contact_and_shoe_stays_in_hollow_guide(self):
        for frame in np.arange(0,241,.5):
            boxes={b[0]:b for b in posed_boxes(self.compiled,float(frame))}
            # These axis-aligned links must share a face, not only a line/point.
            for a,b in (('head-link-upright','head-link-bridge'),('head-link-bridge','head-return-arm')):
                overlap=(np.minimum(boxes[a][6],boxes[b][6])-np.maximum(boxes[a][5],boxes[b][5]))*16
                self.assertGreaterEqual(float(overlap.min()),-1e-9,(frame,a,b,overlap))
                self.assertEqual(2,int(np.count_nonzero(overlap>1e-6)),(frame,a,b,overlap))
                self.assertGreater(float(np.prod(overlap[overlap>1e-6])),.1)
            stem=boxes['shoe-guide-stem']
            socket=boxes['ram-socket-left']
            insertion=(min(stem[6][1],socket[6][1])-max(stem[5][1],socket[5][1]))*16
            self.assertGreaterEqual(insertion,.1-1e-9,frame)
            # Positive clearance inside the actual four-wall opening.
            self.assertGreater((stem[5][0]-socket[6][0])*16,.0199)
            self.assertGreater((boxes['ram-socket-right'][5][0]-stem[6][0])*16,.0199)
            self.assertGreater((stem[5][2]-boxes['ram-socket-front'][6][2])*16,.0199)
            self.assertGreater((boxes['ram-socket-back'][5][2]-stem[6][2])*16,.0199)

    def test_audit_rejects_static_and_same_animated_owner_overlap(self):
        compiled=deepcopy(self.compiled)
        block=deepcopy(next(e for e in compiled['elements'] if e['name']=='left-foot'))
        block['name']='injected-static-overlap'
        compiled['elements'].append(block)
        moving=next(e for e in compiled['elements'] if e['name']=='input-shaft')
        duplicate=deepcopy(next(e for e in moving['children'] if e['name']=='temporal-hub'))
        duplicate['name']='injected-same-owner-overlap'
        moving['children'].append(duplicate)
        report=audit(step=240,compiled=compiled)
        pairs={tuple(item['parts']) for item in report['collisions']}
        self.assertIn(tuple(sorted(('injected-static-overlap','left-foot'))),pairs)
        self.assertIn(tuple(sorted(('injected-same-owner-overlap','temporal-hub'))),pairs)

    def test_contacts_are_named_cuboids_and_animation_targets_have_no_base_rotation(self):
        d=design()
        names={e.name for e in d.shape.elements if e.faces}
        for pair,entry in d.contacts.items():
            self.assertEqual(2,len(pair))
            self.assertTrue(set(pair)<=names,pair)
            self.assertGreater(entry['maximumPenetrationUnits'],0)
            self.assertTrue(entry['reason'])
        targets=set(work_pose(0))
        for e in d.shape.elements:
            if e.name in targets:
                self.assertTrue(e.pivot,e.name)
                self.assertEqual((0,0,0),e.rotation.values(),e.name)
        for animation in self.compiled['animations']:
            self.assertEqual(FRAMES,animation['quantityframes'])
            self.assertEqual('Hold',animation['onAnimationEnd'])

    def test_managed_package_replaces_only_its_review_directory(self):
        with tempfile.TemporaryDirectory() as temporary:
            root=Path(temporary)
            managed=build_review(root,audit_step=40)
            (managed/'stale.txt').write_text('old')
            again=build_review(root,audit_step=40)
            self.assertEqual(managed.resolve(),again.resolve())
            self.assertFalse((managed/'stale.txt').exists())
            self.assertFalse((root/'assets').exists())
            self.assertFalse((managed.parent/'.current-build').exists())
            catalog=ReviewCatalog(root,managed)
            self.assertEqual({CANDIDATE},{item['id'] for item in catalog.candidates})
            manifest=json.loads((managed/'.gearwright-review.json').read_text())
            self.assertEqual(list(STATES),manifest['states'])
            self.assertEqual(list(OPERATIONS),manifest['animations'])
            self.assertEqual(json.loads(json_bytes(SURFACE)),manifest['surface'])
            self.assertFalse(manifest['decision']['runtimePromotion'])
            self.assertEqual('awaiting-maintainer',manifest['decision']['status'])


if __name__=='__main__':
    unittest.main()
