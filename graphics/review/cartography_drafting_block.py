"""Managed review of the maintainer-selected drafting-table underframe.

The builder remains review-only after runtime promotion. It reproduces the
approved geometry from its reusable authoring part and retains decision stills.
"""
from __future__ import annotations

import argparse
from pathlib import Path
import shutil

import numpy as np

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.geometry import _matrix
from gearwright_graphics.model import ModelPackage
from graphics.models.parts._cartography_drafting_parked import (
    BRIDGE_PARK_V, BRIDGE_STROKE, CANDIDATE, FPS, FRAMES, METADATA, OPERATIONS, STATES, SURFACE,
    candidate_shape, runtime_shapes, work_pose,
)
from graphics.review.cartography_table import intersects

REVIEW_ROOT = Path('generated/cartography-block-review')


def posed_boxes(compiled,frame,operation='register'):
    animation=next(a for a in compiled['animations'] if a['code']==operation)
    poses=evaluate_animation(animation,frame)
    targets=set(work_pose(0,operation))
    boxes=[]
    def visit(elements,parent,owner):
        for element in elements:
            start,end=(np.asarray(element[k],dtype=float)/16 for k in ('from','to'))
            name=element['name']
            current=name if name in targets else owner
            matrix=parent @ _matrix(dict(element,**poses.get(name,{})))
            half=(end-start)/2
            if np.all(half>0) and element.get('faces'):
                center=(matrix @ np.r_[(start+end)/2,1])[:3]
                axes=matrix[:3,:3]
                extent=np.abs(axes) @ half
                boxes.append((name,current,center,axes,half,center-extent,center+extent))
            child=np.eye(4)
            child[:3,3]=start
            visit(element.get('children',[]),matrix @ child,current)
    visit(compiled['elements'],np.eye(4),'__static__')
    return boxes


def paper_projection(box):
    """Conservative OBB projection in live-paper U/V/outward model units."""
    basis=np.array([SURFACE[key] for key in ('uUnit','vUnit','outwardNormal')])
    center=basis @ (box[2]*16-np.array(SURFACE['originUnits']))
    extent=np.abs(basis @ box[3]) @ (box[4]*16)
    return center-extent,center+extent


def parked_paper_clearance(compiled,frame):
    """Check every moving part in front of the actual paper rectangle."""
    obstructions=[]
    upper_gaps=[]
    projections=[]
    for box in posed_boxes(compiled,frame):
        if box[1]=='__static__':
            continue
        lo,hi=paper_projection(box)
        projections.append((lo,hi))
        if hi[2]<=0 or hi[0]<=0 or lo[0]>=SURFACE['widthUnits']:
            continue
        if hi[1]>0 and lo[1]<SURFACE['heightUnits']:
            obstructions.append(box[0])
        if lo[1]>=SURFACE['heightUnits']:
            upper_gaps.append(float(lo[1]-SURFACE['heightUnits']))
    return {'frame':frame,'obstructions':obstructions,'upperEdgeGapUnits':min(upper_gaps),
            'movingBoardVMaxUnits':max(float(hi[1]+1) for lo,hi in projections),
            'movingBoardZMinUnits':min(float(-hi[2]-.235) for lo,hi in projections)}


def audit(*,step=1):
    compiled=compile_shape(candidate_shape())
    minimum,maximum=np.full(3,np.inf),np.full(3,-np.inf)
    collisions={}
    # These are deliberate engineering contact interfaces, reported separately
    # from incidental penetrations. No whole-machine ignore list is used.
    contacts={
        frozenset(('temporal-drive','brass-pinion')):'16:8 working tooth contact',
        frozenset(('brass-pinion','oak-cam-wheel')):'8:16 brass against oak teeth',
        frozenset(('y-eccentric','y-yoke')):'sliding bronze cam pin in slot',
        frozenset(('oak-cam-wheel','y-eccentric')):'rigid keyed camshaft connection',
    }
    observed={}
    joints={
        frozenset(('nib-pressure-cable-return','nib-pressure-lever')):'taut cable attached to nib lever',
        frozenset(('y-bridge-attachment','y-side-front-return')):'bolted bridge/pushrod attachment',
        frozenset(('nib-cam-rise','nib-follower-plunger')):'spring-return follower rides the fixed nib cam',
    }
    frames=sorted(set([*range(0,FRAMES,step),8,43,51,60,70,78,111,119,.5,59.5]))
    for frame in frames:
        boxes=posed_boxes(compiled,frame)
        lows,highs=np.array([b[5] for b in boxes]),np.array([b[6] for b in boxes])
        owners=np.array([b[1] for b in boxes])
        minimum,maximum=np.minimum(minimum,lows.min(0)),np.maximum(maximum,highs.max(0))
        for i,box in enumerate(boxes):
            possible=np.where(np.all(np.minimum(highs,box[6])-np.maximum(lows,box[5])>1e-8,axis=1)&(owners!=box[1])&(np.arange(len(boxes))>i))[0]
            for j in possible:
                other=boxes[j]
                pair=frozenset((box[0],other[0]))
                if pair in collisions or not intersects(box,other):
                    continue
                interface=frozenset((box[1],other[1]))
                if pair in joints:
                    observed[tuple(sorted(pair))]=joints[pair]
                elif interface in contacts:
                    observed[tuple(sorted(interface))]=contacts[interface]
                else:
                    collisions[pair]=frame
    first,last=posed_boxes(compiled,0),posed_boxes(compiled,119)
    park=max(max(float(np.max(np.abs(a[2]-b[2]))),float(np.max(np.abs(a[3]-b[3])))) for a,b in zip(first,last))
    return {'fps':FPS,'frames':FRAMES,'seconds':FRAMES/FPS,'samples':len(frames),
            'parkMaxPoseError':park,'boundsUnits':[(minimum*16).round(6).tolist(),(maximum*16).round(6).tolist()],
            'parkedPaperClearance':[parked_paper_clearance(compiled,frame) for frame in (0,119)],
            'contactInterfaces':[{'targets':list(pair),'reason':reason} for pair,reason in sorted(observed.items())],
            'collisions':[{'parts':sorted(pair),'frame':frame} for pair,frame in collisions.items()]}


def build_review(root):
    root=Path(root).resolve()
    review=(root/REVIEW_ROOT).resolve()
    managed,staging,backup=(review/name for name in ('current','.current-build','.current-old'))
    for path in (review,managed,staging,backup):
        path.relative_to(root)
    review.mkdir(parents=True,exist_ok=True)
    for path in (staging,backup):
        if path.exists(): shutil.rmtree(path)
    package=ModelPackage('cartography_block_review')
    for state in STATES:
        package.shape(candidate_shape(state),f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/{state}.shape.json')
    build_package(package,root,write=True)
    evidence=audit()
    (staging/'.gearwright-review.json').write_bytes(json_bytes({
        'version':1,'source':'graphics/review/cartography_drafting_block.py',
        'managedPath':f'{REVIEW_ROOT.as_posix()}/current','candidates':[CANDIDATE],
        'states':list(STATES),'animations':list(OPERATIONS),
        'decision':{'status':'approved','runtimePromotion':True,'candidate':CANDIDATE,
            'basis':METADATA['approvalBasis'],'reviewedAssemblySha256':METADATA['reviewedAssemblySha256']},
        'surface':SURFACE,'animationContract':{'fps':FPS,'frames':FRAMES,'idle':'parked; no animation',
            'triggers':['waypoint register','waypoint copy','waypoint release'],
            'end':'Hold; controller stops after frame119','targets':list(work_pose(0)),
            'mapNavigation':'manual pan/zoom; future machine arrival auto-focus excluded'},
        'mechanism':{'trainTeeth':[16,8,16],'materials':['temporal input','brass idler','oak output'],
            'loadPath':'oak bed and ladder into legs; bronze replaceable axle journals; brass straps and light slides',
            'limits':'No external power or fuel. Input supplies only event-driven register work.',
            'yStrokeUnits':BRIDGE_STROKE,'bridgeParkVUnits':BRIDGE_PARK_V,
            'parkedPaperGapUnits':.5,'nibLiftUnits':.42},
        'clearance':evidence,
        'textureProvenance':{'paper':'inspected game:item/lore/item-paper-blank; UV crop(6,5)-(24,27)',
            'other':'accepted A material references, unchanged'},
    }))
    (staging/'README.md').write_text('\n'.join([
        '# Drafting engine: mechanism beneath the desk','',
        f'- `{CANDIDATE}` - Selected A silhouette, open tilted map and one low underboard temporal engine.',
        '', 'The assembly retains the board and storage. Exposed-mechanism removes only occluding wood and paper so the complete transmission can be inspected.',
        'The 16:8:16 train drives an exposed eccentric cam on a supported common shaft, a slotted crosshead and a side pushrod. A fixed guide cam presses the spring-return nib through a short cable as the bridge reaches its registration stroke. The brass pinion meshes against the temporal input and oak output; brass never meshes against brass.',
        'Wood carries the desk and slow broad wheels; straps prevent splitting, bronze journals and pins carry repeated sliding wear, and brass serves compact lightly loaded fittings. Copper would wear at these contacts; iron and steel are unnecessary for this small load.',
        'The review uses plain paper; the runtime 256x128 live map uses the exact 23.8x11.9 unit surface contract in the manifest. Manual map pan and zoom do not move the machine. Automatic focus for future machine markers is excluded.',
        'register, copy and release are four-second, 120-frame one-shot actions at 30fps. Every moving part parks at both ends. The nib makes a short confirmation stroke when the server accepts a waypoint action.',
        'At rest the complete bridge, nib and pen guides park beyond the upper paper edge, with at least 0.5 model units of clearance. The reversed cam stroke briefly brings the nib onto the paper for an accepted waypoint action, then returns it to the clear parking bay. Side rails and the supported pushrod extend to that bay without crossing the paper.',
        'The maintainer selected A and requested this underframe refinement. Runtime ownership is graphics/models/cartography_table.py; this builder still writes only the managed review package. External fuel and mechanical power are absent.',
        'The collision audit checks every authored frame and distinguishes intended tooth/pin contact from accidental penetration. A separate projection check includes every moving part above the live paper at frames 0 and 119. CPU stills are diagnostics; engine-sensitive rendering remains subject to the maintainer in Vintage Story.', '',
    ]),encoding='utf-8')
    # Preserve decision stills when the rebuilt geometry is byte-identical.
    # They remain inside the same atomic review replacement, never runtime.
    for state in STATES:
        before=managed/CANDIDATE/f'{state}.shape.json'
        after=staging/CANDIDATE/f'{state}.shape.json'
        if before.exists() and before.read_bytes()==after.read_bytes():
            for prefix in ('stills','phases'):
                images=managed/CANDIDATE/f'{prefix}-{state}'
                if images.is_dir():
                    shutil.copytree(images,staging/CANDIDATE/images.name)
    if managed.exists(): managed.replace(backup)
    staging.replace(managed)
    if backup.exists(): shutil.rmtree(backup)
    return managed


def render_review(root,game,managed):
    from gearwright_graphics.photoshoot import build_parser,run
    for state in STATES:
        args=['--vintage-story',str(game),'--mod',str(root),'--model',str(managed/CANDIDATE/f'{state}.shape.json'),
              '--strict-textures','--orthographic','--orthographic-scale','2.8',
              '--camera-target','1,.85,.5','--light-direction','.6,.7,-1',
              '--animation','register','--views','isometric,front,back,left,right,top,bottom',
              '--frames','0','--size','720x720','--contact-sheet','--output',str(managed/CANDIDATE/f'stills-{state}')]
        run(build_parser().parse_args(args),root)
        phases=[*args]
        for flag,value in (('--views','isometric'),('--frames','0,30,60,90,119'),('--size','560x560'),('--output',str(managed/CANDIDATE/f'phases-{state}'))):
            phases[phases.index(flag)+1]=value
        run(build_parser().parse_args(phases),root)
        print(f'Rendered {state}',flush=True)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root',type=Path,default=Path.cwd())
    parser.add_argument('--vintage-story',type=Path)
    parser.add_argument('--render',action='store_true')
    parser.add_argument('--audit',action='store_true')
    args=parser.parse_args()
    if args.audit:
        import json
        print(json.dumps(audit(),indent=2))
        return
    if args.render and args.vintage_story is None:
        parser.error('--render requires --vintage-story')
    managed=build_review(args.root)
    if args.render: render_review(args.root,args.vintage_story,managed)
    print(managed.relative_to(args.root.resolve()).as_posix())


if __name__=='__main__':
    main()
