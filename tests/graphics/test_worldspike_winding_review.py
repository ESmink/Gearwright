"""Regressions for the approved gravity ram, its reduction and the released carriage."""
import hashlib
import json
import math
from pathlib import Path
import unittest

import numpy as np
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import compile_shape
from graphics.review.cartography_astra import posed_boxes
from graphics.review.cartography_astra_arm import pair_penetrations
from graphics.models.parts.worldspike_gravity import LEAD, REVIEW_SHA256, build_shape


class WorldspikeWindingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.shape = compile_shape(build_shape(review=True))

    def test_installed_rig_keeps_approved_geometry_and_available_materials(self):
        reference = json.dumps(self.shape,separators=(',',':')).encode('utf-8')
        self.assertEqual(hashlib.sha256(reference).hexdigest(),REVIEW_SHA256)
        runtime = compile_shape(build_shape())
        self.assertEqual(self.shape['elements'],runtime['elements'])
        self.assertEqual(['wind-and-strike'],[clip['code'] for clip in runtime['animations']])
        blocktypes = Path(__file__).resolve().parents[2] / 'assets/gearwright/blocktypes'
        for asset in ('ground-surveyor.json','ground-surveyor-oriented.json'):
            bindings = json.loads((blocktypes/asset).read_text())['textures']
            self.assertEqual(runtime['textures'],{key: bindings[key]['base'] for key in runtime['textures']})

    def test_physical_input_rate_meshes_and_hour_of_travel(self):
        clips = {a['code']: a for a in self.shape['animations']}
        wind = clips['wind-under-load']
        start, second, stop, restart, end = [evaluate_animation(wind,f) for f in (0,30,120,180,210)]
        authored = {key['frame']: key['elements'] for key in wind['keyframes']}
        self.assertEqual(authored[120],authored[180])
        for target, pose in stop.items():
            for channel,value in pose.items():
                self.assertAlmostEqual(value,restart[target][channel],places=9)
        self.assertAlmostEqual(second['shaft-0']['rotationX'] - start['shaft-0']['rotationX'],
                               math.degrees(20), places=6)
        for i in range(3):
            def turns(j):
                name = f'shaft-{j}'
                return end[name]['rotationX'] - restart[name]['rotationX']
            self.assertAlmostEqual(turns(i), -4*turns(i+1), places=6)
        self.assertAlmostEqual(end['lifting-screw']['rotationY'] - restart['lifting-screw']['rotationY'],
                               turns(3)/24, places=6)
        full = evaluate_animation(clips['charge-travel'],100)
        self.assertAlmostEqual(full['shaft-0']['rotationX']/360, 3600*50/math.tau)
        self.assertAlmostEqual(-full['lifting-screw']['rotationY']*LEAD/360,18)
        self.assertEqual(full['striker']['offsetY'],18)

    def test_compiled_teeth_share_a_plane_and_meet_at_the_pitch_point(self):
        boxes = {b[0]: b for b in posed_boxes(self.shape,0,'charge-travel')}
        for i in range(3):
            pinion = f'pinion-{i}'
            wheel = f'wheel-{i}'
            p, w = (boxes[name+'-boss'][2]*16 for name in (pinion,wheel))
            mesh_axis = w-p
            self.assertAlmostEqual(mesh_axis[0],0)
            self.assertAlmostEqual(np.linalg.norm(mesh_axis),10)
            for name,count,radial in ((pinion,10,mesh_axis),(wheel,40,-mesh_axis)):
                cogs = [b for key,b in boxes.items() if key.startswith(name+'-cog-')]
                self.assertEqual(len(cogs),count)
                tip_axis = boxes[name+'-cog-0'][3][:,1]
                angle = math.degrees(math.atan2(np.linalg.norm(np.cross(tip_axis,radial)),tip_axis @ radial))
                # At rest a pinion tooth points into the space halfway between wheel teeth.
                self.assertAlmostEqual(angle,0 if count==10 else 180/count,places=5)
        self.assertEqual(24,sum(name.startswith('crown-tooth-') for name in boxes))

    def test_ram_lands_and_released_nuts_clear_the_screw(self):
        for clip,frame in (('charge-travel',0),('charge-travel',50),('release',12),
                           ('release',20),('release',23.5),('release',32),('release',35)):
            with self.subTest(clip=clip,frame=frame):
                boxes = posed_boxes(self.shape,frame,clip)
                index = {box[0]: i for i,box in enumerate(boxes)}
                # All fitted states fit the anchored three-block volume.
                self.assertGreaterEqual(min(min(box[5]) for box in boxes),-1e-8)
                self.assertLessEqual(max(max(box[6]) for box in boxes),3+1e-8)
                sole = boxes[index['ram-sole']]
                if (clip,frame) in (('charge-travel',0),('release',35)):
                    self.assertAlmostEqual(sole[5][1],boxes[index['ground-shoe']][6][1])
                if clip=='release' and frame>=20:
                    jaws = [i for n,i in index.items() if n.startswith(('nut-lug','jaw-body','jaw-slide'))]
                    threads = [i for n,i in index.items() if n.startswith(('screw-thread','screw-arbor'))]
                    pairs = [(j,t) for j in jaws for t in threads
                             if np.all(np.minimum(boxes[j][6],boxes[t][6]) >
                                       np.maximum(boxes[j][5],boxes[t][5]))]
                    if pairs:
                        self.assertFalse(np.any(pair_penetrations(boxes,pairs)>0))

    def test_moving_load_clears_gear_teeth_and_frame(self):
        for frame in (0,12.5,25,37.5,50,62.5,75,87.5,100):
            boxes = posed_boxes(self.shape,frame,'charge-travel')
            moving = [i for i,b in enumerate(boxes) if b[0].startswith((
                'travelling-crosshead','ram-','ballast-','striker-core',
                'witness-arm','yoke-','trip-grip')) and b[1]]
            obstacles = [i for i,b in enumerate(boxes) if b[0].startswith((
                'wheel-','pinion-','arbor-','worm-flight','gantry-post','gantry-raker',
                'crown-corbel','portal-head','register-','scale-board','journal-','ram-guide'))]
            lows=np.array([boxes[i][5] for i in obstacles])
            highs=np.array([boxes[i][6] for i in obstacles])
            pairs=[(i,obstacles[j]) for i in moving for j in np.flatnonzero(np.all(
                np.minimum(boxes[i][6],highs)-np.maximum(boxes[i][5],lows)>1e-8,axis=1))]
            collisions=[(boxes[a][0],boxes[b][0]) for (a,b),depth in
                        zip(pairs,pair_penetrations(boxes,pairs) if pairs else [],strict=True) if depth>0]
            self.assertEqual([],collisions,(frame,collisions))


if __name__=='__main__':
    unittest.main()
