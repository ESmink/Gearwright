"""Review-only four-station cartography register; never emits runtime assets."""
from __future__ import annotations

import argparse
from collections import OrderedDict
from dataclasses import replace
import json
from math import asin, atan2, cos, degrees, pi, radians, sin, sqrt
from pathlib import Path
import shutil

import numpy as np

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.geometry import _matrix
from gearwright_graphics.model import Animation, Keyframe, ModelPackage, Shape, Vec3
from graphics.models.parts.cartography_table import SURFACE

REVIEW_ROOT = Path('generated/cartography-astra-review')
CANDIDATE = 'geneva-record-register'
STATES = ('assembly', 'exposed-mechanism')
OPERATIONS = ('record-transfer',)
FPS, FRAMES = 30, 241
INPUT_X, AXIS_Y, PIN_RADIUS = 10.0, 9.0, 3.0
RECORD_X = INPUT_X + PIN_RADIUS * sqrt(2)
HEAD_RADIUS = .85


def spring_pose(shoe,driver):
    bottom,top=shoe+.22,driver+.85
    half=(top-bottom)/2
    width=sqrt(.5**2-half**2)
    angle=degrees(asin(half/.5))
    return ((.18,bottom,angle),(.18+width,bottom+half,180-angle),
            (-.18,bottom,180-angle),(-.18-width,bottom+half,angle))


def phase(frame):
    """Eight seconds: index 0..2s, dwell 2..8s; shaft never resets mid-cycle."""
    return -45 + 360 * min(240, max(0, frame)) / 240


def index_angle(phi):
    if phi >= 45:
        return -90.0
    # Pin is at r(cos phi,sin phi), wheel centre at (sqrt(2)r,0).
    angle = degrees(atan2(sin(radians(phi)), cos(radians(phi))-sqrt(2)))
    if angle < 0:
        angle += 360
    return angle - 225


def work_pose(frame, operation='record-transfer'):
    phi = phase(frame)
    if operation not in OPERATIONS:
        raise ValueError('Unknown operation')
    radius = HEAD_RADIUS
    travel = radius*cos(radians(phi))
    shoe = max(12.18, 12.65+travel)
    spring=spring_pose(shoe,12.65+travel)
    initial=spring_pose(12.65+.85/sqrt(2),12.65+.85/sqrt(2))
    return {
        'input-shaft': {'rotationZ': phi+45, 'rotShortestDistanceZ': False},
        'record-index': {'rotationZ': index_angle(phi), 'rotShortestDistanceZ': False},
        'head-eccentric': {'rotationZ': phi+45, 'rotShortestDistanceZ': False},
        'head-crosshead': {'offsetY': travel-.85/sqrt(2)},
        'compliant-shoe': {'offsetY': shoe-(12.65+.85/sqrt(2))},
        **{f'spring-leaf-{i+1}': {'offsetX':p[0]-initial[i][0], 'offsetY':p[1]-initial[i][1],
            'rotationZ':p[2]} for i,p in enumerate(spring)},
    }


class Design:
    def __init__(self):
        self.shape = Shape('cartography-astra-register')
        self.contacts = {}
        self.wood = self.shape.texture('oak','game:block/wood/planks/oak1',size=(32,32))
        self.brass = self.shape.texture('brass','game:block/metal/plate/brass',size=(32,32))
        self.bronze = self.shape.texture('bronze','game:block/metal/sheet/tinbronze1',size=(32,32))
        self.temporal = self.shape.texture('temporal','game:item/resource/temporalgear',size=(32,32))
        self.paper = self.shape.texture('paper','game:item/lore/item-paper-blank',size=(32,32))

    def join(self,a,b,reason,limit=.5):
        self.contacts[tuple(sorted((a,b)))] = {'reason':reason,'maximumPenetrationUnits':limit}

    def box(self,name,lo,hi,material=None,**kw):
        return self.shape.box(name,lo,hi,texture=material or self.wood,**kw)

    def pivot(self,name,xyz,rotation=None,parent=None):
        ref=self.shape.pivot(name,xyz,parent=parent)
        if rotation is not None:
            self.shape.elements[-1]=replace(self.shape.elements[-1],rotation=Vec3.of(rotation))
        return ref

    def journal(self,name,x,y,z,inner=.24,outer=.55):
        for side,lo,hi in (
            ('left',(x-outer,y-outer,z-.25),(x-inner,y+outer,z+.25)),
            ('right',(x+inner,y-outer,z-.25),(x+outer,y+outer,z+.25)),
            ('bottom',(x-inner,y-outer,z-.25),(x+inner,y-inner,z+.25)),
            ('top',(x-inner,y+inner,z-.25),(x+inner,y+outer,z+.25)),
        ):
            self.box(f'{name}-{side}',lo,hi,self.bronze)
        self.box(f'{name}-stand',(x-.7,3.2 if z<3.4 else 3,z-.4),(x+.7,y-.55,z+.4))

    def temporal_wheel(self,parent):
        radius=2.2
        for i in range(8):
            n=f'temporal-rim-{i}'
            self.box(n,(-radius*.38,radius*.74,-2.5),(radius*.38,radius*.94,-2.05),
                     self.temporal,parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*45))
            self.join(n,f'temporal-rim-{(i+1)%8}','Adjacent segments of the single temporal wheel rim',.3)
        for i in range(12):
            n=f'temporal-tooth-{i}'
            self.box(n,(-.17,radius*.87,-2.46),(.17,radius*1.12,-2.09),
                     self.temporal,parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*30))
            for j in range(8):
                if abs((i*30-j*45+180)%360-180)<=30:
                    self.join(n,f'temporal-rim-{j}','Temporal tooth root cast into its adjacent rim segment',.3)
        self.box('temporal-hub',(-.5,-.5,-2.65),(.5,.5,-1.85),self.temporal,parent=parent)
        for i in range(4):
            n=f'temporal-spoke-{i}'
            self.box(n,(-.16,.45,-2.42),(.16,1.85,-2.13),self.temporal,
                     parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*90))
            self.join(n,'temporal-hub','Spoke tenon in the temporal hub',.08)
            self.join(n,f'temporal-rim-{i*2}','Spoke tenon in the temporal rim',.25)
        self.join('temporal-hub','input-axle','Keyed temporal input hub on its supported axle',.67)


def design(state='assembly'):
    if state not in STATES:
        raise ValueError('Unknown review state')
    d=Design(); s=d.shape
    # Broad low underframe; members meet at faces instead of hiding intersections.
    for side,x in (('left',1.0),('right',28.6)):
        d.box(f'{side}-foot',(x-.4,0,.8),(x+2.8,1.1,15.2))
        for end,z,height in (('front',1.4,15.3),('rear',12.6,22)):
            d.box(f'{side}-{end}-leg',(x,1.1,z),(x+2.4,height,z+2))
        d.box(f'{side}-side-tie',(x,4,3.4),(x+2.4,5.2,12.6))
    d.box('engine-bed',(3.4,2,3.4),(28.6,3,12.6))
    d.box('lower-front-stretcher',(3.4,2,1.4),(28.6,3.2,3.4))
    d.box('lower-rear-stretcher',(3.4,2,12.6),(28.6,3.2,14.6))
    d.box('front-apron',(3.4,14.6,1.4),(28.6,15.3,3.4))
    d.box('rear-apron',(3.4,20.6,12.6),(28.6,22,14.6))
    # Frame fittings are thin face-mounted wear/fastening strips.
    for side,x in (('left',1),('right',28.6)):
        for end,z in (('front',1.3),('rear',14.6)):
            d.box(f'{side}-{end}-strap',(x,12,z),(x+2.4,12.55,z+.1),d.brass)
    # Preserve the existing live-map contract exactly, without rails across it.
    desk=d.pivot('drafting-plane',(16,16.4,1.5),(55,0,0))
    d.box('drafting-board',(-15.1,-.3,-.1),(15.1,14.1,1),parent=desk)
    d.box('chart-parchment',(-11.9,1,-.23),(11.9,12.9,-.11),d.paper,
          uv=(6,5,24,27),parent=desk)
    d.box('pencil-ledge',(-12.8,-.55,-1.1),(12.8,.15,-.1),parent=desk)
    for side,x in (('left',-14),('right',12.5)):
        d.box(f'{side}-board-edge',(x,.25,-.35),(x+1.5,13.6,-.1),parent=desk)
    # Front saddles carry the board, with exact named construction intersections.
    for side,x in (('left',2.2),('right',28.8)):
        d.box(f'{side}-board-saddle',(x,15.3,2),(x+1,15.7,3))
        d.join(f'{side}-board-saddle','drafting-board','Inclined board seated in a shallow saddle notch',.45)
        d.box(f'{side}-rear-board-saddle',(x,22,12.6),(x+1,23.1,13.2))
        d.join(f'{side}-rear-board-saddle','drafting-board','Rear support fills the leg-to-board gap with a shallow seated notch',.25)
    # Indexing mechanism: input and output have two actual shaft journals.
    d.journal('input-front-bearing',INPUT_X,AXIS_Y,2.9)
    d.journal('input-rear-bearing',INPUT_X,AXIS_Y,11.1)
    d.journal('record-front-bearing',RECORD_X,AXIS_Y,5.0)
    d.journal('record-rear-bearing',RECORD_X,AXIS_Y,9.1)
    input_ref=d.pivot('input-shaft',(INPUT_X,AXIS_Y,6.0))
    d.box('input-axle',(-.16,-.16,-3.6),(.16,.16,5.92),d.bronze,parent=input_ref)
    d.temporal_wheel(input_ref)
    # The large crank pin lives in the Geneva plane, beyond the crank arm.
    crank=d.pivot('geneva-crank-orientation',(0,0,0),(0,0,-45),parent=input_ref)
    d.box('geneva-crank-arm',(-.35,-.24,-.4),(3.14,.24,-.08),d.bronze,parent=crank)
    d.box('geneva-drive-pin',(2.89,-.11,-.08),(3.11,.11,1.45),d.bronze,parent=crank)
    for i in range(4):
        n=f'geneva-pin-roller-{i}'
        d.box(n,(3-.1848,-.07655,.82),(3+.1848,.07655,1.42),d.bronze,parent=crank,
              rotation_origin=(3,0,0),rotation=(0,0,i*45))
        d.join(n,'geneva-drive-pin','Four overlapping diametral bars form the faceted bronze roller',.25)
        for j in range(i):
            d.join(n,f'geneva-pin-roller-{j}','Connected facets of the same approximately round roller',.4)
    d.join('geneva-crank-arm','input-axle','Crank boss keyed on the input axle',.48)
    # The four radial slots are real holes assembled from disjoint cuboids.
    orient=d.pivot('record-orientation',(RECORD_X,AXIS_Y,7.1),(0,0,45))
    wheel=d.pivot('record-index',(0,0,0),parent=orient)
    d.box('record-axle',(-.16,-.16,-2.6),(.16,.16,2.4),d.bronze,parent=wheel)
    d.box('record-hub',(-.9,-.9,-.26),(.9,.9,.26),parent=wheel)
    d.join('record-hub','record-axle','Oak index hub keyed onto its own bronze shaft',1.07)
    for i in range(4):
        quadrant=d.pivot(f'record-quadrant-{i}',(0,0,0),(0,0,i*90),parent=wheel)
        names=[]
        for suffix,lo,hi in (
            ('horizontal',(.24,.24,-.23),(3.05,1.2,.23)),
            ('vertical',(.24,1.2,-.23),(1.2,3.05,.23)),
            ('corner',(1.2,1.2,-.23),(2.13,2.13,.23)),
        ):
            n=f'record-sector-{i}-{suffix}'; names.append(n)
            d.box(n,lo,hi,parent=quadrant)
            if suffix=='horizontal':
                d.join(n,'record-hub','Quadrant web mortised into the central index hub',.5)
        # Bronze strips line each side of a real .4-unit-wide radial slot.
        for suffix,lo,hi in (
            ('horizontal',(.95,.20,-.28),(3.05,.24,.28)),
            ('vertical',(.20,.95,-.28),(.24,3.05,.28)),
        ):
            n=f'slot-wear-{i}-{suffix}'
            d.box(n,lo,hi,d.bronze,parent=quadrant)
            d.join('geneva-drive-pin',n,'Driving pin side contact in the named radial slot; active indexing only',.11)
            for j in range(4):
                d.join(f'geneva-pin-roller-{j}',n,'Faceted roller side contact in the named radial slot; active indexing only',.012)
        # Four captive tablets: identical geometry makes quarter-turn symmetry explicit.
        tab=d.pivot(f'tablet-seat-{i}',(0,0,0),(0,0,i*90-45),parent=wheel)
        d.box(f'tablet-{i}',(-.65,2.82,-.32),(.65,3.15,.32),d.brass,parent=tab)
        for n in names:
            d.join(f'tablet-{i}',n,'Captive registration tablet seated in its oak radial pocket',.33)
        d.join('read-shoe',f'tablet-{i}','Compliant head seated on the selected stationary tablet during dwell',.015)
        for k in range(3):
            d.box(f'tablet-{i}-register-mark-{k}',(-.42+k*.3,3.15,-.18),(-.3+k*.3,3.18,.18),d.bronze,parent=tab)
            d.join('read-shoe',f'tablet-{i}-register-mark-{k}','Raised registry contacts seat in the compliant read face during dwell',.035)
    # Gentle friction brake is always engaged; no invisible Geneva locking disk.
    d.box('friction-shoe',(RECORD_X+.45,AXIS_Y-.25,7.36),(RECORD_X+.85,AXIS_Y+.25,7.49),d.bronze)
    d.box('friction-spring',(RECORD_X+.55,AXIS_Y-.15,7.49),(RECORD_X+.75,AXIS_Y+.15,8.2),d.bronze)
    d.box('friction-mount',(RECORD_X+.45,3,8.2),(RECORD_X+1.05,9.4,8.6))
    # The head eccentric is a separate keyed crank on the same physical axle.
    eo=d.pivot('head-eccentric-orientation',(INPUT_X,AXIS_Y,12.0),(0,0,-45))
    eccentric=d.pivot('head-eccentric',(0,0,0),parent=eo)
    d.box('head-crank-arm',(-.34,-.25,-.25),(.34,1.1,-.1),d.bronze,parent=eccentric)
    selector=d.pivot('head-pin-seat',(0,.85,0),parent=eccentric)
    d.box('head-crank-pin',(-.12,-.12,-.02),(.12,.12,.58),d.bronze,parent=selector)
    d.box('head-pin-shoulder',(-.18,-.14,.06),(.18,.14,.16),d.brass,parent=selector)
    d.join('head-crank-pin','head-pin-shoulder','Eccentric pin shoulder retains the positive-drive crosshead',.29)
    for i in range(4):
        n=f'head-pin-roller-{i}'
        d.box(n,(-.1571,-.0651,.18),(.1571,.0651,.42),d.bronze,parent=selector,
              rotation_origin=(0,0,0),rotation=(0,0,i*45))
        d.join(n,'head-crank-pin','Facets of the small round crosshead follower on its pin',.26)
        for j in range(i):
            d.join(n,f'head-pin-roller-{j}','Connected facets of the same crosshead follower',.34)
    d.join('head-crank-arm','input-axle','Second eccentric keyed to the same continuously supported shaft',.48)
    # A slotted crosshead is positively driven in both directions.
    h0=.85/sqrt(2)
    head=d.pivot('head-crosshead',(INPUT_X,AXIS_Y+h0,12.3))
    for suffix,lo,hi in (
        ('lower',(-1.2,-.34,-.12),(1.2,-.17,.12)),
        ('upper',(-1.2,.17,-.12),(1.2,.34,.12)),
        ('left',(-1.4,-.34,-.12),(-1.2,.34,.12)),
        ('right',(1.2,-.34,-.12),(1.4,.34,.12)),
    ):
        d.box(f'head-yoke-{suffix}',lo,hi,d.bronze,parent=head)
        d.join('head-crank-pin',f'head-yoke-{suffix}','Selected eccentric pin bears inside the crosshead slot',.035)
        for j in range(4):
            d.join(f'head-pin-roller-{j}',f'head-yoke-{suffix}',
                   'Faceted roller bears on the positive-drive crosshead slot; bounded cuboid approximation',.012)
    d.box('head-link-upright',(-.25,.34,-.12),(.25,4.8,.12),parent=head)
    d.box('head-link-bridge',(-.25,4.8,-.12),(RECORD_X-INPUT_X+.25,5.3,.12),parent=head)
    d.box('head-return-arm',(RECORD_X-INPUT_X-.25,4.8,-4.95),(RECORD_X-INPUT_X+.25,5.3,-.12),parent=head)
    d.box('head-ram',(RECORD_X-INPUT_X-.18,5.15,-5.38),(RECORD_X-INPUT_X+.18,7.5,-4.95),d.bronze,parent=head)
    d.join('head-ram','head-return-arm','Ram tenon secured to the driven crosshead return',.44)
    for side,lo,hi in (
        ('left',(-.3,4.5,-.25),(-.14,5.15,.25)),
        ('right',(.14,4.5,-.25),(.3,5.15,.25)),
        ('front',(-.14,4.5,-.25),(.14,5.15,-.14)),
        ('back',(-.14,4.5,.14),(.14,5.15,.25)),
    ):
        d.box(f'ram-socket-{side}',(lo[0]+RECORD_X-INPUT_X,lo[1],lo[2]-5.2),
              (hi[0]+RECORD_X-INPUT_X,hi[1],hi[2]-5.2),d.bronze,parent=head)
        d.join(f'ram-socket-{side}','head-return-arm','Socket walls keyed to the return arm shoulder',.3)
    # Ram and crosshead run in open, visible square bearing cages.
    for name,x,z,y in (('ram',RECORD_X,7.1,15.3),('crosshead',INPUT_X,12.3,12.0)):
        for side,lo,hi in (
            ('left',(x-.6,y,z-.55),(x-.28,y+.4,z+.55)),
            ('right',(x+.28,y,z-.55),(x+.6,y+.4,z+.55)),
            ('front',(x-.28,y,z-.55),(x+.28,y+.4,z-.28)),
            ('rear',(x-.28,y,z+.28),(x+.28,y+.4,z+.55)),
        ):
            d.box(f'{name}-guide-{side}',lo,hi,d.bronze)
        reach=3.8 if name=='ram' else 2.0
        d.box(f'{name}-guide-post',(x+reach,3.2 if z>12 else 3,z-.55),(x+reach+.65,y+.4,z+.55))
        d.box(f'{name}-guide-bracket',(x+.6,y,z-.55),(x+reach,y+.4,z+.55))
    # Separate guided shoe stops on the tablet; a short leaf stack takes overtravel.
    shoe0=12.65+h0
    shoe=d.pivot('compliant-shoe',(RECORD_X,shoe0,7.1))
    d.box('read-shoe',(-.48,0,-.28),(.48,.18,.28),d.bronze,parent=shoe)
    d.box('shoe-guide-stem',(-.12,.18,-.12),(.12,.95,.12),d.bronze,parent=shoe)
    for side,x in (('left',-.32),('right',.14)):
        d.box(f'shoe-spring-seat-{side}',(x,.18,-.23),(x+.18,.22,.23),d.bronze,parent=shoe)
    for i,(x,y,angle) in enumerate(spring_pose(shoe0,shoe0),1):
        leaf=d.pivot(f'spring-leaf-{i}',(RECORD_X+x,y,7.1))
        d.box(f'leaf-spring-{i}',(0,-.015,-.2),(.5,.015,.2),d.bronze,parent=leaf)
        d.join(f'leaf-spring-{i}',f'shoe-spring-seat-{"right" if i<3 else "left"}',
               'Thin folded bronze leaf anchored at its shoe seat',.035)
        d.join(f'leaf-spring-{i}',f'ram-socket-{"right" if i<3 else "left"}',
               'Thin folded bronze leaf anchored under the ram socket',.035)
    d.join('leaf-spring-1','leaf-spring-2','Two straight chords represent one flexing folded leaf at its bend',.04)
    d.join('leaf-spring-3','leaf-spring-4','Two straight chords represent one flexing folded leaf at its bend',.04)
    # Small separate archive drawer fills the right underframe, without a false drive.
    d.box('archive-floor',(21,5,6),(27.3,5.5,12))
    d.box('archive-back',(21,5.5,11.5),(27.3,11.8,12))
    d.box('archive-left',(21,5.5,6),(21.5,11.8,11.5))
    d.box('archive-right',(26.8,5.5,6),(27.3,11.8,11.5))
    for i in range(4):
        d.box(f'archive-divider-{i}',(21.5,6.5+i*1.25,6),(26.8,6.7+i*1.25,11.5))
        d.box(f'archive-ledger-{i}',(22,6.7+i*1.25,6.4),(26.3,7.05+i*1.25,10.8),d.paper,uv=(6,5,24,27))
    for side,x in (('left',21),('right',26.8)):
        d.box(f'archive-{side}-leg',(x,3,6),(x+.5,5,12))
    # Every target is a zero-base-rotation pivot; orientation lives in static parents.
    for operation in OPERATIONS:
        keys=tuple(Keyframe(frame,OrderedDict((n,OrderedDict(p)) for n,p in work_pose(frame,operation).items()))
                   for frame in range(FRAMES))
        s.animations.append(Animation(operation,operation,FRAMES,keys,version=1,
                            on_activity_stopped='Stop',on_animation_end='Hold'))
    if state=='exposed-mechanism':
        removed={'drafting-board','chart-parchment','pencil-ledge','left-board-edge','right-board-edge',
                 'front-apron','rear-apron'}
        s.elements=[e for e in s.elements if e.name not in removed]
    return d


def candidate_shape(state='assembly'):
    return design(state).shape


def posed_boxes(compiled,frame,operation='record-transfer'):
    """Independent OBB traversal. Ownership is metadata, NEVER a pair exclusion."""
    animation=next(a for a in compiled['animations'] if a['code']==operation)
    poses=evaluate_animation(animation,frame)
    boxes=[]
    def visit(elements,parent,moving=False):
        for element in elements:
            name=element['name']; start,end=(np.array(element[k],float) for k in ('from','to'))
            matrix=parent @ _matrix(dict(element,**poses.get(name,{})))
            is_moving=moving or name in poses
            if element.get('faces'):
                half=(end-start)/32
                center=(matrix @ np.r_[(start+end)/32,1])[:3]
                axes=matrix[:3,:3]; extent=np.abs(axes)@half
                boxes.append((name,is_moving,center,axes,half,center-extent,center+extent))
            child=np.eye(4); child[:3,3]=start/16
            visit(element.get('children',[]),matrix@child,is_moving)
    visit(compiled['elements'],np.eye(4))
    return boxes


def penetration(a,b):
    """Full separating-axis OBB test, returns minimum separating translation."""
    delta=b[2]-a[2]; minimum=float('inf')
    for direction in [*a[3].T,*b[3].T,*[np.cross(x,y) for x in a[3].T for y in b[3].T]]:
        length=np.linalg.norm(direction)
        if length<1e-9: continue
        direction=direction/length
        overlap=np.abs(direction@a[3])@a[4]+np.abs(direction@b[3])@b[4]-abs(delta@direction)
        if overlap<=1e-8: return 0.0
        minimum=min(minimum,float(overlap)*16)
    return minimum


def paper_projection(box):
    basis=np.array([SURFACE[k] for k in ('uUnit','vUnit','outwardNormal')])
    center=basis@(box[2]*16-np.array(SURFACE['originUnits']))
    extent=np.abs(basis@box[3])@(box[4]*16)
    return center-extent,center+extent


def audit(*,step=.5,compiled=None):
    d=design(); compiled=compiled or compile_shape(d.shape)
    frames=np.arange(0,240+step/2,step)
    collisions={}; observed={}; obstructions=set(); minimum=np.full(3,np.inf); maximum=-minimum
    static_pairs=set(); moving_pairs=set()
    for operation in OPERATIONS:
        for frame in frames:
            boxes=posed_boxes(compiled,float(frame),operation)
            lows,highs=np.array([b[5] for b in boxes]),np.array([b[6] for b in boxes])
            minimum=np.minimum(minimum,lows.min(0)); maximum=np.maximum(maximum,highs.max(0))
            for i,box in enumerate(boxes):
                lo,hi=paper_projection(box)
                if hi[2]>1e-7 and hi[0]>0 and lo[0]<23.8 and hi[1]>0 and lo[1]<11.9:
                    obstructions.add(box[0])
                possible=np.where(np.all(np.minimum(highs,box[6])-np.maximum(lows,box[5])>1e-8,axis=1)
                                  &(np.arange(len(boxes))>i))[0]
                for j in possible:
                    other=boxes[j]; pair=tuple(sorted((box[0],other[0])))
                    static=not box[1] and not other[1]
                    if static and pair in static_pairs: continue
                    if static: static_pairs.add(pair)
                    else: moving_pairs.add(pair)
                    depth=penetration(box,other)
                    if not depth: continue
                    allow=d.contacts.get(pair)
                    valid=allow is not None and depth<=allow['maximumPenetrationUnits']+1e-6
                    if allow and 'active indexing only' in allow['reason'] and phase(frame)>46:
                        valid=False
                    if allow and 'during dwell' in allow['reason'] and phase(frame)<45:
                        valid=False
                    detail={'parts':list(pair),'operation':operation,'frame':float(frame),
                            'penetrationUnits':round(depth,6),'staticConstruction':static}
                    if valid:
                        previous=observed.get(pair)
                        if previous is None or depth>previous['penetrationUnits']:
                            observed[pair]={**detail,**allow}
                    elif pair not in collisions or depth>collisions[pair]['penetrationUnits']:
                        collisions[pair]=detail
    return {'samplesPerOperation':len(frames),'samplingStepFrames':step,'operations':list(OPERATIONS),
            'pairPolicy':'Every rendered cuboid pair; no static/assembly/animated-owner exemptions',
            'staticBroadphasePairs':len(static_pairs),'movingBroadphasePairs':len(moving_pairs),
            'boundsUnits':[(minimum*16).round(6).tolist(),(maximum*16).round(6).tolist()],
            'paperObstructionsAllPhases':sorted(obstructions),'collisions':list(collisions.values()),
            'nominalContactGeometry':{'genevaSlotWidthUnits':.4,'genevaRollerDiameterUnits':.4,
                'facetedGenevaRollerMaximumRadialReliefUnits':.0152,
                'crossheadSlotWidthUnits':.34,'crossheadRollerDiameterUnits':.34,
                'facetedCrossheadRollerMaximumRadialReliefUnits':.0129,
                'shaftJournalInnerHalfWidthUnits':.24,'rotatingSquareShaftCornerRadiusUnits':sqrt(2)*.16,
                'headSeatedHeightUnits':12.18,'headFullStrokeUnits':1.7,
                'headMaximumComplianceUnits':.38,'indexCompleteFrame':60,
                'sampledHeadSeatedFrames':[float(f) for f in frames if 12.65+.85*cos(radians(phase(f)))<=12.18]},
            'observedNamedContacts':list(observed.values()),
            'declaredNamedContacts':[{'parts':list(pair),**entry} for pair,entry in sorted(d.contacts.items())]}


def build_review(root,*,audit_step=.5):
    root=Path(root).resolve(); review=(root/REVIEW_ROOT).resolve()
    managed,staging,backup=(review/n for n in ('current','.current-build','.current-old'))
    for path in (review,managed,staging,backup): path.relative_to(root)
    review.mkdir(parents=True,exist_ok=True)
    for path in (staging,backup):
        if path.exists(): shutil.rmtree(path)
    package=ModelPackage('cartography_astra_review')
    for state in STATES:
        package.shape(candidate_shape(state),f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/{state}.shape.json')
    build_package(package,root,write=True)
    evidence=audit(step=audit_step)
    (staging/'clearance.json').write_bytes(json_bytes(evidence))
    (staging/'.gearwright-review.json').write_bytes(json_bytes({
        'version':1,'source':'graphics/review/cartography_astra.py','managedPath':f'{REVIEW_ROOT.as_posix()}/current',
        'candidates':[CANDIDATE],'states':list(STATES),'animations':list(OPERATIONS),
        'decision':{'status':'awaiting-maintainer','runtimePromotion':False},'surface':SURFACE,
        'mechanism':{'genevaPinRadiusUnits':3,'axisDistanceUnits':PIN_RADIUS*sqrt(2),'stations':4,
            'indexDegrees':-90,'indexSeconds':[0,2],'dwellSeconds':[2,8],
            'headStrokeRadiusUnits':HEAD_RADIUS,'paperNavigation':'manual; automatic focus excluded'},
        'limitations':['CPU diagnostic, not engine validation','Faceted cuboid slot and spring approximation',
            'Friction-held dwell, not a positive Geneva locking disk','Review only; no gameplay changes or consumables',
            'Fourfold visual symmetry is not persistent station state; future controller must retain station index'],
    }))
    (staging/'README.md').write_text(README,encoding='utf-8')
    if managed.exists(): managed.replace(backup)
    staging.replace(managed)
    if backup.exists(): shutil.rmtree(backup)
    return managed


README='''# Four-station waypoint register — Astra review

One proposed mechanism. The broad oak drafting desk and exact live-map surface survive; the old bridge, pen and long pushrod are gone. Every working component is below the map, including during work. The fuller lower frame carries an exposed temporal input, a four-slot Geneva register and an archive rack.

The temporal input is keyed to a shaft in two bronze journals. Its three-unit crank pin enters a real radial slot and indexes the four-station wheel through ninety degrees in two seconds. Bronze slot cheeks take sliding wear against the bronze pin; no brass teeth mesh. The wheel then dwells for six seconds, held by a restrained friction shoe. This deliberately does not claim a hidden positive Geneva locking disk.

A second keyed eccentric on the same shaft drives a slotted crosshead, an overhead return and a guided read head. The fixed 0.85-unit eccentric seats the head and compresses its short compliant shoe. Indexing finishes before any head contact. The contact shoe remains seated for about 2.5 seconds while the register wheel is stationary, then lifts to release the record station. Two folded bronze leaves connect the shoe to the hollow ram socket; their constant-length straight chords approximate elastic bending, not a spring stress model. One shared transport cycle serves logical marker registration, copying and deletion; the temporal record data differs, not the physical transport. There is no new manual setting or hidden automatic selector.

The four tablets are captive parts of the machine. They illustrate selecting stored marker records; they are not new inventory items, paper costs or literal coordinates. The adjacent archive rack makes storage legible but has no claimed automatic drawer feeder. This proposal does not mechanically encode arbitrary marker coordinates or draw on the map. Existing map, marker, sharing, permission and persistence code remains untouched.

Oak carries the table, journal stands, wheel web and archive. Bronze is restricted to repeated wear at slots, pins, bearings and the head; brass is used for lightly loaded record tablets and straps. Copper is too soft for the driven sliding contacts. Iron and steel are unnecessary at this low load.

The record-transfer operation is eight seconds at 30 fps, with one final hold frame. The input turns once and the register finishes ninety degrees beyond its start. Fourfold visual symmetry permits a visually continuous repeat, but this is not a zero-pose reset. A later controller must persist an integer station modulo four and apply that base rotation to late joiners and resumed cycles; persist only stable indexed states and recover interrupted transitions explicitly. No current controller change is included or implied.

The independent audit checks every rendered cuboid pair, including all static construction and parts sharing an animated ancestor. Named local contact exceptions include penetration limits and phase conditions; clearance.json lists both declarations and observed contacts. Half-frame samples include extrema and interpolated phases. They are finite samples, not continuous collision proof. Exact engine playback and in-game appearance remain for maintainer review.

Both driven followers are faceted bronze rollers. Their nominal diameters equal their slot widths; the cuboid facets introduce at most 0.0152 model units of local radial relief. This is disclosed approximation/backlash, not a claim of exact smooth-cylinder contact. Shaft journals have 0.0137 units of corner clearance around their rotating square shaft representation. The machine spans 30.8 wide by 24.57 high by 14.78 deep model units: the removed overhead plotting gantry makes it lower than the former design while retaining the 2×2×1 placement envelope.
'''


def render_review(root,game,managed,*,motion=False):
    from gearwright_graphics.photoshoot import build_parser,run
    from PIL import Image, ImageSequence
    parser=build_parser()
    motion_evidence=[]
    for state in STATES:
        common=['--vintage-story',str(game),'--mod',str(root),'--model',str(managed/CANDIDATE/f'{state}.shape.json'),
                '--strict-textures','--orthographic','--orthographic-scale','2.8','--camera-target','1,.8,.5',
                '--light-direction','.6,.7,-1','--animation','record-transfer']
        run(parser.parse_args([*common,'--views','isometric,front,back,left,right,top,bottom','--frames','0',
                              '--size','640x640','--contact-sheet','--output',str(managed/CANDIDATE/f'stills-{state}')]),root)
        run(parser.parse_args([*common,'--views','front-right','--frames','0,30,60,120,150,180,240',
                              '--size','540x540','--contact-sheet','--output',str(managed/CANDIDATE/f'phases-{state}')]),root)
        eye=[arg for arg in common]
        eye.remove('--orthographic')
        eye[eye.index('--camera-target')+1]='1,1,.5'
        run(parser.parse_args([*eye,'--camera-position','1,1.65,-2','--views','front','--frames','0,150',
                              '--size','960x720','--contact-sheet','--output',str(managed/CANDIDATE/f'eye-height-{state}')]),root)
        if state=='exposed-mechanism':
            detail=list(common)
            detail[detail.index('--orthographic-scale')+1]='1.4'
            detail[detail.index('--camera-target')+1]='.85,.65,.55'
            run(parser.parse_args([*detail,'--views','front-right,back','--frames','0,30,60,150',
                                  '--size','720x720','--contact-sheet','--output',str(managed/CANDIDATE/'mechanism-detail')]),root)
        if motion:
            paths=run(parser.parse_args([*common,'--views','front-right','--frames',','.join(map(str,range(0,240,4))),
                '--size','480x480','--output',str(managed/CANDIDATE/f'motion-{state}')]),root)
            images=[]
            for path in paths:
                with Image.open(path) as im: images.append(im.convert('RGB'))
            # GIF duration sums to exactly eight seconds: 7.5 fps, no time compression.
            durations=[130 if i%3 else 140 for i in range(len(images))]
            images[0].save(managed/CANDIDATE/f'register-{state}.gif',save_all=True,append_images=images[1:],
                           duration=durations,loop=0,optimize=False)
            with Image.open(managed/CANDIDATE/f'register-{state}.gif') as saved:
                decoded=[frame.info.get('duration',0) for frame in ImageSequence.Iterator(saved)]
            if len(decoded)!=60 or sum(decoded)!=8000:
                raise ValueError('Saved motion evidence must contain 60 frames and exactly eight seconds')
            motion_evidence.append({'state':state,'file':f'{CANDIDATE}/register-{state}.gif',
                                    'decodedFrames':len(decoded),'durationMilliseconds':sum(decoded),
                                    'sourceFrameStep':4,'sourceFramesPerSecond':FPS})
        print(f'Rendered {state}',flush=True)
    if motion_evidence:
        (managed/'motion-evidence.json').write_bytes(json_bytes(motion_evidence))


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root',type=Path,default=Path.cwd())
    parser.add_argument('--vintage-story',type=Path)
    parser.add_argument('--audit',action='store_true')
    parser.add_argument('--render',action='store_true')
    parser.add_argument('--motion',action='store_true')
    parser.add_argument('--audit-step',type=float,default=.5)
    args=parser.parse_args()
    if args.audit:
        print(json.dumps(audit(step=args.audit_step),indent=2)); return
    if (args.render or args.motion) and args.vintage_story is None:
        parser.error('--render/--motion requires --vintage-story')
    managed=build_review(args.root,audit_step=args.audit_step)
    if args.render or args.motion: render_review(args.root,args.vintage_story,managed,motion=args.motion)
    print(managed.relative_to(args.root.resolve()).as_posix())


if __name__=='__main__':
    main()
