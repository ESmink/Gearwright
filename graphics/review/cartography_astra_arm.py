"""Review-only variable-waypoint folding arm; staged, audited, then atomically published."""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import dataclass, replace
from math import acos, atan2, cos, degrees, hypot, pi, radians, sin
from pathlib import Path
from functools import lru_cache
import hashlib
import json
import shutil

import numpy as np

from graphics.models.parts.cartography_table import SURFACE
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import Animation, ElementRef, Keyframe, ModelPackage, Shape, Vec3
from graphics.review import cartography_astra as register_reference

SHOULDER=(0.0,14.1)
SOURCE_V,SOURCE_Z=3.0,8.0
POWER_BELT_LENGTH=SHOULDER[1]-SOURCE_V
UPPER_LENGTH,FORE_LENGTH=10.5,9.5
PAPER_X=(-11.9,11.9)
PAPER_Y=(1.0,12.9)
LIFT_STROKE=.6
CAM_INTERPOLATION_ALLOWANCE=.02
CAM_FRAMES=32
FPS=30
REVIEW_ROOT=Path('generated/cartography-astra-review')
CANDIDATE='folding-waypoint-arm'
TARGETS={
    'centre':(.5,.5),
    'upper-left':(0,1),
    'upper-right':(1,1),
    'lower-left':(0,0),
    'lower-right':(1,0),
    'upper-centre':(.5,1),
}
SUPPORT_MATRIX={
    'common temporal input':{
        'radial':['source-bearing-front','source-bearing-rear'],
        'axial':['source-thrust-front','source-thrust-rear'],
        'loadPath':'Journal crossbeams → oak hangers and notched cradle saddles → engine-bed posts; board supports the front hanger ends'},
    'A fixed output':{
        'radial':['a-fixed-journal','shoulder-fixed-bearing'],
        'axial':['a-fixed-thrust-front','a-fixed-thrust-rear'],
        'loadPath':'Static shoulder bearing → board-side mounts; sliding A quill also supports the moving arm over its long square overlap'},
    'A moving output':{
        'radial':['a-moving-quill','a-fixed-quill','a-carrier-journal','carrier-bearing'],
        'axial':['a-carrier-thrust-front','a-carrier-thrust-rear'],
        'loadPath':'Axially retained in nonrotating carrier; square telescoping engagement transmits torque without axial release'},
    'B fixed output':{
        'radial':['b-fixed-journal','b-bearing-in-a-front','b-bearing-in-a-rear'],
        'axial':['b-fixed-thrust-front','b-fixed-thrust-seat-in-a','b-fixed-thrust-rear'],
        'loadPath':'Nested thrust seat → retained fixed A shaft; B collar corner radius .3572 is below the A bore .36'},
    'B moving output':{
        'radial':['b-moving-quill','b-fixed-quill','b-moving-thrust-seat-in-a'],
        'axial':['b-moving-thrust-front','b-moving-thrust-rear'],
        'loadPath':'Captured in the extended moving A sleeve; both quills translate with the carrier while B rotates independently'},
    'cam shaft':{
        'radial':['z-fixed-journal','z-bearing-in-b-front','z-bearing-in-b-rear'],
        'axial':['z-fixed-thrust-front','z-fixed-thrust-seat-in-b','z-fixed-thrust-rear'],
        'loadPath':'Nested thrust seat → retained fixed B shaft → fixed A → static shoulder bearing'},
    'three free input pulleys':{
        'radial':['a-input-journal-on-b','b-input-journal-on-z','z-input-fixed-spindle'],
        'axial':['a-input-thrust-front/rear','b-input-thrust-front/rear','z-input-thrust-front/rear'],
        'loadPath':'A input supported on B; B input on cam shaft; Z input on stationary rear spindle bridge; .01-unit front thrust relief for A/B inputs'},
    'elbow shaft':{
        'radial':['elbow-bearing'],
        'axial':['elbow-thrust-front','elbow-thrust-rear'],
        'loadPath':'Upper fork tenons support the elbow journal; keyed pulley and forearm hub share the shaft'},
    'lift carrier':{
        'radial':['lift-guide-left/right-blade','lift-guide-left/right-near/far/strap/outer-strap'],
        'axial':['cam-follower-left/right-pad','lift-guide-left/right-end-stop'],
        'loadPath':'Gravity loads both rounded toes onto the cam; four-sided guide channels prevent twist; end stops retain the upper limit'},
    'clutch collars and selectors':{
        'radial':['a/b/z-clutch-retainer','a/b/z-fork-slide'],
        'axial':['a/b/z-fork-groove-near/far','a/b/z-fork-near/far'],
        'loadPath':'Fork tines fill both groove faces; .1-unit travel retains at least .25-unit shaft overlap. Temporal controller holds selection; no passive detent is claimed'},
    'brake shoes and stamp':{
        'radial':['a/b/z-brake-slide','stamp-barrel'],
        'axial':['a/b/z-brake-disc','forearm-wrist-tie'],
        'loadPath':'Guided brakes bear on output disks; stamp stem is fixed in the wrist, with normal movement supplied by the entire retained carrier'},
}


def map_target(u,v):
    """Runtime overlay UV uses the high-X paper corner, hence screen U is -X."""
    if not 0<=u<=1 or not 0<=v<=1:
        raise ValueError('Target lies outside the currently visible paper')
    return 11.9-23.8*u,1+11.9*v


def inverse_kinematics(x,y):
    dx,dy=x-SHOULDER[0],y-SHOULDER[1]
    radius=hypot(dx,dy)
    if not abs(UPPER_LENGTH-FORE_LENGTH)<=radius<=UPPER_LENGTH+FORE_LENGTH:
        raise ValueError('Target is outside arm reach')
    c=(radius*radius-UPPER_LENGTH**2-FORE_LENGTH**2)/(2*UPPER_LENGTH*FORE_LENGTH)
    elbow=acos(max(-1,min(1,c))) * (1 if dx>=0 else -1)
    a=atan2(dy,dx)-atan2(FORE_LENGTH*sin(elbow),UPPER_LENGTH+FORE_LENGTH*cos(elbow))
    # B is the absolute forearm angle. Keep the folded home at A=0, B=180.
    relative=degrees(elbow)%360
    return degrees(a),degrees(a)+relative


def endpoints(a,b):
    shoulder=np.array(SHOULDER)
    elbow=shoulder+UPPER_LENGTH*np.array((cos(radians(a)),sin(radians(a))))
    wrist=elbow+FORE_LENGTH*np.array((cos(radians(b)),sin(radians(b))))
    return shoulder,elbow,wrist


@dataclass(frozen=True)
class Segment:
    label:str
    frames:int
    drive:tuple[str,...]
    delta:float=0


def sequence(u,v):
    a,b=inverse_kinematics(*map_target(u,v))
    unfold=b-(a+180)
    def rotary(label,axes,angle):
        return Segment(label,max(1,round(abs(angle)/90*FPS)),axes,angle)
    return (
        Segment('retain coupled arm drives',8,('a','b')),
        rotary('swing folded arm',('a','b'),a),
        Segment('hold shoulder; retain forearm drive',8,('b',)),
        rotary('place stamp above waypoint',('b',),unfold),
        Segment('hold both rotary axes; retain lift drive',12,('z',)),
        Segment('lower stamp normally',72,('z',),90),
        Segment('supported contact dwell',46,()),
        Segment('retain lift drive',8,('z',)),
        Segment('lift stamp normally',72,('z',),-90),
        Segment('retain forearm drive',8,('b',)),
        rotary('fold arm',('b',),-unfold),
        Segment('retain coupled arm drives',8,('a','b')),
        rotary('return folded arm to top bay',('a','b'),-a),
        Segment('park with all brakes held',12,()),
    )


def drive_state(frame,u,v,*,normal=True):
    values={'a':0.0,'b':180.0,'z':0.0,'source':0.0}
    elapsed=0
    previous=()
    for segment in sequence(u,v):
        fraction=max(0,min(1,(frame-elapsed)/segment.frames))
        eased=fraction*fraction*fraction*(10+fraction*(-15+6*fraction))
        change=segment.delta*eased
        for axis in segment.drive:
            values[axis]+=change
        # Coupled drives take the same source travel, not the sum of outputs.
        values['source']+=change
        if frame<elapsed+segment.frames:
            clutch={}; brake={}
            for axis in ('a','b','z'):
                before=axis in previous; after=axis in segment.drive
                if before==after or segment.delta:
                    clutch[axis]=float(after); brake[axis]=float(not after)
                elif after:
                    clutch[axis]=min(1,2*fraction)
                    brake[axis]=min(1,2*(1-fraction))
                else:
                    brake[axis]=min(1,2*fraction)
                    clutch[axis]=min(1,2*(1-fraction))
            return {**values,'drive':segment.drive,'phase':segment.label,
                    'lift':cam_lift(values['z']) if normal else 0,'clutch':clutch,'brake':brake}
        elapsed+=segment.frames
        previous=segment.drive
    return {**values,'drive':(),'phase':'parked','lift':cam_lift(values['z']) if normal else 0,
            'clutch':dict.fromkeys(('a','b','z'),0),'brake':dict.fromkeys(('a','b','z'),1)}


def cam_height(angle):
    angle=abs((angle+90)%180-90)
    if angle<=22.5: return 0.0
    if angle>=67.5: return LIFT_STROKE
    t=(angle-22.5)/45
    return LIFT_STROKE*t*t*(3-2*t)


@lru_cache(maxsize=1)
def cam_facets():
    result=[]
    for i in range(CAM_FRAMES):
        theta=i*360/CAM_FRAMES
        h=cam_height(theta)
        slope=(cam_height(theta+.001)-cam_height(theta-.001))/.002
        tilt=degrees(atan2(slope*180/pi,.4))
        result.append((theta,h,tilt))
    return result


@lru_cache(maxsize=4096)
def cam_lift(angle):
    """First vertical contact of the actual cam blocks and rounded shoes.

    Each of the 15 SAT inequalities gives an interval of carrier translations.
    Their intersection is that cuboid pair's collision interval. Its first
    boundary is an actual supported contact, including edges and side faces.
    """
    cams=[]
    for theta,h,tilt in cam_facets():
        t=radians(theta+angle); q=radians(tilt)
        radial=np.array((cos(t),sin(t),0.)); tangent=np.array((-sin(t),cos(t),0.))
        across=tangent*cos(q)+np.array((0,0,sin(q)))
        normal=-tangent*sin(q)+np.array((0,0,cos(q)))
        cams.append((.4*radial+np.array((0,0,-4.2+h))+.05*normal,
                     np.array((radial,across,normal)).T,np.array((.13,.055/cos(q),.05))))
        cams.append((.4*radial+np.array((0,0,(-4.1+h-3.4)/2)),
                     np.array((radial,tangent,(0,0,1))).T,np.array((.1,.045,(.7-h)/2))))
    aa=[];bb=[];ah=[];bh=[];delta=[]
    for center,axes,half in cams:
        for direction in (-1,1):
            for i in range(4):
                q=radians(i*45)
                aa.append(axes); ah.append(half)
                bb.append(np.array(((1,0,0),(0,cos(q),-sin(q)),(0,sin(q),cos(q)))))
                bh.append((.02,.12,.12*(2**.5-1)))
                delta.append(np.array((direction*.4,0,-4.32))-center)
    aa=np.array(aa);bb=np.array(bb);ah=np.array(ah);bh=np.array(bh);delta=np.array(delta)
    ar=aa.transpose(0,2,1);br=bb.transpose(0,2,1)
    axes=np.concatenate((ar,br,np.cross(ar[:,:,None,:],br[:,None,:,:]).reshape(-1,9,3)),axis=1)
    norms=np.linalg.norm(axes,axis=2); valid=norms>1e-9
    axes=axes/np.where(valid,norms,1)[:,:,None]
    radius=np.sum(np.abs(np.einsum('nki,nij->nkj',axes,aa))*ah[:,None,:],axis=2)
    radius+=np.sum(np.abs(np.einsum('nki,nij->nkj',axes,bb))*bh[:,None,:],axis=2)
    distance=np.einsum('nki,ni->nk',axes,delta); speed=axes[:,:,2]
    movable=np.abs(speed)>1e-9
    denominator=np.where(movable,speed,1)
    first=(-radius-distance)/denominator; last=(radius-distance)/denominator
    lower=np.where(valid&movable,np.minimum(first,last),-np.inf).max(axis=1)
    upper=np.where(valid&movable,np.maximum(first,last),np.inf).min(axis=1)
    separated=np.any(valid&~movable&(np.abs(distance)>radius+1e-9),axis=1)
    candidates=lower[(lower<=upper+1e-9)&~separated]
    if not len(candidates): raise ValueError('Cam follower lost its vertical support envelope')
    return float(candidates.min())


def reach_report(grid=25):
    lo=np.full(2,np.inf); hi=-lo
    max_error=0.0; minimum_radius=float('inf'); maximum_radius=0.0
    for u in np.linspace(0,1,grid):
        for v in np.linspace(0,1,grid):
            target=map_target(float(u),float(v))
            a,b=inverse_kinematics(*target)
            max_error=max(max_error,float(np.linalg.norm(endpoints(a,b)[2]-target)))
            radius=hypot(target[0]-SHOULDER[0],target[1]-SHOULDER[1])
            minimum_radius=min(minimum_radius,radius); maximum_radius=max(maximum_radius,radius)
            total=sum(s.frames for s in sequence(float(u),float(v)))
            for frame in np.linspace(0,total,101):
                p=drive_state(float(frame),float(u),float(v),normal=False)
                points=np.array(endpoints(p['a'],p['b']))
                lo=np.minimum(lo,points.min(0)); hi=np.maximum(hi,points.max(0))
    return {'grid':grid,'targets':grid*grid,'sampledEndpointBounds':[lo.tolist(),hi.tolist()],
            'maximumTargetErrorUnits':max_error,'sampledRadiusRangeUnits':[minimum_radius,maximum_radius],
            'analyticReachAnnulusUnits':[abs(UPPER_LENGTH-FORE_LENGTH),UPPER_LENGTH+FORE_LENGTH],
            'analyticPaperRadiusRangeUnits':[14.1-12.9,hypot(11.9,14.1-1)],
            'scope':'Endpoint/centreline proof only; cuboid and drive clearances are audited separately'}


def target_metadata():
    result={}
    for name,(u,v) in TARGETS.items():
        elapsed=0; phases=[]; contact=None
        for segment in sequence(u,v):
            phases.append({'label':segment.label,'firstFrame':elapsed,'lastFrame':elapsed+segment.frames,
                           'engagedAxes':list(segment.drive),'sourceTravelDegrees':segment.delta})
            if segment.label=='supported contact dwell': contact=[elapsed,elapsed+segment.frames/2,elapsed+segment.frames]
            elapsed+=segment.frames
        result[name]={'u':u,'v':v,'deskTargetUnits':list(map_target(u,v)),'animation':f'stamp-{name}',
                      'soleElement':'stamp-sole','seatedFrames':contact,'durationSeconds':elapsed/FPS,
                      'lastFrame':elapsed,'phases':phases}
    return result


def cam_sampling_report():
    compiled=compile_shape(arm_geometry().shape)
    animation=next(a for a in compiled['animations'] if a['code']=='stamp-centre')
    worst_gap={'units':0}; worst_overlap={'units':0}
    for frame in np.arange(0,animation['quantityframes']-1+.01,.5):
        pose=register_reference.evaluate_animation(animation,float(frame))
        angle=pose['z-fixed-output']['rotationZ']
        offset=pose['lift-platform']['offsetZ']
        error=offset-cam_lift(angle)
        target=worst_overlap if error>0 else worst_gap
        if abs(error)>target['units']:
            target.update(units=abs(error),frame=float(frame),camDegrees=angle)
    return {'stepFrames':.5,'maximumInterpolationOverlap':worst_overlap,'maximumInterpolationRelief':worst_gap,
            'scope':'Compiled linear interpolation versus the actual cuboid vertical-contact envelope; normals are model units'}


class ArmDesign(register_reference.Design):
    """Named cuboids plus local, bounded physical contact declarations."""
    def __init__(self):
        super().__init__()
        old=register_reference.design()
        keep={
            'engine-bed','lower-front-stretcher','lower-rear-stretcher','front-apron',
            'drafting-plane','chart-parchment','pencil-ledge',
        }
        for e in old.shape.elements:
            if e.name.startswith(('left-','right-','archive-')):
                keep.add(e.name)
        self.shape=Shape('cartography-folding-waypoint-arm')
        self.shape.textures=old.shape.textures
        self.shape.elements=[e for e in old.shape.elements if e.name in keep]
        self.shape._refs={e.name:ElementRef(self.shape.id,e.name) for e in self.shape.elements}
        self.contacts={pair:entry for pair,entry in old.contacts.items() if set(pair)<=keep}
        self.leather=self.shape.texture('leather','game:block/leather/plain',size=(32,32))
        self.paper=self.shape.texture('paper','game:item/lore/item-paper-blank',size=(32,32))
        self.desk=ElementRef(self.shape.id,'drafting-plane')
        self.box('rear-apron-left',(3.4,20.6,12.6),(14,22,14.6))
        self.box('rear-apron-right',(18,20.6,12.6),(28.6,22,14.6))
        # A real rear-edge notch clears the concentric shoulder column.
        self.box('board-left',(-15.1,-.3,-.1),(-1.5,14.1,1),parent=self.desk)
        self.box('board-right',(1.5,-.3,-.1),(15.1,14.1,1),parent=self.desk)
        self.box('board-middle',(-1.5,-.3,-.1),(1.5,13.15,1),parent=self.desk)
        for side in ('left','right'):
            for part in ('board-saddle','rear-board-saddle'):
                self.join(f'{side}-{part}',f'board-{side}','Existing seated board support retained around the new rear-edge notch',.45)

    def square_tube(self,name,inner,outer,z0,z1,*,parent,material=None):
        for side,lo,hi in (
            ('left',(-outer,-outer,z0),(-inner,outer,z1)),
            ('right',(inner,-outer,z0),(outer,outer,z1)),
            ('bottom',(-inner,-outer,z0),(inner,-inner,z1)),
            ('top',(-inner,inner,z0),(inner,outer,z1)),
        ):
            self.box(f'{name}-{side}',lo,hi,material or self.bronze,parent=parent)

    def interface(self,left,right,reason,limit):
        for a in left:
            for b in right:
                if a!=b: self.join(a,b,reason,limit)

    def annulus(self,name,inner,outer,z0,z1,*,parent,material=None):
        """Eight overlapping facets; each overlap is a named solid-body joint."""
        for i in range(8):
            self.box(f'{name}-{i}',(-outer*.41422,inner,z0),(outer*.41422,outer,z1),
                     material or self.bronze,parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*45))
            for j in range(i):
                separation=min(i-j,8-(i-j))
                if separation<4:
                    self.join(f'{name}-{i}',f'{name}-{j}',
                              'Named overlapping radial sectors of this single machined annular solid; no other part is exempt',min(z1-z0,outer-inner+.02))

    def belt(self,name,length,radius,z,*,parent,axis='x'):
        orient=parent
        if axis=='y':
            orient=self.pivot(f'{name}-orientation',(0,0,0),(0,0,90),parent=parent)
        for side,y in (('lower',-radius-.05),('upper',radius)):
            self.box(f'{name}-{side}',(0,y,z-.06),(length,y+.05,z+.06),self.leather,parent=orient)
        # Static uniform belt material follows a constant-length closed path;
        # a moving seam added below records actual material travel.
        for end,cx,start in (('start',0,90),('end',length,-90)):
            hub=self.pivot(f'{name}-{end}-arc',(cx,0,0),parent=orient)
            for i in range(8):
                angle=start+(i+.5)*22.5
                self.box(f'{name}-{end}-bend-{i}',(-.199*radius,radius*.9808,z-.06),
                         (.199*radius,radius+.05,z+.06),self.leather,parent=hub,
                         rotation_origin=(0,0,0),rotation=(0,0,angle-90))
                if i:
                    self.join(f'{name}-{end}-bend-{i-1}',f'{name}-{end}-bend-{i}',
                              'Adjacent short facets of one continuous leather belt bend',.035)
        seam=self.pivot(f'{name}-seam',(0,0,0),parent=orient)
        self.box(f'{name}-stitch',(-.04,-.02,z+.06),(.04,.02,z+.075),self.brass,parent=seam)
        for straight,end,index in (('lower','start',7),('lower','end',0),('upper','start',0),('upper','end',7)):
            self.join(f'{name}-{straight}',f'{name}-{end}-bend-{index}','Continuous belt straight meets its named end-bend facet',.003)


def belt_pose(length,radius,angle):
    travel=(-radians(angle)*radius)%(2*length+2*pi*radius)
    if travel<=length: x,y,turn=travel,radius,0
    elif travel<=length+pi*radius:
        theta=pi/2-(travel-length)/radius
        x,y,turn=length+radius*cos(theta),radius*sin(theta),degrees(theta)-90
    elif travel<=2*length+pi*radius:
        x,y,turn=2*length+pi*radius-travel,-radius,180
    else:
        theta=-pi/2-(travel-2*length-pi*radius)/radius
        x,y,turn=radius*cos(theta),radius*sin(theta),degrees(theta)-90
    return {'offsetX':x,'offsetY':y,'rotationZ':turn}


def arm_geometry(state='assembly'):
    d=ArmDesign(); s=d.shape
    shoulder=d.pivot('shoulder-datum',(0,SHOULDER[1],0),parent=d.desk)
    lift=d.pivot('lift-platform',(0,0,0),parent=shoulder)
    # Retained, non-rotating cap and two rear guide cheeks carry the assembly.
    d.box('lift-carrier-cap',(-.65,-.35,-5),(.65,1.2,-4.85),parent=lift)
    for side,x in (('left',-.65),('right',.4)):
        d.box(f'lift-carrier-{side}-post',(x,1,-4.85),(x+.25,1.2,-1.9),parent=lift)
        d.box(f'lift-carrier-{side}-bridge',(x,.8,-2.1),(x+.25,1.2,-1.9),parent=lift)
        d.box(f'lift-guide-{side}-blade',(x+.05,1.22,-5.1),(x+.20,1.32,.9),d.bronze,parent=shoulder)
        for suffix,y0,y1 in (('near',1.20,1.22),('far',1.32,1.34)):
            d.box(f'lift-guide-{side}-{suffix}',(x+.05,y0,-4.8),(x+.20,y1,-4.2),d.brass,parent=lift)
        d.box(f'lift-guide-{side}-strap',(x,1.2,-4.8),(x+.05,1.34,-4.2),d.brass,parent=lift)
        d.box(f'lift-guide-{side}-outer-strap',(x+.20,1.2,-4.8),(x+.25,1.34,-4.2),d.brass,parent=lift)
        d.box(f'lift-guide-{side}-end-stop',(x-.05,1.18,-5.2),(x+.30,1.38,-5.1),d.bronze,parent=shoulder)
    for sign,label in ((-1,'left'),(1,'right')):
        d.box(f'cam-follower-{label}-stem',(sign*.4-.02,-.015,-4.85),(sign*.4+.02,.015,-4.3),d.bronze,parent=lift)
        for i in range(4):
            d.box(f'cam-follower-{label}-pad-{i}',(sign*.4-.02,-.12,-4.32-.12*(2**.5-1)),
                  (sign*.4+.02,.12,-4.32+.12*(2**.5-1)),d.bronze,parent=lift,
                  rotation_origin=(sign*.4,0,-4.32),rotation=(i*45,0,0))
            d.join(f'cam-follower-{label}-pad-{i}',f'cam-follower-{label}-stem',
                   'Rounded bronze sliding follower toe is fixed to its short carrier stem',.041)
            for j in range(i):
                d.join(f'cam-follower-{label}-pad-{i}',f'cam-follower-{label}-pad-{j}',
                       'Named diametral bars form one octagonal rounded follower toe',.041)
    d.square_tube('carrier-bearing',.70,.82,-2.1,-1.9,parent=lift)
    a=d.pivot('arm-a',(0,0,0),parent=lift)
    b=d.pivot('arm-b-input',(0,0,0),parent=lift)
    # Two nested square quills can move axially without losing rotary drive.
    d.square_tube('a-moving-quill',.30,.36,-2.85,.9,parent=a)
    d.square_tube('b-moving-quill',.09,.13,-3.05,1.4,parent=b)
    d.annulus('a-shoulder-hub',.30,.5,-2.45,-2.1,parent=a)
    d.annulus('a-carrier-journal',.30,.64,-2.1,-1.9,parent=a)
    for label,z in (('front',-.4),('rear',.5)):
        d.annulus(f'b-bearing-in-a-{label}',.294,.32,z,z+.2,parent=a)
        d.annulus(f'z-bearing-in-b-{label}',.066,.09,z,z+.2,parent=b)
    for label,z in (('front',-2.15),('rear',-1.9)):
        d.annulus(f'a-carrier-thrust-{label}',.30,.88,z,z+.05,parent=a)
    d.annulus('b-shoulder-pulley',.13,.508,-3.05,-2.85,parent=b)
    d.annulus('b-moving-thrust-seat-in-a',.19,.32,-2.8,-2.5,parent=a)
    for label,z in (('front',-2.85),('rear',-2.5)):
        d.annulus(f'b-moving-thrust-{label}',.13,.23,z,z+.05,parent=b)
    # The upper link is a light fork, leaving its elbow shaft visibly open.
    for side,y in (('near',-.38),('far',.22)):
        d.box(f'upper-arm-{side}-rail',(.35,y,-2.4),(UPPER_LENGTH-.3,y+.16,-2.15),parent=a)
    for name,x in (('root',.4),('elbow',UPPER_LENGTH-.8)):
        d.box(f'upper-arm-{name}-tie',(x,-.22,-2.4),(x+.4,.22,-2.15),parent=a)
    elbow=d.pivot('elbow-datum',(UPPER_LENGTH,0,0),parent=a)
    d.square_tube('elbow-bearing',.18,.32,-2.4,-2.15,parent=elbow)
    fore=d.pivot('forearm-relative',(0,0,0),parent=elbow)
    d.box('elbow-axle',(-.12,-.12,-3.05),(.12,.12,-1.35),d.bronze,parent=fore)
    d.annulus('elbow-pulley',.12,.508,-3.05,-2.85,parent=fore)
    d.annulus('forearm-hub',.12,.42,-1.7,-1.4,parent=fore)
    for label,z in (('front',-2.5),('rear',-2.15)):
        d.annulus(f'elbow-thrust-{label}',.12,.35,z,z+.1,parent=fore)
    for side,y in (('near',-.29),('far',.15)):
        d.box(f'forearm-{side}-rail',(.25,y,-1.65),(FORE_LENGTH,y+.14,-1.4),parent=fore)
    d.box('forearm-wrist-tie',(FORE_LENGTH-.4,-.15,-1.65),(FORE_LENGTH,.15,-1.4),parent=fore)
    wrist=d.pivot('stamp-wrist',(FORE_LENGTH,0,0),parent=fore)
    d.box('stamp-stem',(-.1,-.1,-1.65),(.1,.1,-.935),d.bronze,parent=wrist)
    d.annulus('stamp-barrel',.1,.25,-1.6,-1.12,parent=wrist,material=d.brass)
    d.box('stamp-sole',(-.12,-.12,-.935),(.12,.12,-.835),d.bronze,parent=wrist)
    d.belt('forearm-drive-belt',UPPER_LENGTH,.55,-2.95,parent=a)
    # Input shaft and three independent clutch belt lanes share real rotation.
    source=d.pivot('temporal-source',(0,SOURCE_V,SOURCE_Z),parent=d.desk)
    wheel=d.pivot('temporal-wheel-position',(0,0,2.5),parent=source)
    d.temporal_wheel(wheel)
    d.contacts.pop(tuple(sorted(('temporal-hub','input-axle'))))
    d.join('temporal-hub','common-input-axle','Square shaft keyed through the temporal hub',.67)
    d.box('common-input-axle',(-.12,-.12,1.25-SOURCE_Z),(.12,.12,1.4),d.bronze,parent=source)
    for label,z in (('front',1.25),('rear',1.6)):
        d.annulus(f'source-thrust-{label}',.12,.30,z-SOURCE_Z,z+.05-SOURCE_Z,parent=source)
    support=d.pivot('source-support',(0,SOURCE_V,SOURCE_Z),parent=d.desk)
    for label,z0,z1 in (('front',1.3-SOURCE_Z,1.6-SOURCE_Z),('rear',.8,1.1)):
        d.square_tube(f'source-bearing-{label}',.18,.45,z0,z1,parent=support)
        for side,x0,x1 in (('left',-3,-.45),('right',.45,3)):
            d.box(f'source-{label}-{side}-crossbeam',(x0,-.3,z0),(x1,.3,z1),parent=support)
    for side,x0 in (('left',-3),('right',2.6)):
        d.box(f'source-{side}-hanger',(x0,-.3,1-SOURCE_Z),(x0+.4,.3,1.1),parent=support)
        d.interface([f'source-{side}-hanger'],[f'source-front-{side}-crossbeam',f'source-rear-{side}-crossbeam'],
                    'Oak hanger and transverse journal beams form a bolted lap cradle',.41)
    for side,x0 in (('left',12.6),('right',18.6)):
        d.box(f'engine-cradle-{side}-post',(x0,3,8.5),(x0+.8,10.2,9.7))
    for side,x0,x1 in (('left',13.4,15.4),('right',16.6,18.6)):
        d.box(f'engine-cradle-{side}-saddle',(x0,9.8,8.6),(x1,10.7,9.5))
        d.join(f'engine-cradle-{side}-saddle',f'source-rear-{side}-crossbeam','Inclined rear journal crossbeam seated in its engine-bed saddle',.25)
    d.square_tube('shoulder-fixed-bearing',.70,.88,.3,.6,parent=shoulder)
    for side,x0,x1 in (('left',-1.5,-.88),('right',.88,1.5)):
        d.box(f'shoulder-{side}-mount',(x0,-.5,.3),(x1,.5,.6),parent=shoulder)
    d.box('selector-backbone',(-1.5,-.2,.3),(-1.21,.2,3.8),parent=shoulder)
    d.box('brake-backbone',(1.12,-.2,.3),(1.5,.2,4.15),parent=shoulder)
    d.box('rear-input-spindle-bridge',(-.15,-.15,4),(1.5,.15,4.15),parent=shoulder)
    d.annulus('z-input-fixed-spindle',.001,.073,3.6,4.15,parent=shoulder)
    for label,z in (('front',3.55),('rear',3.8)):
        d.annulus(f'z-input-thrust-{label}',.001,.15,z,z+.05,parent=shoulder)
    for side,x0 in (('left',-.65),('right',.4)):
        d.box(f'lift-guide-{side}-foot',(x0,.88,.3),(x0+.25,1.4,.6),parent=shoulder)
    d.box('lift-guide-root',(-.65,1.1,.6),(.65,1.4,.9),parent=shoulder)
    for i,axis in enumerate(('a','b','z')):
        level=1.9+i*.9
        input_pulley=d.pivot(f'{axis}-input-pulley',(0,0,level),parent=shoulder)
        d.annulus(f'{axis}-input-wheel',.29 if axis=='a' else .08,.65,-.1,.1,parent=input_pulley)
        d.annulus(f'{axis}-source-wheel',.12,.65,level-SOURCE_Z-.1,level-SOURCE_Z+.1,parent=source)
        beltbase=d.pivot(f'{axis}-power-belt-base',(0,SOURCE_V,0),parent=d.desk)
        d.belt(f'{axis}-power-belt',POWER_BELT_LENGTH,.704,level,parent=beltbase,axis='y')
        output=d.pivot(f'{axis}-fixed-output',(0,0,0),parent=shoulder)
        if axis=='a':
            d.square_tube('a-fixed-quill',.36,.46,-.5,1.63,parent=output)
            d.annulus('a-fixed-journal',.52,.64,.3,.6,parent=output)
            for label,z in (('front',.25),('rear',.6)):
                d.annulus(f'a-fixed-thrust-{label}',.52,.82,z,z+.05,parent=output)
            d.annulus('b-fixed-thrust-seat-in-a',.29,.38,1.55,1.6,parent=output)
        elif axis=='b':
            d.square_tube('b-fixed-quill',.13,.19,-.7,2.53,parent=output)
            d.annulus('b-fixed-journal',.185,.27,-.7,1.5,parent=output)
            for label,z in (('front',1.5),('rear',1.6)):
                d.annulus(f'b-fixed-thrust-{label}',.19,.33,z,z+.05,parent=output)
            d.annulus('z-fixed-thrust-seat-in-b',.045,.16,2.35,2.4,parent=output)
            d.annulus('a-input-journal-on-b',.19,.265,1.8,2,parent=output)
            for label,z in (('front',1.75),('rear',2)):
                d.annulus(f'a-input-thrust-{label}',.19,.4,z,z+.04,parent=output)
        else:
            d.box('lift-cam-shaft',(-.028,-.028,-3.55),(.028,.028,3.43),d.bronze,parent=output)
            d.annulus('z-fixed-journal',.028,.06,-.5,1.4,parent=output)
            for label,z in (('front',2.3),('rear',2.4)):
                d.annulus(f'z-fixed-thrust-{label}',.028,.07,z,z+.05,parent=output)
            d.annulus('b-input-journal-on-z',.028,.073,2.7,2.9,parent=output)
            for label,z in (('front',2.65),('rear',2.9)):
                d.annulus(f'b-input-thrust-{label}',.028,.15,z,z+.04,parent=output)
            d.annulus('lift-cam-web',.028,.54,-3.55,-3.4,parent=output)
            for index,(theta,h,tilt) in enumerate(cam_facets()):
                orient=d.pivot(f'cam-sector-{index}',(0,0,0),(0,0,theta),parent=output)
                width=.055/cos(radians(tilt))
                d.box(f'cam-rise-{index}',(.27,-width,-4.2+h),(.53,width,-4.1+h),d.bronze,
                      parent=orient,rotation_origin=(.4,0,-4.2+h),rotation=(tilt,0,0))
                d.box(f'cam-web-rib-{index}',(.30,-.045,-4.1+h),(.50,.045,-3.4),parent=orient)
        collar=d.pivot(f'{axis}-clutch-collar',(0,0,level-.3),parent=output)
        inner={'a':.46,'b':.19,'z':.028}[axis]
        d.annulus(f'{axis}-clutch-face',.18 if axis=='z' else inner,.58,-.02,.1,parent=collar)
        if axis=='z':
            d.annulus('z-clutch-shoulder-web',inner,.58,-.08,0,parent=collar)
        d.square_tube(f'{axis}-clutch-retainer',inner,inner+.06,-.32,-.02,parent=collar)
        for lip,z in (('near',-.2),('far',-.08)):
            d.annulus(f'{axis}-fork-groove-{lip}',inner+.06,.84,z,z+.04,parent=collar)
        fork=d.pivot(f'{axis}-selector-fork',(0,0,level-.3),parent=shoulder)
        for side,y in (('near',-.35),('far',.25)):
            d.box(f'{axis}-fork-{side}',(-1.1,y,-.16),(-.77,y+.1,-.08),d.brass,parent=fork)
        d.box(f'{axis}-fork-back',(-1.15,-.35,-.155),(-1.05,.35,-.125),d.brass,parent=fork)
        d.box(f'{axis}-selector-stem',(-1.15,-.05,-.62),(-1.05,.05,-.155),d.bronze,parent=fork)
        guide=d.pivot(f'{axis}-selector-guide',( -1.1,0,0),parent=shoulder)
        d.square_tube(f'{axis}-fork-slide',.055,.11,level-.8,level-.5,parent=guide,material=d.brass)
        d.annulus(f'{axis}-brake-disc',.52 if axis=='a' else inner,.82,level-.76,level-.66,parent=output)
        brake=d.pivot(f'{axis}-brake-shoe',(0,0,0),parent=shoulder)
        d.box(f'{axis}-brake-lining',(.77,-.1,level-.81),(.85,.1,level-.76),d.leather,parent=brake)
        d.box(f'{axis}-brake-pad',(.77,-.1,level-.88),(1.1,.1,level-.81),d.brass,parent=brake)
        d.box(f'{axis}-brake-stem',(.995,-.025,level-1.15),(1.045,.025,level-.88),d.bronze,parent=brake)
        guide=d.pivot(f'{axis}-brake-guide',(1.02,0,0),parent=shoulder)
        d.square_tube(f'{axis}-brake-slide',.03,.1,level-1.05,level-.95,parent=guide,material=d.brass)
    # Each declaration names a local manufactured interface, never an animated owner.
    sides=('left','right','bottom','top')
    def ring(name): return [f'{name}-{i}' for i in range(8)]
    def tube(name): return [f'{name}-{side}' for side in sides]
    for name in ('a-shoulder-hub','a-carrier-journal','a-carrier-thrust-front','a-carrier-thrust-rear'):
        d.interface(tube('a-moving-quill'),ring(name),'Keyed square-quill walls fused into their named shoulder hub or thrust collar',.24)
    d.interface(ring('a-carrier-thrust-front'),ring('a-shoulder-hub'),'Overlapping axial root of the front thrust flange and shoulder hub',.05)
    d.interface(ring('a-shoulder-hub'),['upper-arm-near-rail','upper-arm-far-rail','upper-arm-root-tie'],'Short wooden arm tenons captured by the shoulder hub',.11)
    d.interface(['a-moving-quill-right'],['upper-arm-near-rail','upper-arm-far-rail'],'Arm-root tenon ends seated against the keyed quill wall',.011)
    d.interface(tube('b-moving-quill'),ring('b-shoulder-pulley'),'B pulley keyed to its sliding square quill',.06)
    d.interface(['elbow-axle'],ring('elbow-pulley')+ring('forearm-hub')+ring('elbow-thrust-front')+ring('elbow-thrust-rear'),'Square elbow shaft keyed into pulley, arm hub and retaining collars',.051)
    d.interface(['elbow-bearing-left'],['upper-arm-near-rail','upper-arm-far-rail'],'Bronze elbow bearing seated on two short fork tenons',.021)
    d.interface(ring('forearm-hub'),['forearm-near-rail','forearm-far-rail'],'Forearm wooden tenons inside their bronze root hub',.14)
    d.interface(['forearm-wrist-tie'],['stamp-stem']+ring('stamp-barrel'),'Stamp stem and barrel fixed into the wrist tie',.21)
    d.interface(['forearm-near-rail','forearm-far-rail'],ring('stamp-barrel'),'Wrist fork fixes the two sides of the stamp barrel',.11)
    d.interface(['stamp-stem'],ring('stamp-barrel'),'Square stamp stem retained inside the barrel bore',.042)
    for side in ('left','right'):
        d.join('carrier-bearing-top',f'lift-carrier-{side}-bridge','Carrier bridge tenon seated in rear bearing wall',.021)
        d.join(f'lift-carrier-{side}-bridge',f'lift-carrier-{side}-post','Rear bridge and carrier post lap joint',.21)
    for axis in ('a','b','z'):
        shaft=tube(f'{axis}-fixed-quill') if axis!='z' else ['lift-cam-shaft']
        for part in ('clutch-face','fork-groove-near','fork-groove-far','brake-disc'):
            d.interface(shaft,ring(f'{axis}-{part}'),'Named keyed output-shaft and sliding clutch/thrust fitting interface',.25)
        for part in ('fork-groove-near','fork-groove-far'):
            d.interface(tube(f'{axis}-clutch-retainer'),ring(f'{axis}-{part}'),'Retained collar hub joined to its two fork-groove lips',.17)
        d.interface(['common-input-axle'],ring(f'{axis}-source-wheel'),'Source pulley keyed to the common square input axle',.051)
        d.interface([f'{axis}-fork-back'],[f'{axis}-fork-near',f'{axis}-fork-far'],'Two fork tines riveted into their back bridge',.036)
        for end,pulley in (('start',f'{axis}-source-wheel'),('end',f'{axis}-input-wheel')):
            d.interface([f'{axis}-power-belt-{end}-bend-{i}' for i in range(8)],ring(pulley),
                        'Leather wraps this named pulley; cuboid facets permit at most .014 units local belt compression',.014)
    for end,pulley in (('start','b-shoulder-pulley'),('end','elbow-pulley')):
        d.interface([f'forearm-drive-belt-{end}-bend-{i}' for i in range(8)],ring(pulley),
                    'Constant-length leather belt wraps this shoulder/elbow pulley; .011-unit faceted contact allowance',.011)
    d.interface(tube('a-fixed-quill'),ring('a-fixed-journal'),'Fixed A quill keyed inside its lower journal collar',.25)
    d.interface(tube('b-fixed-quill'),ring('b-fixed-journal'),'Fixed B quill keyed inside its long plain journal',.20)
    d.interface(['lift-cam-shaft'],ring('z-fixed-journal')+ring('lift-cam-web'),'Central cam shaft keyed through its journal sleeve and cam web',.013)
    for label in ('front','rear'):
        d.interface(tube('a-moving-quill'),ring(f'b-bearing-in-a-{label}'),'B bearing outer shell seated within the moving A quill',.18)
        d.interface(tube('b-moving-quill'),ring(f'z-bearing-in-b-{label}'),'Z bearing outer shell seated within the moving B quill',.06)
        d.interface(tube('b-fixed-quill'),ring(f'a-input-thrust-{label}'),'A input pulley retained axially by collars keyed to the independently rotating B quill',.08)
        d.interface(['lift-cam-shaft'],ring(f'b-input-thrust-{label}'),'B input pulley retained axially by collars keyed to the independently rotating cam shaft',.013)
        d.interface(['common-input-axle'],ring(f'source-thrust-{label}'),'Source axle keyed to its axial retaining washer at the front stationary journal',.051)
        d.interface(tube('a-fixed-quill'),ring(f'a-fixed-thrust-{label}'),'Fixed A shaft keyed to its two axial retaining washers around the stationary bearing',.15)
        d.interface(tube('b-fixed-quill'),ring(f'b-fixed-thrust-{label}'),'Fixed B shaft keyed to its axial retaining washers around the A-carried thrust seat',.08)
        d.interface(['lift-cam-shaft'],ring(f'z-fixed-thrust-{label}'),'Cam shaft keyed to its axial retaining washers around the B-carried thrust seat',.013)
        d.interface(tube('b-moving-quill'),ring(f'b-moving-thrust-{label}'),'Moving B quill retained axially in the A-carried sleeve by two keyed collars',.06)
    d.interface(tube('a-moving-quill'),ring('b-moving-thrust-seat-in-a'),'Moving B thrust sleeve seated inside the extended A quill',.18)
    d.interface(tube('a-fixed-quill'),ring('b-fixed-thrust-seat-in-a'),'Nested B thrust seat fixed inside A below the moving A quill end',.23)
    d.interface(tube('b-fixed-quill'),ring('z-fixed-thrust-seat-in-b'),'Nested cam-shaft thrust seat fixed inside B beyond the moving B quill end',.15)
    d.interface(tube('b-fixed-quill'),ring('a-input-journal-on-b'),'A free input pulley rides on this plain journal keyed to the B quill',.08)
    d.interface(['lift-cam-shaft'],ring('b-input-journal-on-z')+ring('z-clutch-shoulder-web'),'Cam shaft keyed into the B input journal and its own stepped clutch hub',.013)
    d.interface(ring('z-clutch-shoulder-web'),ring('z-clutch-face'),'Stepped Z clutch hub joins the face ring while leaving clearance for the fixed input spindle',.021)
    d.interface(ring('z-clutch-shoulder-web'),ring('z-fork-groove-far'),'Stepped Z clutch web and its forward fork lip form one solid collar',.041)
    d.interface(ring('z-clutch-shoulder-web'),tube('z-clutch-retainer'),'Stepped Z clutch web is keyed to its retaining sleeve',.061)
    d.interface(ring('z-input-fixed-spindle'),ring('z-input-thrust-rear'),'Fixed input spindle and rear retaining shoulder are one machined support',.073)
    d.interface(['rear-input-spindle-bridge'],ring('z-input-fixed-spindle'),'Fixed Z-input spindle is seated through the rear support bridge',.151)
    d.join('brake-backbone','rear-input-spindle-bridge','Rear spindle bridge lap into the supported brake backbone',.151)
    for side in ('left','right'):
        d.interface([f'lift-guide-{side}-blade'],[f'lift-guide-{side}-foot','lift-guide-root'],
                    'Static guide blade seated in the rear guide foot and root bridge',.181)
    d.join('selector-backbone','shoulder-left-mount','Selector backbone lap into its board-side mounting foot',.30)
    d.join('brake-backbone','shoulder-right-mount','Brake backbone lap into its board-side mounting foot',.31)
    for index in range(CAM_FRAMES):
        rise=f'cam-rise-{index}'; rib=f'cam-web-rib-{index}'
        d.interface([rise,rib],ring('lift-cam-web'),'Named cam-track segment and its supporting web root form one rigid cam',.16)
        for other in range(CAM_FRAMES):
            separation=min(abs(index-other),CAM_FRAMES-abs(index-other))
            if separation<=3:
                if other!=index:
                    d.join(rise,f'cam-rise-{other}','Adjacent overlapping planar facets approximate one continuous cam track',.20)
                d.join(rise,f'cam-web-rib-{other}','Named local cam facet is joined to the neighboring supporting radial rib',.22)
            if separation==1:
                d.join(rib,f'cam-web-rib-{other}','Adjacent radial ribs overlap within this single cam body',.032)
        for side in ('left','right'):
            for toe in range(4):
                for cam_part in (rise,rib):
                    pair=tuple(sorted((f'cam-follower-{side}-pad-{toe}',cam_part)))
                    d.join(*pair,'Measured native-keyframe interpolation relief at this named rounded follower/cam face; normal travel only',
                           CAM_INTERPOLATION_ALLOWANCE)
                    d.contacts[pair]['phase']='normal-stroke-only'
    if state=='exposed-mechanism':
        removed={'board-left','board-middle','board-right','chart-parchment','pencil-ledge',
                 'front-apron','rear-apron','left-board-edge','right-board-edge'}
        s.elements=[e for e in s.elements if e.name not in removed]
    for name,(u,v) in TARGETS.items():
        total=sum(segment.frames for segment in sequence(u,v))
        keys=[]
        for frame in range(total+1):
            state=drive_state(frame,u,v)
            pose={
                'lift-platform':{'offsetZ':state['lift']},
                'arm-a':{'rotationZ':state['a']},
                'arm-b-input':{'rotationZ':state['b']},
                'forearm-relative':{'rotationZ':state['b']-state['a']},
                'temporal-source':{'rotationZ':state['source']},
                'forearm-drive-belt-seam':belt_pose(UPPER_LENGTH,.55,state['b']-state['a']),
                **{f'{axis}-power-belt-seam':belt_pose(POWER_BELT_LENGTH,.704,state['source']) for axis in ('a','b','z')},
                **{f'{axis}-input-pulley':{'rotationZ':state['source']} for axis in ('a','b','z')},
                **{f'{axis}-fixed-output':{'rotationZ':state[axis]} for axis in ('a','b','z')},
                **{f'{axis}-clutch-collar':{'offsetZ':.1*state['clutch'][axis]} for axis in ('a','b','z')},
                **{f'{axis}-selector-fork':{'offsetZ':.1*state['clutch'][axis]} for axis in ('a','b','z')},
                **{f'{axis}-brake-shoe':{'offsetZ':-.06*(1-state['brake'][axis])} for axis in ('a','b','z')},
            }
            keys.append(Keyframe(frame,OrderedDict((n,OrderedDict(p)) for n,p in pose.items())))
        s.animations.append(Animation(f'stamp-{name}',f'stamp-{name}',total+1,tuple(keys),version=1,
                            on_activity_stopped='Stop',on_animation_end='Hold'))
    return d


def build_staging(root):
    root=Path(root).resolve()
    package=ModelPackage('cartography_astra_arm_review')
    for state in ('assembly','exposed-mechanism'):
        package.shape(arm_geometry(state).shape,f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/{state}.shape.json')
    build_package(package,root,write=True)
    return root/REVIEW_ROOT/'.current-build'


def pair_penetrations(boxes,pairs):
    """Full 15-axis SAT, vectorized only for speed; no ownership exclusions."""
    if not pairs: return np.array([])
    aa=np.array([boxes[i][3] for i,j in pairs]); bb=np.array([boxes[j][3] for i,j in pairs])
    ah=np.array([boxes[i][4] for i,j in pairs]); bh=np.array([boxes[j][4] for i,j in pairs])
    delta=np.array([boxes[j][2]-boxes[i][2] for i,j in pairs])
    ar=aa.transpose(0,2,1); br=bb.transpose(0,2,1)
    cross=np.cross(ar[:,:,None,:],br[:,None,:,:]).reshape(-1,9,3)
    axes=np.concatenate((ar,br,cross),axis=1)
    norms=np.linalg.norm(axes,axis=2); valid=norms>1e-9
    axes=axes/np.where(valid,norms,1)[:,:,None]
    ra=np.sum(np.abs(np.einsum('nki,nij->nkj',axes,aa))*ah[:,None,:],axis=2)
    rb=np.sum(np.abs(np.einsum('nki,nij->nkj',axes,bb))*bh[:,None,:],axis=2)
    overlap=ra+rb-np.abs(np.einsum('nki,ni->nk',axes,delta))
    overlap=np.where(valid,overlap,np.inf)
    result=overlap.min(axis=1)*16
    return np.where(result>1e-6,result,0)


def audit(step=30,targets=None,compiled=None,design=None,drive_frame=None):
    d=design if design is not None else arm_geometry()
    compiled=compiled or compile_shape(d.shape)
    collisions={}; observed={}; parked=set(); bounds=[np.full(3,np.inf),np.full(3,-np.inf)]
    samples=0
    for name in targets or TARGETS:
        u,v=TARGETS[name]
        total=next(a['quantityframes']-1 for a in compiled['animations'] if a['code']==f'stamp-{name}')
        frames=sorted(set([0,total,*np.arange(0,total,step)]))
        for frame in frames:
            samples+=1
            boxes=register_reference.posed_boxes(compiled,float(frame),f'stamp-{name}')
            lows=np.array([b[5] for b in boxes]); highs=np.array([b[6] for b in boxes])
            bounds[0]=np.minimum(bounds[0],lows.min(0)); bounds[1]=np.maximum(bounds[1],highs.max(0))
            pairs=[]
            for i,box in enumerate(boxes):
                if frame in (0,total) and box[1]:
                    lo,hi=register_reference.paper_projection(box)
                    if hi[2]>1e-7 and hi[0]>0 and lo[0]<23.8 and hi[1]>0 and lo[1]<11.9:
                        parked.add(box[0])
                js=np.where(np.all(np.minimum(highs,box[6])-np.maximum(lows,box[5])>1e-8,axis=1)
                            &(np.arange(len(boxes))>i))[0]
                pairs.extend((i,int(j)) for j in js)
            for (i,j),depth in zip(pairs,pair_penetrations(boxes,pairs)):
                if not depth: continue
                box,other=boxes[i],boxes[j]; pair=tuple(sorted((box[0],other[0])))
                allow=d.contacts.get(pair)
                valid=allow is not None and depth<=allow['maximumPenetrationUnits']+1e-6
                if allow and allow.get('phase')=='normal-stroke-only':
                    source_frame=drive_frame(float(frame),u,v) if drive_frame else float(frame)
                    valid=valid and drive_state(source_frame,u,v,normal=False)['phase'] in ('lower stamp normally','lift stamp normally')
                result=observed if valid else collisions
                if pair not in result or depth>result[pair]['depth']:
                    result[pair]={'parts':list(pair),'depth':round(depth,6),'target':name,'frame':float(frame),
                                  'static':not box[1] and not other[1]}
    return {'sampleCount':samples,'stepFrames':step,'collisions':list(collisions.values()),
            'observedContacts':list(observed.values()),'parkedPaperObstructions':sorted(parked),
            'boundsUnits':[(v*16).round(6).tolist() for v in bounds],
            'shapeSha256':hashlib.sha256(json_bytes(compiled)).hexdigest(),
            'pairPolicy':'Every rendered cuboid pair, including static construction and same-ancestor pairs; all 15 SAT axes',
            'declaredContacts':[{'parts':list(pair),**entry} for pair,entry in sorted(d.contacts.items())],
            'limitations':['Finite pose samples, not a continuous collision proof',
                           'Faceted belt/pulley contact permits .014 units local leather compression; no gear-pair exemptions',
                           'Rounded cam followers have a phase-limited .02-unit interpolation allowance during normal travel; seated dwell is exact']}


README='''# Folding waypoint arm — Astra review

- `folding-waypoint-arm` — A two-input drafting arm stamps actual variable positions on the unchanged live map and folds into the clear rear bay.

The temporal wheel is visible under the apron, carried by an oak cradle seated on the engine bed. Its common shaft drives three constant-length leather belts. Each shoulder input pulley has a real journal and axial retainers. Sliding keyed friction collars select A, B or the normal-stroke cam; independent brakes hold unselected outputs. Handoffs happen with the source stopped: retain the new drive before releasing its brake, and set a brake before withdrawing its clutch. The temporal controller commands these short guided selector and brake strokes; a mechanical coordinate computer is not claimed.

A controls the 10.5-unit upper link's absolute angle. B controls the 9.5-unit forearm's absolute angle through an open 1:1 belt carried by the upper link. The physical elbow angle and relative belt travel are B minus A. Both drives turn together while the elbow is folded; then A is held while B unfolds to the waypoint. Both are held during contact. A separate, retained axial face cam lowers the entire guided carrier normally by 0.6 units over 2.4 seconds. Two opposed bronze follower shoes with rounded, faceted toes ride the cam; carrier height comes from the exact vertical collision boundary of those authored cuboids. A flat cam dwell supports the stamp, followed by lift, fold, and coupled return. The unequal links leave a one-unit wrist offset at home, clearing the shoulder shafts.

Targets are parameters, not six unrelated canned paths. The six animations demonstrate the centre, four corners, and the difficult near-shoulder upper centre. `targets.json` records true runtime UV coordinates, sole name, seated frames and drive phases. U0 is viewer-left: X=11.9-23.8u, V=1+11.9v. The paper's radial range [1.2,17.6981] lies inside the arm's analytic reach annulus [1,20]. A 25×25 target grid also checks complete approach/return centrelines. The full cuboid audit samples all six demonstration cycles at half frames. The 0.24-unit stamp sole can be centred on a border; part of its footprint then overhangs the paper onto the clear backing area. No centre clamping or mirrored target mapping is used.

Unlike the Geneva register proposal, this candidate physically reaches over the paper and stamps the selected visible waypoint. The Geneva source remains as historical decision evidence; it is not part of this current candidate. Register, copy and release/delete may share this physical transport while their temporal record data differs. There are no new consumables, fuel, player selectors or automatic pan/zoom.

The later server controller must provide marker identity, operation, map-view revision, target UV and authoritative start/stage timing. It must revalidate the current manual view before contact and lift/cancel/replan if the target moves or leaves the visible surface. It must never freeze manual navigation for a whole cycle. Persist stable parked states and replan interrupted work; late joiners reconstruct the current bounded job from authoritative parameters. Per-job generated animation poses or a bounded joint renderer can express this parameterized mechanism. No runtime controller or gameplay change is included here.

Oak carries the frame, links, cradle and broad cam ribs. Bronze is limited to shafts, repeated sliding contacts, journals, retaining collars and the cam track. Brass is used for lightly loaded selectors, fittings and the stamp barrel; leather provides belts and brake lining. There are no brass-to-brass gear teeth. Broad wooden parts avoid an unjustified iron or steel upgrade.

All named contact declarations are listed in `clearance.json`, with measured maxima separately from their limits. No animated owner, complete assembly, gear pair or static group is excluded from collision checking. Ring and cam sectors overlap only as declared constituent pieces of a manufactured solid. Plain journals and belts use faceted cuboid approximations: the leather/pulley contact allowance is at most 0.014 units, and journal radial relief varies around the facets. These are visual kinematics and clearance checks, not a friction, load, fatigue or manufacturing-tolerance simulation. CPU renders are diagnostic; native sampled transform/contact comparison is separate and neither establishes in-game blending or appearance.

The rounded cam shoes are exact at authored frames, but linear interpolation between those frames introduces measured vertical overlap up to 0.015800 units and relief up to 0.019842 units on the faceted ramps. `cam-interpolation.json` records the extrema. Named cam/toe contacts therefore have a 0.02-unit allowance restricted to normal travel, roughly 0.00125 blocks. This is disclosed animation/faceting error, not elastic brass or a continuous zero-penetration claim. The finite stationary stamp dwell and parked state are exact. A future procedural renderer can evaluate the support solver continuously instead of interpolating its sampled offsets.
'''


def publish_staging(root,*,require_dense=True):
    root=Path(root).resolve(); review=(root/REVIEW_ROOT).resolve()
    stage,managed,backup=(review/n for n in ('.current-build','current','.current-old'))
    for path in (stage,managed,backup): path.relative_to(root)
    evidence=json.loads((stage/'clearance.json').read_text())
    shape=json.loads((stage/CANDIDATE/'assembly.shape.json').read_text())
    if evidence['collisions'] or evidence['parkedPaperObstructions']:
        raise ValueError('Cannot publish a candidate with unapproved contacts or obstructed paper')
    if require_dense and evidence['stepFrames']>.5:
        raise ValueError('Publication requires the half-frame audit')
    if evidence['shapeSha256']!=hashlib.sha256(json_bytes(shape)).hexdigest():
        raise ValueError('Audit does not match the staged assembly')
    if backup.exists(): shutil.rmtree(backup)
    if managed.exists(): managed.replace(backup)
    stage.replace(managed)
    if backup.exists(): shutil.rmtree(backup)
    return managed


def build_review(root,*,audit_step=.5,evidence=None,publish=True):
    root=Path(root).resolve()
    stage=(root/REVIEW_ROOT/'.current-build').resolve(); stage.relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    stage=build_staging(root)
    evidence=evidence or audit(audit_step)
    if evidence['collisions'] or evidence['parkedPaperObstructions']:
        raise ValueError('Review package still has unapproved contact or a parked obstruction')
    (stage/'clearance.json').write_bytes(json_bytes(evidence))
    (stage/'targets.json').write_bytes(json_bytes(target_metadata()))
    (stage/'reach.json').write_bytes(json_bytes(reach_report()))
    (stage/'cam-interpolation.json').write_bytes(json_bytes(cam_sampling_report()))
    (stage/'support-matrix.json').write_bytes(json_bytes(SUPPORT_MATRIX))
    (stage/'README.md').write_text(README,encoding='utf-8')
    (stage/'.gearwright-review.json').write_bytes(json_bytes({
        'version':1,'source':'graphics/review/cartography_astra_arm.py',
        'managedPath':f'{REVIEW_ROOT.as_posix()}/current','candidates':[CANDIDATE],
        'states':['assembly','exposed-mechanism'],'animations':[f'stamp-{name}' for name in TARGETS],
        'decision':{'status':'awaiting-maintainer','runtimePromotion':False},'surface':SURFACE,
        'historicalReference':'graphics/review/cartography_astra.py',
        'mechanism':{'upperLinkUnits':UPPER_LENGTH,'foreLinkUnits':FORE_LENGTH,
                     'normalStrokeUnits':LIFT_STROKE,'targeting':'variable runtime map UV',
                     'paperNavigation':'manual; revalidate view revision before contact'},
        'sourceSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        'shapeSha256':evidence['shapeSha256'],
    }))
    # These are explicitly owned, temporary inspection outputs, never historical decision evidence.
    for relative in ('root-inspection','arm-clearance-wip.json',f'{CANDIDATE}/drive-checkpoint'):
        temporary=(stage/relative).resolve(); temporary.relative_to(stage.resolve())
        if temporary.is_dir(): shutil.rmtree(temporary)
        elif temporary.exists(): temporary.unlink()
    if publish:
        return publish_staging(root,require_dense=True)
    return stage


def render_review(root,game,managed,*,motion=False):
    from gearwright_graphics.photoshoot import build_parser,run
    from PIL import Image,ImageSequence
    root=Path(root).resolve(); managed=Path(managed).resolve(); parser=build_parser()
    targets=target_metadata(); contact=targets['centre']['seatedFrames'][1]
    evidence=[]
    for state in ('assembly','exposed-mechanism'):
        common=['--vintage-story',str(game),'--mod',str(root),'--model',str(managed/CANDIDATE/f'{state}.shape.json'),
                '--strict-textures','--orthographic','--orthographic-scale','2.8','--camera-target','1,.9,.5',
                '--light-direction','.6,.7,-1','--animation','stamp-centre']
        run(parser.parse_args([*common,'--views','front-right,front,back,left,right,top,bottom','--frames',f'0,{contact}',
            '--size','640x640','--contact-sheet','--output',str(managed/CANDIDATE/f'stills-{state}')]),root)
        eye=list(common); eye.remove('--orthographic'); eye[eye.index('--camera-target')+1]='1,1.15,.6'
        run(parser.parse_args([*eye,'--camera-position','1,1.65,-2','--views','front','--frames',f'0,{contact}',
            '--size','960x720','--contact-sheet','--output',str(managed/CANDIDATE/f'eye-height-{state}')]),root)
        if state=='exposed-mechanism':
            for label,scale,target in (('drive-detail','1.8','1,1.15,.65'),('source-detail','1.1','1,.75,.55'),
                                       ('shoulder-detail','.85','1,1.65,.8')):
                detail=list(common); detail[detail.index('--orthographic-scale')+1]=scale
                detail[detail.index('--camera-target')+1]=target
                run(parser.parse_args([*detail,'--views','front-right,back','--frames',f'0,{contact}',
                    '--size','800x800','--contact-sheet','--output',str(managed/CANDIDATE/label)]),root)
        if state=='assembly':
            for name,meta in targets.items():
                variant=list(common); variant[variant.index('--animation')+1]=meta['animation']
                run(parser.parse_args([*variant,'--views','front-right','--frames',str(meta['seatedFrames'][1]),
                    '--size','640x640','--output',str(managed/CANDIDATE/'targets'/name)]),root)
        if motion and state=='assembly':
            for name in ('lower-right',):
                meta=targets[name]; total=meta['lastFrame']; frames=list(range(0,total,4))
                variant=list(common); variant[variant.index('--animation')+1]=meta['animation']
                paths=run(parser.parse_args([*variant,'--views','front-right','--frames',','.join(map(str,frames)),
                    '--size','480x480','--output',str(managed/CANDIDATE/f'motion-{state}-{name}')]),root)
                images=[]
                for path in paths:
                    with Image.open(path) as im: images.append(im.convert('RGB'))
                deadlines=[round(f/FPS*100)*10 for f in [*frames,total]]
                durations=[b-a for a,b in zip(deadlines,deadlines[1:])]
                destination=managed/CANDIDATE/f'{state}-{name}.gif'
                images[0].save(destination,save_all=True,append_images=images[1:],duration=durations,loop=0,optimize=False)
                with Image.open(destination) as saved:
                    decoded=[f.info.get('duration',0) for f in ImageSequence.Iterator(saved)]
                if sum(decoded)!=deadlines[-1]: raise ValueError('Saved motion duration changed')
                sheet=Image.new('RGB',(4*240,3*240),(20,23,28))
                for tile,index in enumerate(np.linspace(0,len(images)-1,12).round().astype(int)):
                    sheet.paste(images[index].resize((240,240),Image.Resampling.NEAREST),((tile%4)*240,(tile//4)*240))
                sheet.save(managed/CANDIDATE/'motion-phase-inspection.png')
                evidence.append({'file':destination.relative_to(managed).as_posix(),'target':name,'state':state,
                                 'sourceFps':FPS,'sourceLastFrame':total,'durationMilliseconds':sum(decoded),
                                 'decodedFrames':len(decoded),'speed':'actual authored duration; nearest 10ms GIF precision'})
        print(f'Rendered {state}',flush=True)
    (managed/'motion-evidence.json').write_bytes(json_bytes(evidence))


def main():
    import argparse,json
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build',action='store_true')
    parser.add_argument('--audit',action='store_true')
    parser.add_argument('--cam-report',action='store_true')
    parser.add_argument('--prepare',action='store_true')
    parser.add_argument('--publish',action='store_true')
    parser.add_argument('--render',action='store_true')
    parser.add_argument('--motion',action='store_true')
    parser.add_argument('--vintage-story',type=Path)
    parser.add_argument('--step',type=float,default=.5)
    parser.add_argument('--root',type=Path,default=Path.cwd())
    args=parser.parse_args()
    if args.cam_report:
        print(json.dumps(cam_sampling_report(),indent=2))
    elif args.publish:
        print(publish_staging(args.root).relative_to(args.root.resolve()).as_posix())
    elif args.prepare:
        print(build_review(args.root,audit_step=args.step,publish=False).relative_to(args.root.resolve()).as_posix())
    elif args.render or args.motion:
        if args.vintage_story is None: parser.error('--render/--motion requires --vintage-story')
        render_review(args.root,args.vintage_story,args.root/REVIEW_ROOT/'.current-build',motion=args.motion)
    elif args.audit:
        evidence=audit(args.step)
        dest=args.root/REVIEW_ROOT/'.current-build'/'arm-clearance-wip.json'
        dest.write_bytes(json_bytes(evidence))
        print(json.dumps({k:v for k,v in evidence.items() if k not in ('collisions','observedContacts','declaredContacts')},indent=2))
        print('Unapproved contacts:',len(evidence['collisions']))
    elif args.build:
        print(build_staging(args.root).relative_to(args.root.resolve()).as_posix())
    else:
        print(json.dumps(reach_report(),indent=2))


if __name__=='__main__':
    main()
