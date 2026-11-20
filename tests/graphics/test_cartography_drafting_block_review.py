"""Underframe review ownership, surface geometry and finite-action contracts."""
from __future__ import annotations

import json
import hashlib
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
from graphics.review.cartography_drafting_block import (
    CANDIDATE,FRAMES,OPERATIONS,STATES,SURFACE,audit,build_review,candidate_shape,
    paper_projection,parked_paper_clearance,posed_boxes,runtime_shapes,work_pose,
)
from graphics.models.parts._cartography_drafting_parked import METADATA


class CartographyDraftingBlockReviewTests(unittest.TestCase):
    def test_managed_review_replaces_current_without_runtime_outputs(self):
        with tempfile.TemporaryDirectory() as temporary:
            root=Path(temporary)
            managed=build_review(root)
            (managed/'stale.shape.json').write_text('{}')
            rebuilt=build_review(root)
            self.assertEqual(managed.resolve(),rebuilt.resolve())
            self.assertFalse((managed/'stale.shape.json').exists())
            self.assertFalse((root/'assets').exists())
            self.assertFalse((managed.parent/'.current-build').exists())
            self.assertFalse((managed.parent/'.current-old').exists())
            catalog=ReviewCatalog(root,managed)
            self.assertEqual({CANDIDATE},{item['id'] for item in catalog.candidates})
            manifest=json.loads((managed/'.gearwright-review.json').read_text())
            self.assertEqual(list(STATES),manifest['states'])
            self.assertTrue(manifest['decision']['runtimePromotion'])
            self.assertEqual('approved',manifest['decision']['status'])
            self.assertEqual(METADATA['reviewedAssemblySha256'],manifest['decision']['reviewedAssemblySha256'])

    def test_surface_is_orthonormal_two_to_one_and_in_front_of_paper(self):
        u,v,normal=(np.array(SURFACE[key]) for key in ('uUnit','vUnit','outwardNormal'))
        np.testing.assert_allclose(np.linalg.norm([u,v,normal],axis=1),1,atol=1e-12)
        self.assertAlmostEqual(0,float(u@v))
        np.testing.assert_allclose(np.cross(u,v),-normal,atol=1e-12)
        self.assertEqual(2,SURFACE['widthUnits']/SURFACE['heightUnits'])
        self.assertEqual((23.8,11.9),(SURFACE['widthUnits'],SURFACE['heightUnits']))
        compiled=compile_shape(candidate_shape())
        paper=next(b for b in posed_boxes(compiled,0) if b[0]=='chart-parchment')
        center=np.array(SURFACE['originUnits'])+u*11.9+v*5.95
        # Projection to the visible north face of a .12-unit paper cuboid.
        front=paper[2]*16+normal*.06
        np.testing.assert_allclose(center-front,normal*.005,atol=1e-10)

    def test_animation_is_finite_idle_parked_and_contacts_clear(self):
        compiled=compile_shape(candidate_shape())
        self.assertEqual(set(OPERATIONS),{a['code'] for a in compiled['animations']})
        for animation in compiled['animations']:
            self.assertEqual(FRAMES,animation['quantityframes'])
            self.assertEqual('Hold',animation['onAnimationEnd'])
            self.assertEqual('Stop',animation['onActivityStopped'])
        first,last=posed_boxes(compiled,0),posed_boxes(compiled,119)
        for a,b in zip(first,last):
            np.testing.assert_allclose(a[2],b[2],atol=1e-10,err_msg=a[0])
            np.testing.assert_allclose(a[3],b[3],atol=1e-10,err_msg=a[0])
        report=audit(step=1)
        self.assertEqual([],report['collisions'])
        self.assertGreaterEqual(report['samples'],FRAMES)
        self.assertIn(['nib-cam-rise','nib-follower-plunger'],
                      [contact['targets'] for contact in report['contactInterfaces']])
        lo,hi=np.array(report['boundsUnits'])
        self.assertTrue(np.all(lo>=0),report['boundsUnits'])
        self.assertTrue(np.all(hi<=(32,32,16)),report['boundsUnits'])
        for name in ('plotting-bridge','pen-lift','nib-cam-follower'):
            self.assertEqual(work_pose(0)[name],work_pose(8)[name])
            for key,value in work_pose(119)[name].items():
                if not isinstance(value,bool): self.assertAlmostEqual(0,value)

    def test_every_moving_part_parks_beyond_the_visible_paper(self):
        compiled=compile_shape(candidate_shape())
        for operation in OPERATIONS:
            for frame in (0,8,111,119):
                # All public operations share the same physical work cycle.
                self.assertEqual(work_pose(frame),work_pose(frame,operation))
                clearance=parked_paper_clearance(compiled,frame)
                self.assertEqual([],clearance['obstructions'],(operation,frame))
                self.assertAlmostEqual(.5,clearance['upperEdgeGapUnits'])
                self.assertAlmostEqual(15.55,clearance['movingBoardVMaxUnits'])
                self.assertAlmostEqual(-3.4,clearance['movingBoardZMinUnits'])
        active=posed_boxes(compiled,59.5)
        nib=next(box for box in active if box[0]=='pen-nib')
        lo,hi=paper_projection(nib)
        self.assertGreater(lo[0],0)
        self.assertLess(hi[0],SURFACE['widthUnits'])
        self.assertGreater(lo[1],0)
        self.assertLess(hi[1],SURFACE['heightUnits'])
        self.assertAlmostEqual(-1.5,work_pose(59.5)['plotting-bridge']['offsetY'])
        self.assertEqual(work_pose(59.5)['plotting-bridge'],work_pose(59.5)['y-yoke'])

    def test_runtime_partitions_preserve_each_rendered_face_exactly_once(self):
        shapes=runtime_shapes()
        for kind,shape in shapes.items():
            self.assertEqual(f'cartography-table-{kind}',shape.id)
            compile_shape(shape)
        def rendered(shape):
            return {e.name for e in shape.elements if e.faces}
        frame,moving,inventory=(rendered(shapes[key]) for key in ('frame','mechanism','inventory'))
        self.assertFalse(frame&moving)
        self.assertEqual(inventory,frame|moving)
        self.assertIn('chart-parchment',frame)
        self.assertIn('temporal-drive-hub',moving)
        self.assertEqual([],shapes['frame'].animations)
        self.assertEqual(3,len(shapes['mechanism'].animations))

    def test_historical_drafting_reference_preserves_its_reviewed_geometry(self):
        expected='f41f0906bd30012b273b886c59a028533758f36fa370c56b76f49b579d63a9fe'
        digest=hashlib.sha256(json_bytes(compile_shape(candidate_shape()))).hexdigest()
        self.assertEqual(expected,digest)
        self.assertEqual(expected,METADATA['reviewedAssemblySha256'])
        self.assertEqual('generated/cartography-block-review/current/drafting-underframe/assembly.shape.json',METADATA['reviewReference'])


if __name__=='__main__':
    unittest.main()
