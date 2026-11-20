"""Review-only exposed three-output gearbox beneath the accepted drafting arm."""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import replace
from math import atan2, degrees, hypot
from pathlib import Path
import hashlib
import json
import shutil
import numpy as np

from graphics.review import cartography_astra_arm as arm
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import Animation, ElementRef, Keyframe, ModelPackage, Vec3

REVIEW_ROOT=arm.REVIEW_ROOT
CANDIDATE=arm.CANDIDATE
CENTRES={'a':(-4.3,2.0),'b':(-1.0,-1.3),'z':(2.3,2.0)}
GEAR_Z=10.0
INPUT=(-1.0,2.0)
GEAR_RATIO=2.0
TOOTH_FACETING_ALLOWANCE=.015
SUPPORT_MATRIX={**arm.SUPPORT_MATRIX,
    'lower temporal input':{'radial':['gb-input-bearing-front','gb-input-bearing-rear'],
        'axial':['gb-input-thrust-front','gb-input-thrust-rear'],
        'loadPath':'Two bronze journals → oak crossbearers and cheeks → two bed tenons → upper oak bed rail → bed posts → original engine bed; the light temporal hub and pinion are keyed to this retained shaft'},
    'three gearbox outputs':{'radial':['gb-a/b/z-bearing-front','gb-a/b/z-bearing-rear'],
        'axial':['gb-a/b/z-thrust-front','gb-a/b/z-thrust-rear'],
        'loadPath':'Separated front/rear journals → oak bearing bridges → two continuous support cheeks → bed tenons → oak bed rails and posts; continuous bronze shafts carry the three belt pulleys'},
    'three free reduction gears':{'radial':['gb-a/b/z-gear-journal'],
        'axial':['gb-a/b/z-gear-thrust-front','gb-a/b/z-gear-thrust-rear'],
        'loadPath':'Bronze sleeves on the independently retained output shafts; front/rear thrust collars capture the free-wheel hubs at normal Z 9.82 and 10.18; replaceable oak teeth mesh with bronze input teeth'},
    'three lower selectors and brakes':{'radial':['gb-a/b/z-fork-slide','gb-a/b/z-brake-slide'],
        'axial':['gb-a/b/z-fork-groove-near/far','gb-a/b/z-fork-near/far'],
        'loadPath':'Fork slide outer face touches the left oak cheek; brake slide touches the right cheek. Fork tines touch both groove faces, retaining a 0.1-unit clutch stroke. Independent leather shoes react through fixed guides. No unmodeled detent or bearing is claimed'},
}
for obsolete in ('common temporal input',): SUPPORT_MATRIX.pop(obsolete)


def drive_state(frame,u,v):
    state=arm.drive_state(frame,u,v)
    return {**state,'gearboxInput':-GEAR_RATIO*state['source']}


def ring(name): return [f'{name}-{i}' for i in range(8)]
def tube(name): return [f'{name}-{side}' for side in ('left','right','bottom','top')]


def gear(d,name,teeth,radius,parent,*,wood=False,phase=0):
    """Faceted roots with individually named replaceable rectangular teeth."""
    material=d.wood if wood else d.bronze
    root=(radius-.28)*.9238795325
    d.annulus(f'{name}-rim',max(.4,root-.32),root,-.18,.18,parent=parent,material=material)
    d.annulus(f'{name}-hub',.28 if wood else .12,.56,-.18,.18,parent=parent)
    if not wood:
        d.interface(ring(f'{name}-hub'),ring(f'{name}-rim'),'Compact bronze pinion hub and rim are one machined blank',.13)
    for i in range(4):
        spoke=f'{name}-spoke-{i}'
        d.box(spoke,(-.13,.43,-.16),(.13,root-.05,.16),material,parent=parent,
              rotation_origin=(0,0,0),rotation=(0,0,i*90))
        d.interface([spoke],ring(f'{name}-hub')+ring(f'{name}-rim'),'Named spoke tenon seated into its own hub and rim',.27)
    for i in range(teeth):
        tooth=f'{name}-tooth-{i}'
        d.box(tooth,(-.13253,root-.06,-.18),(.13253,radius+.12,.18),material,parent=parent,
              rotation_origin=(0,0,0),rotation=(0,0,phase+i*360/teeth))
        d.interface([tooth],ring(f'{name}-rim'),'Replaceable tooth root seated into its own gear rim',.22)
        d.interface([tooth],[f'{name}-spoke-{j}' for j in range(4)],'Named radial tooth tenon seats against its own supporting spoke root',.013)


def design(state='assembly'):
    d=arm.arm_geometry(state); s=d.shape
    remove={e.name for e in s.elements if e.name.startswith(('source-','engine-cradle-','temporal-')) or
            e.name=='common-input-axle' or any(e.name.startswith(f'{a}-power-belt') or e.name.startswith(f'{a}-source-wheel') for a in CENTRES)}
    s.elements=[e for e in s.elements if e.name not in remove]
    s._refs={e.name:ElementRef(s.id,e.name) for e in s.elements}
    d.contacts={p:c for p,c in d.contacts.items() if not set(p)&remove}
    input_fixed=d.pivot('gb-input-datum',(*INPUT,0),parent=d.desk)
    source=d.pivot('temporal-source',(0,0,0),parent=input_fixed)
    wheel=d.pivot('temporal-wheel-position',(0,0,14.25),parent=source)
    d.temporal_wheel(wheel)
    d.contacts.pop(tuple(sorted(('temporal-hub','input-axle'))))
    d.box('gb-input-shaft',(-.12,-.12,6.7),(.12,.12,12.5),d.bronze,parent=source)
    d.join('temporal-hub','gb-input-shaft','Temporal wheel is keyed to the sole input shaft',.67)
    pinion=d.pivot('gb-input-pinion',(0,0,GEAR_Z),parent=source)
    gear(d,'gb-input',12,1.1,pinion)
    d.interface(['gb-input-shaft'],ring('gb-input-hub'),'Input pinion hub keyed onto its bronze shaft',.06)
    for label,z in (('front',6.9),('rear',8.9)):
        d.square_tube(f'gb-input-bearing-{label}',.21,.45,z,z+.3,parent=input_fixed)
        d.annulus(f'gb-input-journal-{label}',.12,.19,z,z+.3,parent=source)
        d.interface(['gb-input-shaft'],ring(f'gb-input-journal-{label}'),'Round bronze journal keyed to the square input shaft',.06)
    for label,z in (('front',6.85),('rear',9.2)):
        d.annulus(f'gb-input-thrust-{label}',.12,.48,z,z+.05,parent=source)
        d.interface(['gb-input-shaft'],ring(f'gb-input-thrust-{label}'),'Axial retaining shoulder keyed to the input shaft',.06)
    for side,x0 in (('left',-1.4),('right',1.12)):
        d.box(f'gb-input-{side}-cheek',(x0,-.2,6.9),(x0+.28,.2,9.3),parent=input_fixed)
        d.box(f'gb-input-{side}-bed-tenon',(x0,.2,8.9),(x0+.28,1.7,9.3),parent=input_fixed)
    for label,z in (('front',6.9),('rear',8.9)):
        for side,x0,x1 in (('left',-1.4,-.45),('right',.45,1.4)):
            d.box(f'gb-input-{label}-{side}-bridge',(x0,-.2,z),(x1,.2,z+.3),parent=input_fixed)
            d.join(f'gb-input-{label}-{side}-bridge',f'gb-input-{side}-cheek','Crossbearer lap into the input bearing cheek',.29)
    for i,(axis,(x,y)) in enumerate(CENTRES.items()):
        level=1.9+i*.9
        belt_level=1.9+i*.9; prefix=f'gb-{axis}'
        fixed=d.pivot(f'{prefix}-datum',(x,y,0),parent=d.desk)
        output=d.pivot(f'{prefix}-output',(0,0,0),parent=fixed)
        free=d.pivot(f'{prefix}-free-gear',(0,0,GEAR_Z),parent=fixed)
        gear(d,prefix,24,2.2,free,wood=True,phase=7.5)
        d.box(f'{prefix}-shaft',(-.12,-.12,level-.12),(.12,.12,10.3),d.bronze,parent=output)
        d.annulus(f'{prefix}-pulley',.12,.65,level-.1,level+.1,parent=output)
        d.interface([f'{prefix}-shaft'],ring(f'{prefix}-pulley'),'Belt pulley keyed directly to its independent output shaft',.06)
        front_bearing=level+.35
        for label,z in (('front',front_bearing),('rear',8.45)):
            d.square_tube(f'{prefix}-bearing-{label}',.21,.4,z,z+.3,parent=fixed)
            d.annulus(f'{prefix}-journal-{label}',.12,.19,z,z+.3,parent=output)
            d.interface([f'{prefix}-shaft'],ring(f'{prefix}-journal-{label}'),'Round journal keyed to the square output shaft',.06)
        for label,z in (('front',8.4),('rear',8.75)):
            d.annulus(f'{prefix}-thrust-{label}',.12,.43,z,z+.05,parent=output)
            d.interface([f'{prefix}-shaft'],ring(f'{prefix}-thrust-{label}'),'Retaining collar carries output shaft thrust into its rear bearing',.06)
        d.annulus(f'{prefix}-gear-journal',.12,.255,9.82,10.18,parent=output)
        for label,z in (('front',9.77),('rear',10.18)):
            d.annulus(f'{prefix}-gear-thrust-{label}',.12,.38,z,z+.05,parent=output)
        d.interface([f'{prefix}-shaft'],ring(f'{prefix}-gear-journal')+ring(f'{prefix}-gear-thrust-front')+ring(f'{prefix}-gear-thrust-rear'),
                    'Free gear journal and two thrust collars are keyed to the retained output shaft',.06)
        collar=d.pivot(f'{prefix}-clutch-collar',(0,0,9.62),parent=output)
        d.annulus(f'{prefix}-clutch-face',.4,.9,-.02,.1,parent=collar)
        d.annulus(f'{prefix}-clutch-web',.12,.55,-.12,-.02,parent=collar)
        d.square_tube(f'{prefix}-clutch-retainer',.12,.18,-.4,-.12,parent=collar)
        for lip,z in (('near',-.32),('far',-.2)):
            d.annulus(f'{prefix}-fork-groove-{lip}',.18,.9,z,z+.04,parent=collar)
        d.interface(tube(f'{prefix}-clutch-retainer'),ring(f'{prefix}-clutch-web')+ring(f'{prefix}-fork-groove-near')+ring(f'{prefix}-fork-groove-far'),
                    'Keyed sliding collar sleeve retains its two fork-groove lips and clutch web',.08)
        d.interface([f'{prefix}-shaft'],ring(f'{prefix}-clutch-web'),'Sliding clutch web remains keyed to the output shaft',.06)
        fork=d.pivot(f'{prefix}-selector-fork',(0,0,9.62),parent=fixed)
        for side,yy in (('near',-.35),('far',.25)):
            d.box(f'{prefix}-fork-{side}',(-1.15,yy,-.28),(-.84,yy+.1,-.2),d.brass,parent=fork)
        d.box(f'{prefix}-fork-back',(-1.2,-.35,-.275),(-1.1,.35,-.245),d.brass,parent=fork)
        d.box(f'{prefix}-selector-stem',(-1.2,-.05,-.8),(-1.1,.05,-.245),d.bronze,parent=fork)
        d.interface([f'{prefix}-fork-back'],[f'{prefix}-fork-near',f'{prefix}-fork-far',f'{prefix}-selector-stem'],
                    'Individual fork tines and selector stem are brazed into their short crossbar',.036)
        guide=d.pivot(f'{prefix}-selector-guide',(-1.15,0,0),parent=fixed)
        d.square_tube(f'{prefix}-fork-slide',.055,.11,8.9,9.2,parent=guide,material=d.brass)
        d.annulus(f'{prefix}-brake-disc',.12,.85,6.3,6.4,parent=output)
        d.interface([f'{prefix}-shaft'],ring(f'{prefix}-brake-disc'),'Brake disk keyed into the retained output shaft',.06)
        brake=d.pivot(f'{prefix}-brake-shoe',(0,0,0),parent=fixed)
        d.box(f'{prefix}-brake-lining',(.8,-.1,6.25),(.87,.1,6.3),d.leather,parent=brake)
        d.box(f'{prefix}-brake-pad',(.8,-.1,6.18),(1.1,.1,6.25),d.brass,parent=brake)
        d.box(f'{prefix}-brake-stem',(.995,-.025,5.9),(1.045,.025,6.18),d.bronze,parent=brake)
        guide=d.pivot(f'{prefix}-brake-guide',(1.02,0,0),parent=fixed)
        d.square_tube(f'{prefix}-brake-slide',.03,.1,5.95,6.05,parent=guide,material=d.brass)
        # A slim oak cheek carries both the selector and brake guides back to the bed.
        for side,x0,x1 in (('selector',-1.4,-1.26),('brake',1.12,1.4)):
            d.box(f'{prefix}-{side}-backbone',(x0,-.2,front_bearing),(x1,.2,9.3),parent=fixed)
        for label,z in (('front',front_bearing),('rear',8.45)):
            for side,x0,x1 in (('left',-1.4,-.4),('right',.4,1.4)):
                d.box(f'{prefix}-{label}-{side}-bridge',(x0,-.2,z),(x1,.2,z+.3),parent=fixed)
                d.join(f'{prefix}-{label}-{side}-bridge',f'{prefix}-'+('selector' if side=='left' else 'brake')+'-backbone',
                       'Oak journal bridge lap into its longitudinal support cheek',.31)
        for side,x0 in (('left',-1.4),('right',1.12)):
            d.box(f'{prefix}-{side}-bed-tenon',(x0,.2,8.9),(x0+.14,1.7,9.3),parent=fixed)
        length=hypot(x,arm.SHOULDER[1]-y); angle=degrees(atan2(arm.SHOULDER[1]-y,-x))
        belt=d.pivot(f'{axis}-power-belt-base',(x,y,0),(0,0,angle),parent=d.desk)
        d.belt(f'{axis}-power-belt',length,.704,belt_level,parent=belt)
    # Broad oak rails join the three independently supported output cartridges.
    bed=d.pivot('gb-bed-datum',(0,0,0),parent=d.desk)
    for name,lo,hi in (
        ('upper',(-8.2,3.3,9.0),(4.95,3.7,9.4)),
        ('left',(-8.2,0,9.4),(-7.6,3.7,9.8)),
        ('right',(4.65,0,9.4),(4.95,3.7,9.8)),
        ('lower-cross',(-8.2,0,9.0),(4.95,.4,9.4)),
    ):
        d.box(f'gb-bed-{name}',lo,hi,parent=bed)
    for side,x,width in (('left',7.8,.6),('right',20.65,.3)):
        d.box(f'gb-bed-{side}-post',(x,3,9.0),(x+width,10.9,10.0))
        d.interface([f'gb-bed-{side}-post'],['gb-bed-upper',f'gb-bed-{side}'],'Inclined bed corner seats in a shallow notch at the top of its oak post',.65)
    # Each leather path meets only its own pulley facets, with the inherited .014-unit faceting allowance.
    for axis in CENTRES:
        for end,pulley in (('start',f'gb-{axis}-pulley'),('end',f'{axis}-input-wheel')):
            d.interface(ring(pulley),[f'{axis}-power-belt-{end}-bend-{i}' for i in range(8)],
                        'Named leather bend against its own pulley; bounded polygonal contact relief',.014)
        d.interface(ring(f'gb-{axis}-pulley')+ring(f'{axis}-input-wheel'),[f'{axis}-power-belt-stitch'],
                    'Small belt seam follows the same faceted pulley path as its leather backing',.014)
        for side in ('left','right'):
            d.join(f'gb-{axis}-{side}-bed-tenon','gb-bed-lower-cross' if axis=='b' else 'gb-bed-upper',
                   'Named support tenon lapped into the broad oak bed rail',.31)
    for side in ('left','right'):
        d.join(f'gb-input-{side}-bed-tenon','gb-bed-upper','Input bearing tenon lapped into the same broad oak bed',.31)
    # Only tooth pairs that meet at the relevant cardinal mesh point are declared.
    # The index sum is invariant as the pinion advances one tooth and the wheel
    # retreats one tooth. Gear roots, hubs, spokes and other wheel pairs stay ordinary SAT pairs.
    for axis,residues in (('a',(8,9)),('b',(5,6)),('z',(2,3))):
        for pinion_tooth in range(12):
            for wheel_tooth in range(24):
                if (pinion_tooth+wheel_tooth)%12 in residues:
                    d.join(f'gb-input-tooth-{pinion_tooth}',f'gb-{axis}-tooth-{wheel_tooth}',
                           'Named opposing bronze/oak tooth flanks; bounded cuboid-profile faceting contact, not a whole-gear exclusion',TOOTH_FACETING_ALLOWANCE)
    # Existing upper banks remain as synchronous brakes and positive output capture.
    animations=[]
    for animation in s.animations:
        target=animation.code.removeprefix('stamp-'); u,v=arm.TARGETS[target]; keys=[]
        for key in animation.keyframes:
            st=drive_state(key.frame,u,v)
            pose={n:dict(p) for n,p in key.elements.items() if n not in remove}
            pose['temporal-source']={'rotationZ':st['gearboxInput']}
            for axis,(x,y) in CENTRES.items():
                output=st[axis]-(180 if axis=='b' else 0)
                pose[f'gb-{axis}-free-gear']={'rotationZ':st['source']}
                pose[f'gb-{axis}-output']={'rotationZ':output}
                pose[f'gb-{axis}-clutch-collar']={'offsetZ':.1*st['clutch'][axis]}
                pose[f'gb-{axis}-selector-fork']={'offsetZ':.1*st['clutch'][axis]}
                pose[f'gb-{axis}-brake-shoe']={'offsetZ':-.06*(1-st['brake'][axis])}
                pose[f'{axis}-input-pulley']={'rotationZ':output}
                pose[f'{axis}-power-belt-seam']=arm.belt_pose(hypot(x,arm.SHOULDER[1]-y),.744,output*.704/.744)
            keys.append(Keyframe(key.frame,OrderedDict((n,OrderedDict(p)) for n,p in pose.items())))
        animations.append(replace(animation,keyframes=tuple(keys)))
    s.animations=animations
    return d


def audit(step=30,targets=None,compiled=None):
    d=design()
    evidence=arm.audit(step,targets,compiled,design=d)
    evidence['limitations'].append('Named bronze/oak tooth-flank pairs permit at most .015 model units of cuboid-profile faceting relief; roots, spokes, other gears and static construction are not excluded')
    return evidence


def mesh_report(step_degrees=.1):
    """Sweep one complete repeating tooth period, independently of the job cycle."""
    compiled=compile_shape(design().shape)
    angles=np.arange(0,15+step_degrees*.5,step_degrees)
    compiled['animations']=[{'name':'mesh','code':'mesh','quantityframes':len(angles), 'version':1,
        'keyframes':[{'frame':i,'elements':{'temporal-source':{'rotationZ':-2*float(a)},
            **{f'gb-{axis}-free-gear':{'rotationZ':float(a)} for axis in CENTRES}}} for i,a in enumerate(angles)]}]
    maxima={}; gaps={axis:0. for axis in CENTRES}; worst_contacts={axis:-100. for axis in CENTRES}
    for frame,angle in enumerate(angles):
        boxes=arm.register_reference.posed_boxes(compiled,frame,'mesh')
        source=[b for b in boxes if b[0].startswith('gb-input-') and any(f'-{p}-' in b[0] for p in ('rim','spoke','hub','tooth'))]
        for axis in CENTRES:
            output=[b for b in boxes if b[0].startswith(f'gb-{axis}-') and any(f'-{p}-' in b[0] for p in ('rim','spoke','hub','tooth'))]
            nearest=-100.
            for a in source:
                for b in output:
                    axes=np.concatenate((a[3][:,:2].T,b[3][:,:2].T))
                    radii=np.abs(axes@a[3])@a[4]+np.abs(axes@b[3])@b[4]
                    depth=float((radii-np.abs(axes@(b[2]-a[2]))).min()*16)
                    nearest=max(nearest,depth)
                    if depth>1e-6:
                        key=tuple(sorted((a[0],b[0])))
                        if key not in maxima or depth>maxima[key]['depth']:
                            maxima[key]={'parts':list(key),'depth':depth,'outputDegrees':float(angle)}
            gaps[axis]=max(gaps[axis],-nearest)
            worst_contacts[axis]=max(worst_contacts[axis],nearest)
    return {'samples':len(angles),'outputPeriodDegrees':15,'inputPeriodDegrees':30,
            'stepOutputDegrees':step_degrees,'maximumSeparationUnits':gaps,
            'maximumOverlapUnits':{axis:max(0,value) for axis,value in worst_contacts.items()},
            'maximumSignedContactUnits':worst_contacts,'overlappingPairs':list(maxima.values()),
            'toothFacetingAllowanceUnits':TOOTH_FACETING_ALLOWANCE,
            'ratio':'input=-2*free output; 12 bronze teeth against 24 oak teeth',
            'measurement':'Signed four-axis planar SAT on the actual posed gear cuboids; all gears share the same axial plane'}


def build_staging(root):
    root=Path(root).resolve(); package=ModelPackage('cartography_astra_gearbox_review')
    for state in ('assembly','exposed-mechanism'):
        package.shape(design(state).shape,f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/{state}.shape.json')
    build_package(package,root,write=True)
    return root/REVIEW_ROOT/'.current-build'


README=arm.README.replace('# Folding waypoint arm — Astra review','# Folding waypoint arm with exposed gearbox — Astra review').replace(
    'The temporal wheel is visible under the apron, carried by an oak cradle seated on the engine bed. Its common shaft drives three constant-length leather belts. Each shoulder input pulley has a real journal and axial retainers. Sliding keyed friction collars select A, B or the normal-stroke cam; independent brakes hold unselected outputs. Handoffs happen with the source stopped: retain the new drive before releasing its brake, and set a brake before withdrawing its clutch. The temporal controller commands these short guided selector and brake strokes; a mechanical coordinate computer is not claimed.',
    'One temporal wheel drives a 12-tooth bronze pinion beneath the table. It meshes with three exposed 24-tooth oak wheels: A on the left, B below, and Z on the right. The input turns at minus twice the free-wheel angle, providing a real 2:1 reduction. Each wooden wheel has a retained bronze journal on its own output shaft. A sliding keyed friction collar selects that wheel; a separate leather brake holds the shaft. Three constant-length belts connect these outputs to the shoulder. Their seams follow the outer leather surface at the pulley\'s material speed. No decorative gear rotates independently of this useful power path.\n\nThe broad oak bed and its two posts carry the lower gearbox into the original engine bed. Separate front and rear bronze journals support every output shaft; rear thrust collars retain the shaft, and another pair captures each free wooden gear. Guided forks touch both sides of their collar grooves. The original upper clutch/brake banks remain synchronized as output capture and holding hardware, preserving the accepted arm assembly. The controller stops the input during handoffs, retains a clutch before releasing its brake, and sets a brake before withdrawing its clutch. The temporal controller commands the guided selectors; a mechanical coordinate computer is not claimed.\n\nThe four gear bodies share one plane behind the support cheeks. Root radii account for the circumscribed radius of the eight-facet annuli. `gear-mesh.json` sweeps a full repeating tooth period at 0.1-degree output increments. Only named bronze/oak tooth-flank pairs at the three actual mesh points have a 0.015-unit cuboid-profile contact allowance; no whole gear pair is excluded. This is disclosed geometric faceting, not a material compression or manufactured involute-gear claim.')


def build_review(root,*,audit_step=.5,evidence=None,publish=True):
    root=Path(root).resolve(); stage=(root/REVIEW_ROOT/'.current-build').resolve(); stage.relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    build_staging(root)
    evidence=evidence or audit(audit_step)
    if evidence['collisions'] or evidence['parkedPaperObstructions']:
        (stage/'gearbox-clearance-wip.json').write_bytes(json_bytes(evidence))
        raise ValueError('Gearbox review still has unapproved contact or a parked paper obstruction')
    report=mesh_report()
    if max(report['maximumOverlapUnits'].values())>TOOTH_FACETING_ALLOWANCE:
        raise ValueError('Local gear mesh exceeds its named flank allowance')
    for name,value in (
        ('clearance.json',evidence),('targets.json',arm.target_metadata()),('reach.json',arm.reach_report()),
        ('cam-interpolation.json',arm.cam_sampling_report()),('support-matrix.json',SUPPORT_MATRIX),('gear-mesh.json',report),
    ): (stage/name).write_bytes(json_bytes(value))
    (stage/'README.md').write_text(README,encoding='utf-8')
    (stage/'.gearwright-review.json').write_bytes(json_bytes({
        'version':1,'source':'graphics/review/cartography_astra_gearbox.py',
        'managedPath':f'{REVIEW_ROOT.as_posix()}/current','candidates':[CANDIDATE],
        'states':['assembly','exposed-mechanism'],'animations':[f'stamp-{name}' for name in arm.TARGETS],
        'decision':{'status':'awaiting-maintainer','runtimePromotion':False},'surface':arm.SURFACE,
        'baseArmSource':'graphics/review/cartography_astra_arm.py',
        'mechanism':{'upperLinkUnits':arm.UPPER_LENGTH,'foreLinkUnits':arm.FORE_LENGTH,
                     'normalStrokeUnits':arm.LIFT_STROKE,'targeting':'variable runtime map UV',
                     'paperNavigation':'manual; revalidate view revision before contact',
                     'inputPinionTeeth':12,'outputWheelTeeth':24,'reduction':2,
                     'independentOutputs':['shoulder A','absolute forearm B','normal stroke Z']},
        'sourceSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        'baseSourceSha256':hashlib.sha256(Path(arm.__file__).read_bytes()).hexdigest(),
        'shapeSha256':evidence['shapeSha256'],
    }))
    return arm.publish_staging(root) if publish else stage


def render_review(root,game,managed,*,motion=False):
    arm.render_review(root,game,managed,motion=motion)
    from gearwright_graphics.photoshoot import build_parser,run
    run(build_parser().parse_args([
        '--vintage-story',str(game),'--mod',str(root),'--model',str(Path(managed)/CANDIDATE/'exposed-mechanism.shape.json'),
        '--strict-textures','--orthographic','--orthographic-scale','1.6','--camera-target','.9,.65,.55',
        '--light-direction','.6,.7,-1','--views','front-right,front,back','--animation','stamp-centre',
        '--frames','0,40','--size','800x800','--contact-sheet','--output',str(Path(managed)/CANDIDATE/'gearbox-detail'),
    ]),Path(root))


def main():
    import argparse
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--build',action='store_true'); p.add_argument('--audit',action='store_true')
    p.add_argument('--mesh',action='store_true')
    p.add_argument('--prepare',action='store_true'); p.add_argument('--publish',action='store_true')
    p.add_argument('--render',action='store_true'); p.add_argument('--motion',action='store_true')
    p.add_argument('--vintage-story',type=Path)
    p.add_argument('--step',type=float,default=30); args=p.parse_args()
    root=Path.cwd()
    if args.publish:
        print(arm.publish_staging(root).relative_to(root)); return
    if args.prepare:
        print(build_review(root,audit_step=args.step,publish=False).relative_to(root)); return
    if args.render or args.motion:
        if args.vintage_story is None: p.error('--render/--motion requires --vintage-story')
        render_review(root,args.vintage_story,root/REVIEW_ROOT/'.current-build',motion=args.motion); return
    stage=build_staging(root)
    if args.mesh:
        report=mesh_report()
        (stage/'gear-mesh.json').write_bytes(json_bytes(report))
        print(json.dumps({k:v for k,v in report.items() if k!='overlappingPairs'}))
    if args.audit:
        evidence=audit(args.step)
        (stage/'gearbox-clearance-wip.json').write_bytes(json_bytes(evidence))
        print(json.dumps({'collisions':len(evidence['collisions']),'bounds':evidence['boundsUnits'],'samples':evidence['sampleCount']}))
    print(stage.relative_to(Path.cwd()).as_posix())


if __name__=='__main__': main()
