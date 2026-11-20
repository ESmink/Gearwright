"""Approved cartography table geometry, partitions and finite work poses."""
from __future__ import annotations

from collections import OrderedDict
from copy import deepcopy
from dataclasses import replace
from math import cos, pi, radians, sin

from gearwright_graphics.model import Animation, ElementRef, Keyframe, Vec3
from graphics.models.parts._cartography_drafting_baseline import candidate_shape as historical_shape

METADATA = {
    'approvalBasis': 'Maintainer selected A and the underframe refinement, then requested the complete drafting bridge to park beyond the visible map.',
    'reviewReference': 'generated/cartography-block-review/current/drafting-underframe/assembly.shape.json',
    'reviewedAssemblySha256': 'f41f0906bd30012b273b886c59a028533758f36fa370c56b76f49b579d63a9fe',
    'historicalSource': 'graphics/review/cartography_drafting.py remains unchanged',
    'materialRationale': 'Oak carries the frame and broad low-speed wheel; brass is the small pinion and reinforcement; bronze journals and pins carry repeated sliding wear. Brass never meshes against brass. Copper would wear and higher structural tiers are unnecessary.',
}

CANDIDATE = 'drafting-underframe'
STATES = ('assembly', 'exposed-mechanism')
OPERATIONS = ('register', 'copy', 'release')
FPS, FRAMES = 30, 120
BRIDGE_PARK_V, BRIDGE_STROKE = 14.9, 1.5
TILT = radians(55)
SURFACE = {
    'version': 1,
    'facing': 'north; front is local z-negative; footprint [0,32]x[0,32]x[0,16]',
    'originUnits': [4.1, 16.4 + cos(TILT) + .235 * sin(TILT), 1.5 + sin(TILT) - .235 * cos(TILT)],
    'uUnit': [1, 0, 0], 'vUnit': [0, cos(TILT), sin(TILT)],
    'outwardNormal': [0, sin(TILT), -cos(TILT)],
    'widthUnits': 23.8, 'heightUnits': 11.9,
    'textureSize': [256, 128],
    'uvConvention': 'origin is low-X/lower-V; operator screen-right is -U from the opposite corner; texture v=0 is top edge',
    'backingElement': 'chart-parchment',
    'quadSeparationUnits': .005,
}


def _gear(shape, name, origin, pitch, teeth, texture, *, parent, axis='z', depth=.5):
    """Low-load straight teeth and open spokes; axes have separate journals."""
    pivot = shape.pivot(name, origin, parent=parent)
    if axis == 'y':
        shape.elements[-1] = replace(shape.elements[-1], rotation=Vec3(90, 0, 0))
    for i in range(12):
        angle = i * 30
        shape.box(f'{name}-rim-{i}', (-pitch * .24, pitch * .69, -depth / 2),
                  (pitch * .24, pitch * .88, depth / 2), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, angle), parent=pivot)
    for i in range(teeth):
        shape.box(f'{name}-tooth-{i}', (-pitch * .075, pitch * .84, -depth / 2),
                  (pitch * .075, pitch * 1.09, depth / 2), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, i * 360 / teeth), parent=pivot)
    for i in range(4):
        shape.box(f'{name}-spoke-{i}', (-pitch * .07, 0, -depth * .4),
                  (pitch * .07, pitch * .76, depth * .4), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, i * 90), parent=pivot)
    shape.box(f'{name}-hub', (-.27, -.27, -depth * .7), (.27, .27, depth * .7), texture=texture, parent=pivot)
    return pivot


def _ring(shape, name, origin, inner, outer, texture, *, parent, depth=.5):
    x, y, z = origin
    for side, lo, hi in (
        ('left', (x-outer,y-outer,z-depth/2), (x-inner,y+outer,z+depth/2)),
        ('right', (x+inner,y-outer,z-depth/2), (x+outer,y+outer,z+depth/2)),
        ('lower', (x-inner,y-outer,z-depth/2), (x+inner,y-inner,z+depth/2)),
        ('upper', (x-inner,y+inner,z-depth/2), (x+inner,y+outer,z+depth/2)),
    ):
        shape.box(f'{name}-{side}', lo, hi, texture=texture, parent=parent)


def _ref(shape, name):
    return ElementRef(shape.id, name)


def _remove(shape, names):
    removed = set(names)
    for element in shape.elements:
        if element.parent in removed:
            removed.add(element.name)
    shape.elements = [e for e in shape.elements if e.name not in removed]
    for name in removed:
        shape._refs.pop(name, None)


def candidate_shape(state='assembly'):
    if state not in STATES:
        raise ValueError('unknown cartography review state')
    shape = historical_shape()
    shape.id = 'cartography-drafting-block'
    shape.animations = []
    # Delete the old crest gear, opaque reversing cases and false screw flights.
    # Historical source and its 48-second survey remain untouched.
    _remove(shape, [e.name for e in shape.elements if e.name.startswith((
        'clockwork-', 'transmission-', 'temporal', 'lead-', 'screw-', 'drawer-',
        'register-drawer'))])
    desk = _ref(shape, 'drafting-plane')
    bridge, pen, nib = (_ref(shape, n) for n in ('plotting-bridge', 'pen-shuttle', 'pen-lift'))
    oak, brass, bronze, temporal = '#oak', '#brass', '#bronze', '#temporal'
    shape.texture('chart', 'game:item/lore/item-paper-blank', size=(32,32))
    # The map backing has no painted terrain. Its north face is 0.005 units
    # behind the future dynamic quad; everything uses one exact 2:1 rectangle.
    for i, e in enumerate(shape.elements):
        if e.name == 'chart-parchment':
            faces = OrderedDict((name, replace(face, uv=replace(face.uv, u0=6, v0=5, u1=24, v1=27))) for name, face in e.faces.items())
            shape.elements[i] = replace(e, from_=Vec3(-11.9,1,-.23), to=Vec3(11.9,12.9,-.11), faces=faces)
        elif e.name == 'plotting-bridge':
            # Every visible carriage part, including the lower pen guides,
            # parks above V=13.4; the live paper ends at V=12.9.
            shape.elements[i] = replace(e, from_=Vec3(0,BRIDGE_PARK_V,-1.7),
                                        to=Vec3(0,BRIDGE_PARK_V,-1.7),
                                        rotation_origin=Vec3(0,BRIDGE_PARK_V,-1.7))
        elif e.name.endswith(('-guide-bed','-guide')) and e.name.startswith(('left-','right-')):
            shape.elements[i] = replace(e, to=Vec3(e.to.x,15.6,e.to.z))

    # Oak forms the load path to both legs. Brass straps prevent splitting;
    # replaceable bronze journals carry sliding wear, not decorative metal.
    shape.box('underframe-bed', (4.4,6,4), (21.6,7.1,11.5), texture=oak)
    shape.box('underframe-left-mount', (4.4,7.1,4.4), (5.0,15.5,11.5), texture=oak)
    shape.box('underframe-right-mount', (20.6,7.1,4), (21.6,17.5,11.5), texture=oak)
    shape.box('underframe-right-tie', (18.3,12,7), (21.6,13,10), texture=oak)
    for x in (5.4,20.2):
        shape.box(f'underframe-mount-strap-{x}', (x-.12,8.2,4), (x+.28,9,11.5), texture=brass)
    # An inclined ladder carries all the shaft journals, bolted to the frame.
    for side,x in (('left',-11),('right',2.3)):
        shape.box(f'drive-ladder-{side}', (x,-3,7.4), (x+.7,6,8), texture=oak,parent=desk)
    for end,y in (('lower',-2.7),('upper',5.3)):
        shape.box(f'drive-ladder-{end}', (-11,y,7.4), (3,y+.7,8), texture=oak,parent=desk)
    shape.box('drive-ladder-journal-rail',(-11,1.0,7.35),(3,1.35,7.8),texture=oak,parent=desk)
    # The 16:8:16 train is all below the board, not hidden in a magic case.
    source = _gear(shape,'temporal-drive',(-8,1.75,6),2.4,16,temporal,parent=desk)
    pinion = _gear(shape,'brass-pinion',(-4.4,1.75,6),1.2,8,brass,parent=desk)
    output = _gear(shape,'oak-cam-wheel',(-.8,1.75,6),2.4,16,oak,parent=desk)
    for name,x,target in (('input',-8,source),('idler',-4.4,pinion),('cam',-.8,output)):
        shape.box(f'{name}-axle',(-.15,-.15,-1.6),(.15,.15,1.3),texture=bronze,parent=target)
        for end,z in (('front',5.0),('rear',7.1)):
            shape.box(f'{name}-{end}-journal-bracket',(x-.6,-.2 if end=='front' else 1.0,z-.3),(x+.6,1.35,z+.3),texture=oak,parent=desk)
            _ring(shape,f'{name}-{end}-journal',(x,1.75,z),.24,.55,bronze,parent=desk,depth=.55)
        # Continuous crossbars physically connect both journal stations.
        shape.box(f'{name}-front-bearing-stay',(x-.55,-.2,.9),(x+.55,.2,5.2),texture=oak,parent=desk)
    # Cam pins lie on separate axial lanes. Each runs in an open Scotch yoke;
    # its two straight guides remain continuous through the full travel.
    ycam = shape.pivot('y-eccentric',(-.8,1.75,4.4),parent=desk)
    shape.box('y-cam-arm',(-.2,-.2,-.16),(.2,.95,.16),texture=oak,parent=ycam)
    shape.box('y-cam-hub',(-.32,-.32,-.1),(.32,.32,.25),texture=bronze,parent=ycam)
    shape.box('y-cam-pin',(-.13,.62,-1),(.13,.88,.15),texture=bronze,parent=ycam)
    yyoke = shape.pivot('y-yoke',(-.8,2.5,3.6),parent=desk)
    for edge,y in (('lower',-.34),('upper',.2)):
        shape.box(f'y-yoke-{edge}',(-1.2,y,-.12),(1.2,y+.14,.12),texture=bronze,parent=yyoke)
    for edge,x in (('left',-1.2),('right',1.06)):
        shape.box(f'y-yoke-{edge}',(x,-.2,-.12),(x+.14,.2,.12),texture=bronze,parent=yyoke)
    shape.box('y-yoke-lower-link',(1.06,-4.25,-.12),(1.25,-.2,.12),texture=brass,parent=yyoke)
    shape.box('y-yoke-crosshead',(-14.85,-4.25,2.3),(1.25,-3.95,2.6),texture=oak,parent=yyoke)
    shape.box('y-crosshead-link',(1.06,-4.25,-.12),(1.25,-3.95,2.6),texture=bronze,parent=yyoke)
    # The crosshead travels through the gap behind the front legs and ahead
    # of the underframe mounts. Its side return steps toward the board so
    # the taller parking bay stays within the one-block-deep footprint.
    shape.box('y-side-lower-return',(-14.85,-4.25,-.5),(-14.55,-3.95,2.6),texture=bronze,parent=yyoke)
    shape.box('y-side-pushrod',(-14.85,-4.25,-.5),(-14.55,12.6,-.2),texture=oak,parent=yyoke)
    shape.box('y-side-front-return',(-14.85,12.2,-5.45),(-14.55,12.6,-.2),texture=brass,parent=yyoke)
    shape.box('y-bridge-attachment',(-15.65,-.2,-.12),(-14.2,.2,.22),texture=bronze,parent=bridge)
    for y in (.6,5.0):
        for edge,x in (('outer',-15.95),('inner',-15.1)):
            shape.box(f'y-pushrod-guide-{y}-{edge}',(x,y,3),(x+.16,y+.5,3.55),texture=bronze,parent=desk)
        shape.box(f'y-pushrod-guide-{y}-bracket',(-15.1,y,.9),(-14.94,y+.5,3.6),texture=brass,parent=desk)
        shape.box(f'y-pushrod-guide-{y}-cap',(-15.95,y,3.55),(-14.94,y+.5,3.7),texture=bronze,parent=desk)
    # A return spring and short cable lift the nib after each confirmation.
    for i in range(6):
        for side,x in (('left',-.42),('right',.32)):
            shape.box(f'nib-return-spring-{side}-{i}',(x,-1.05+i*.09,-.1),(x+.1,-1.01+i*.09,.02),texture=bronze,parent=pen)
    shape.box('nib-pressure-lever',(-.14,-.14,-1),(.14,.14,-.2),texture=brass,parent=nib)
    follower=shape.pivot('nib-cam-follower',(-15.5,0,-1.6),parent=bridge)
    shape.box('nib-pressure-cable',(0,.58,0),(9.55,.64,.05),texture=bronze,parent=follower)
    shape.box('nib-pressure-cable-return',(9.5,-1.15,0),(9.55,.64,.05),texture=bronze,parent=follower)
    shape.box('nib-follower-plunger',(-.18,-.2,-.1),(.18,.2,.7),texture=bronze,parent=follower)
    # Stationary guide cam presses a spring-return follower as the bridge
    # approaches the paper from its upper parking bay. The rise faces upward
    # so the reversed bridge stroke presses the follower toward the paper.
    shape.box('nib-cam-track',(-15.8,12.9,-2),(-15.2,14.6,-1.9),texture=oak,parent=desk)
    shape.box('nib-cam-rise',(-15.8,14.55-1.15/cos(radians(20)),-2.6),(-15.2,14.55,-2.5),texture=bronze,parent=desk,
              rotation_origin=(-15.5,14.55,-2.6),rotation=(-20,0,0))
    shape.box('nib-cam-board-bracket',(-15.8,12.6,-1.95),(-14.5,12.9,1),texture=brass,parent=desk)
    # Storage fills the right side while leaving the central transmission open.
    for y in (6.1,9.3,12.5):
        shape.box(f'storage-shelf-{y}',(22.2,y,5),(27.6,y+.55,12),texture=oak)
    for z in (5.0,11.4):
        shape.box(f'storage-side-{z}',(26.9,6.1,z),(27.6,13.05,z+.6),texture=oak)
    for i in range(2):
        y=6.65+i*3.2
        shape.box(f'marker-record-drawer-{i}',(22.45,y,5.25),(26.8,y+2.2,11.8),texture=oak)
        shape.box(f'marker-record-pull-{i}',(24.1,y+.7,4.95),(25.2,y+1.15,5.3),texture=brass)
    shape.box('blank-map-storage',(7,7.1,8.9),(18,8.1,11.2),texture='#chart',uv=(6,5,24,27))
    # A narrower left front leg leaves the moving crossheads a genuine lane.
    for i,e in enumerate(shape.elements):
        if e.name=='left-front-leg':
            shape.elements[i]=replace(e,from_=Vec3(1.0,1.2,.8),to=Vec3(2.4,16.5,2.2))
        elif e.name=='left-front-strap':
            shape.elements[i]=replace(e,from_=Vec3(.9,13.3,.7),to=Vec3(2.5,14,2.3))
        elif e.name=='front-apron':
            shape.elements[i]=replace(e,from_=Vec3(5.5,14.5,1.9),to=Vec3(27.6,16.3,2.5))

    for operation in OPERATIONS:
        keys=[]
        for frame in range(FRAMES):
            poses = work_pose(frame, operation)
            keys.append(Keyframe(frame, OrderedDict((name,OrderedDict(props)) for name,props in poses.items())))
        shape.animations.append(Animation(operation.title(),operation,FRAMES,tuple(keys),1,'Stop','Hold'))
    if state=='exposed-mechanism':
        # Remove obstructing structure, retaining journal brackets and every
        # moving part. This is a view state, never a runtime shape variant.
        hidden = {'drafting-board','chart-parchment','front-apron','rear-apron','blank-map-storage'}
        shape.elements=[e for e in shape.elements if e.name not in hidden and not e.name.startswith(('marker-record-','storage-','rear-diagonal'))]
    return shape


def work_pose(frame,operation='register'):
    """Authoritative presentation contract: 120 authored frames at 30 fps.

    The engine is parked from 0..8 and 111..119; one smoothly eased revolution
    happens only after a committed register/copy/release. The two cams drive
    bounded confirmation strokes, not map pan or zoom or arbitrary coordinates.
    """
    if operation not in OPERATIONS:
        raise ValueError('unknown waypoint action')
    t=max(0,min(1,(float(frame)-8)/103))
    phase=2*pi*(t*t*(3-2*t))
    y=BRIDGE_STROKE*.5*(1-cos(phase))
    # A stationary rise at the left guide displaces the captive nib follower.
    down=.42*max(0,min(1,(y-.35)/1.15))
    rotation=phase*180/pi
    return OrderedDict((
        ('temporal-drive',{'rotationZ':rotation,'rotShortestDistanceZ':False}),
        ('brass-pinion',{'rotationZ':-2*rotation,'rotShortestDistanceZ':False}),
        ('oak-cam-wheel',{'rotationZ':rotation,'rotShortestDistanceZ':False}),
        ('y-eccentric',{'rotationZ':rotation,'rotShortestDistanceZ':False}),
        ('y-yoke',{'offsetY':-y}),
        ('plotting-bridge',{'offsetY':-y}),('pen-shuttle',{'offsetX':0}),
        ('pen-lift',{'offsetZ':down}),
        ('nib-cam-follower',{'offsetZ':down}),
    ))


def runtime_shapes():
    """Return promotion-ready partitions without writing any runtime path.

    Static terrain never duplicates an animated face. A moving partition keeps
    its non-rendering desk ancestor so authored pivots stay in canonical model
    coordinates. The caller owns the explicit approved promotion decision.
    """
    inventory=candidate_shape()
    moving=set()
    targets=set(work_pose(0))
    by_name={e.name:e for e in inventory.elements}
    for element in inventory.elements:
        if element.name in targets or element.parent in moving:
            moving.add(element.name)
    ancestors=set()
    for name in moving:
        parent=by_name[name].parent
        while parent:
            ancestors.add(parent)
            parent=by_name[parent].parent
    result={}
    for kind in ('frame','mechanism','inventory'):
        shape=deepcopy(inventory)
        shape.id=f'cartography-table-{kind}'
        if kind=='frame':
            shape.elements=[e for e in shape.elements if e.name not in moving]
            shape.animations=[]
        elif kind=='mechanism':
            shape.elements=[e for e in shape.elements if e.name in moving|ancestors]
        shape._refs={e.name:ElementRef(shape.id,e.name) for e in shape.elements}
        result[kind]=shape
    return result
