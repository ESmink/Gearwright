"""Approved Worldspike frame and geared counterweight hoist.

The two ballast blocks and the striker are one guided falling carriage. Their
potential energy is visible; the temporal wheel is in the actual winding train.
The proposal's extraordinary scan impulse still belongs to temporal technology.
"""
from __future__ import annotations

import math
from dataclasses import replace

from gearwright_graphics.model import Shape, Vec3, animate
from graphics.models.parts.worldspike_frame import raw_skeleton

ANIMATION_CODE = 'wind-and-strike'
FPS = 30
FRAME_COUNT = 331
REVIEW_FRAMES = {'rest': 0, 'winding': 120, 'charged': 255,
                 'impact': 285, 'spent': 330}
LIFT = 18.0
DRUM_RADIUS = 3.35
BAND_TANGENT_Z = 31 - DRUM_RADIUS
CHAIN_LINKS = 28
DESIGN_NOTES = {
    'drive': 'The left input shaft and 8-tooth bronze pinion drive the 12-tooth temporal wheel, which drives the 24-tooth iron-toothed oak hoist wheel. The hoist axle winds two articulated bands at a 3.35-unit radius. All three gear axes are parallel, with pitch radii of 2, 3 and 6 units and centre distances of 5 and 9 units.',
    'loadPath': 'Two iron ballast blocks start with their soles on the ground. A crosshead ahead of the gear plane joins both blocks to the central striker. The carriage rises 18 model units (1.125 blocks) and falls as one unit onto the ground shoe. Bronze sliding shoes follow the vertical rails.',
    'support': 'The drum axle has two bronze journals in crown-hung iron stools and two axial collars. Temporal and input shafts each have two separate journals and retaining collars, carried by the rear tie and crown through iron cheeks. Fitting the hoist replaces the two low diagonal guide ties with forward dog-leg feet to clear the ballast lanes; the original Skeleton remains the unfitted reference. The holding ratchet shares the drum axle; its pawl has a supported cross pin and an outside release rod. The input pinion slides 2.4 units out of mesh before release so the blow does not backdrive the external power network.',
    'interface': 'The original front station stays accessible. Its witness pointer climbs during winding; the guarded release handle moves only after the charged hold. The front board reserves the stone readout and common-structure report. Two bronze cartridge handles and an exposed keyed temporal hub identify the service area.',
    'repair': 'After impact the carriage stays down and the input remains disengaged. A temporal hub shear key withdraws and two wheel segments splay visibly; the review then cuts to the unchanged Skeleton. No part scales away. Runtime destruction, fragments, shockwave and report generation are not implemented by this review.',
    'materials': 'Banded oak carries the broad frame and large wheel. Iron carries the ballast, impact faces, drum axle, lifting bands and concentrated brackets. Bronze provides replaceable bearings, guide shoes and the small input teeth. The cyan wheel is the actual consumable middle gear, not an applied badge.',
    'timing': '30 fps: wind 0–240 (8 seconds), charged hold 240–260, disconnect input 260–268, lift pawl 268–270, accelerated fall 270–285 (0.5 seconds), settle and expose the spent hub 285–300, spent hold to 330. This is review timing, not a gameplay torque or charge-duration decision.',
}


def skeleton_shape() -> Shape:
    """Keep the selected C geometry with engine-safe brace transforms."""
    shape = raw_skeleton()
    for index, brace in enumerate(tuple(shape.elements)):
        if not brace.name.startswith('lower-guide-anchor-'):
            continue
        origin = brace.rotation_origin
        turn = shape.pivot(f'{brace.name}-turn', origin.values())
        # The preview composed these as Rz @ Rx. A one-axis parent keeps
        # that same result in the SDK, which orders combined static axes
        # differently.
        shape.elements[-1] = replace(shape.elements[-1], rotation=Vec3(0, 0, brace.rotation.z))
        shape.elements[index] = replace(
            brace,
            from_=Vec3(*(value - base for value, base in zip(brace.from_.values(), origin.values()))),
            to=Vec3(*(value - base for value, base in zip(brace.to.values(), origin.values()))),
            rotation_origin=Vec3(0, 0, 0),
            rotation=Vec3(brace.rotation.x, 0, 0),
            parent=turn.name,
        )
    return shape


def motion(frame: float) -> dict[str, float]:
    f = min(max(float(frame), 0), FRAME_COUNT - 1)
    lift = LIFT * min(f / 240, 1)
    if f > 270:
        lift = LIFT * (1 - min((f - 270) / 15, 1) ** 2)
    disengage = min(max((f - 260) / 8, 0), 1)
    release = min(max((f - 268) / 2, 0), 1)
    spent = min(max((f - 285) / 15, 0), 1)
    angle = math.degrees(lift / DRUM_RADIUS)
    return {'lift': lift, 'drum': angle, 'temporal': -2 * angle,
            'input': 3 * math.degrees(LIFT * min(f / 240, 1) / DRUM_RADIUS),
            'disengage': disengage, 'release': release, 'spent': spent}


def band_pose(lift: float, distance: float) -> tuple[float, float, float]:
    """Band arc-length coordinate from the weight lug, including drum wrap.

    Each rigid link has its own pivot; none stretches or loses an anchor.
    The top endpoint travels with the drum, the bottom with the carriage.
    """
    travel = lift + distance
    if travel <= 28:
        return 8 + travel, BAND_TANGENT_Z, 0.0
    a = (travel - 28) / DRUM_RADIUS
    return 36 + DRUM_RADIUS * math.sin(a), 31 - DRUM_RADIUS * math.cos(a), math.degrees(a)


def mechanism_audit() -> dict:
    errors = []
    for frame in range(FRAME_COUNT):
        p = motion(frame)
        y, z, _ = band_pose(p['lift'], 0)
        if abs(y - (8 + p['lift'])) > 1e-9 or z != BAND_TANGENT_Z:
            errors.append(f'lower anchor at {frame}')
        y, z, angle = band_pose(p['lift'], 28)
        a = math.radians(p['drum'])
        if abs(y - (36 + DRUM_RADIUS * math.sin(a))) > 1e-9 or abs(z - (31 - DRUM_RADIUS * math.cos(a))) > 1e-9:
            errors.append(f'drum anchor at {frame}')
        if abs(6*p['drum'] + 3*p['temporal']) > 1e-8:
            errors.append(f'gear ratio at {frame}')
    return {'passed': not errors, 'errors': errors,
            'scope': 'Analytic anchors, pitch ratios, rest/strike contacts and travel; not a complete collision audit.',
            'liftUnits': LIFT, 'restWeightSoleY': 0, 'impactStrikerSoleY': 4,
            'shoeTopY': 4, 'drumCenters': [[13,36,31],[35,36,31]],
            'bandBottomRest': [[13,8,BAND_TANGENT_Z],[35,8,BAND_TANGENT_Z]],
            'bandLinkPitch': 1, 'bandLength': 28, 'maximumWrapRadians': LIFT/DRUM_RADIUS,
            'gearPitchRadii': [2,3,6], 'gearToothCounts': [8,12,24]}


def clearance_audit(step=1.0) -> dict:
    """Focused moving carriage and sliding pinion sweep against fixed structure."""
    import numpy as np
    from gearwright_graphics.compiler import compile_shape
    from graphics.review.cartography_astra import posed_boxes, penetration
    shape = temporal_shape()
    targets = {e.name for e in shape.elements if e.parent in
               ('weighted-striker-carriage', 'sliding-input-pinion')}
    compiled = compile_shape(shape)
    collisions = {}
    for frame in np.arange(0, FRAME_COUNT-1+step/2, step):
        boxes = posed_boxes(compiled,float(frame),ANIMATION_CODE)
        fixed = [b for b in boxes if not b[1]]
        lows = np.asarray([b[5] for b in fixed])
        highs = np.asarray([b[6] for b in fixed])
        for box in boxes:
            if box[0] not in targets:
                continue
            for i in np.where(np.all(np.minimum(highs,box[6])-np.maximum(lows,box[5])>1e-8,axis=1))[0]:
                other = fixed[i]
                depth = penetration(box,other)
                if depth > 1e-6:
                    key = (box[0],other[0])
                    previous = collisions.get(key)
                    if previous is None or depth > previous['depthUnits']:
                        collisions[key] = {'moving':box[0],'fixed':other[0],
                                           'frame':float(frame),'depthUnits':round(depth,6)}
    return {'scope':'Carriage and sliding input pinion versus fixed rendered cuboids; other gear meshes and loaded joints are outside this focused sweep.',
            'stepFrames':step,'collisions':list(collisions.values()),'passed':not collisions}


def temporal_shape() -> Shape:
    s = skeleton_shape()
    s.id = 'c-worldspike-temporal-hoist'
    # The fitted hoist exchanges the low diagonal ties for forward dog-leg feet,
    # freeing the ballast lanes. The unfitted, selected skeleton remains intact.
    s.elements = [e for e in s.elements if e.name != 'thrust-crown' and not e.name.startswith('lower-guide-anchor-')]
    # The upper guide clears the entire crosshead sweep while still guiding the striker.
    rise = Vec3(0, 2, 0)
    s.elements = [replace(e, from_=e.from_ + rise, to=e.to + rise)
                  if e.name.startswith('plunger-guide-') and e.from_.y == 28 else e for e in s.elements]
    pivot_origins = {}
    # Existing refs belong to the baseline id; only new refs and the two updated
    # station refs are animation targets in the selected study.
    def box(name, a, b, material='iron', **kw):
        parent = kw.get('parent')
        if parent is not None:
            origin = pivot_origins[parent.name]
            a = tuple(a[i]-origin[i] for i in range(3))
            b = tuple(b[i]-origin[i] for i in range(3))
            if 'rotation_origin' in kw:
                kw['rotation_origin'] = tuple(kw['rotation_origin'][i]-origin[i] for i in range(3))
        return s.box(name, a, b, texture='#'+material, **kw)
    def pivot(name, xyz, parent=None):
        pivot_origins[name] = xyz
        local = xyz if parent is None else tuple(xyz[i]-pivot_origins[parent.name][i] for i in range(3))
        return s.pivot(name, local, parent=parent)
    def axle(name, x0, x1, y, z, radius=.65, parent=None):
        return box(name, (x0,y-radius,z-radius),(x1,y+radius,z+radius), parent=parent)

    def journal(name, x0, x1, y, z, outer, bore):
        # The square bore clears every angle of the rotating square shaft.
        for suffix, y0, y1, z0, z1 in (
            ('lower', -outer, -bore, -outer, outer), ('upper', bore, outer, -outer, outer),
            ('front', -bore, bore, -outer, -bore), ('rear', -bore, bore, bore, outer),
        ):
            box(f'{name}-{suffix}', (x0,y+y0,z+z0), (x1,y+y1,z+z1), 'bronze')

    def disc(name, x0, x1, y, z, radius, material, parent):
        # Disjoint strips keep the faceted drum and flanges free of coplanar faces.
        row = (radius - .035) / 5.5
        for i in range(-5, 6):
            y0, y1 = (i-.5)*row, (i+.5)*row
            edge = max(abs(y0), abs(y1))
            half = math.sqrt(radius*radius - edge*edge)
            box(f'{name}-{i+5}', (x0,y+y0,z-half), (x1,y+y1,z+half), material, parent=parent)

    def wheel(name, xyz, radius, teeth, material, phase=0):
        x,y,z = xyz
        p = pivot(name, xyz)
        sectors = ([pivot('temporal-fracture-sector-'+str(i), xyz, parent=p)
                    for i in range(2)] if material == 'temporal' else [])
        for i in range(teeth):
            a = i*360/teeth + phase
            width = 2*(radius-.65)*math.tan(math.pi/teeth)
            part = sectors[0] if sectors and i < 3 else sectors[1] if sectors and 6 <= i < 9 else p
            rim_depth = .55 if i % 2 == 0 else .51
            box(f'{name}-rim-{i}',(x-rim_depth,y+radius-1.15,z-width/2),
                (x+rim_depth,y+radius-.42,z+width/2), material,
                parent=part,rotation_origin=xyz,rotation=(a,0,0))
            box(f'{name}-tooth-{i}',(x-.7,y+radius-.45,z-.29),
                (x+.7,y+radius+.32,z+.29), 'iron' if material=='oak' else material,
                parent=part,rotation_origin=xyz,rotation=(a,0,0))
        for i in range(8):
            box(f'{name}-spoke-{i}',(x-.45,y+.76,z-.28),
                (x+.45,y+radius-.72,z+.28),material,parent=p,
                rotation_origin=xyz,rotation=(i*45+phase,0,0))
        axle(name+'-hub',x-1,x+1,y,z,.9,p)
        return p

    # Rear beam remains continuous. Two notches open above the wheel and pawl.
    box('thrust-crown-rear',(10,41,36.8),(38,47,39),'oak')
    for i,(start,end) in enumerate(((10,19.9),(22.1,25.85),(28.15,38))):
        box(f'thrust-crown-front-{i}',(start,41,30),(end,47,36.8),'oak')

    box('hoist-forward-guide-foot',(7,4,14),(41,6,16),'oak')
    for x in (18,30):
        box(f'hoist-guide-foot-leg-{x}',(x-1,4.1,16),(x+1,5.9,25))
    for x in (8,40):
        box(f'hoist-guide-foot-seat-{x}',(x-2,3,13.88),(x+2,4,16.12),'oak')

    # Crown-hung bearings put the winding reaction into the selected raked frame.
    for x in (17.5,30.5):
        box(f'hoist-hanger-{x}',(x-.8,35,32.52),(x+.8,42,36.65))
        journal(f'hoist-bronze-journal-{x}', x-1, x+1, 36, 31, 1.52, 1.02)
    drum = pivot('hoist-axle', (24,36,31))
    axle('hoist-through-shaft',10,38,36,31,.7,drum)
    for x in (15.8,32.2):
        axle(f'hoist-retaining-collar-{x}',x-.35,x+.35,36,31,1.2,drum)
    for x in (13,35):
        # Between authored drop frames each link follows a short chord of the wrap.
        disc(f'drum-{x}-barrel',x-1.45,x+1.45,36,31,DRUM_RADIUS-.38,'oak',drum)
        for side in (-1,1):
            disc(f'drum-{x}-flange-{side}',x+side*1.65-.2,x+side*1.65+.2,36,31,DRUM_RADIUS+.28,'iron',drum)
        box(f'drum-{x}-band-end-key',(x-.45,35.77,BAND_TANGENT_Z+.22),
            (x+.45,36.23,BAND_TANGENT_Z+.64),parent=drum)
    hoist = wheel('hoist-wheel',(21,36,31),6,24,'oak')
    temporal = wheel('working-temporal-gear',(21,27,31),3,12,'temporal',15)
    input_gear = wheel('sliding-input-pinion',(21,22,31),2,8,'bronze')
    input_shaft = pivot('input-shaft',(12,22,31))
    axle('power-input-shaft',0,26.4,22,31,.6,input_shaft)
    # Paired journals straddle each gear plane. Their feet attach to the rear tie.
    for label,y in (('temporal',27),('input',22)):
        for x in ((18.8,23.3) if label == 'temporal' else (15.4,25.4)):
            box(f'{label}-support-cheek-{x}',(x-.55,19,33.94),(x+.55,y+1.3,35.3))
            box(f'{label}-journal-arm-{x}',(x-.65,y-.8,32.25),(x+.65,y+.8,34.1))
            journal(f'{label}-journal-{x}',x-.7,x+.7,y,31,1.25,.9 if label == 'input' else .8)
        for x in ((17.7,24.4) if label == 'temporal' else (6.5,26.3)):
            axle(f'{label}-retainer-{x}',x-.25,x+.25,y,31,1,temporal if label == 'temporal' else input_shaft)
    axle('temporal-cross-pin',17.2,25,27,31,.55,temporal)
    box('temporal-service-handle-left',(18,30.5,34.5),(19,33,35.5),'bronze')
    box('temporal-service-handle-right',(24,30.5,34.5),(25,33,35.5),'bronze')
    box('input-outboard-stool',(3,13,30),(6,20.75,34),'oak')
    journal('input-outboard-bearing',3,6,22,31,1.25,.9)
    box('input-stool-backtie',(3.1,16,34),(6,18,37),'oak')

    carriage = pivot('weighted-striker-carriage',(24,8,28))
    for side,x in (('left',13),('right',35)):
        box(side+'-grounded-counterweight',(x-3,0,25),(x+3,8,29.55),parent=carriage)
        for y in (1,6):
            box(f'{side}-weight-band-{y}',(x-3.12,y,24.85),(x+3.12,y+.65,29.7),'bronze',parent=carriage)
        box(side+'-lifting-lug',(x-.8,7.5,BAND_TANGENT_Z-.5),
            (x+.8,8.02,BAND_TANGENT_Z+.5),parent=carriage)
        box(side+'-crosshead-foot',(x-.72,8,25.55),(x+.72,10.1,26.95),parent=carriage)
        box(side+'-crosshead-arm',(x-.72,10.1,23.05),(x+.72,11.35,26.95),parent=carriage)
        for i in range(CHAIN_LINKS):
            cy=8+i+.5
            link=pivot(f'{side}-band-link-{i}',(x,cy,BAND_TANGENT_Z))
            box(f'{side}-band-plate-{i}',(x-.32,cy-.39,BAND_TANGENT_Z-.12),
                (x+.32,cy+.39,BAND_TANGENT_Z+.12),parent=link)
            axle(f'{side}-band-hinge-{i}',x-.43,x+.43,cy-.5,BAND_TANGENT_Z,.16,link)
    box('ballast-crosshead',(12.28,10.1,21.55),(22,11.35,23.05),parent=carriage)
    box('ballast-crosshead-right',(26,10.1,21.55),(35.72,11.35,23.05),parent=carriage)
    box('central-striker',(22,5.2,22),(26,27,26),parent=carriage)
    box('replaceable-strike-face',(21,4,21.5),(27,5.2,26.5),'bronze',parent=carriage)
    for x in (18,30):
        box(f'carrier-guide-shoe-{x}',(x-1.2,11,27),(x+1.2,14,29),'bronze',parent=carriage)
        for dx in ((-1.2,) if x == 18 else (1.0,)):
            inset = -.03 if dx < 0 else .03
            box(f'carrier-guide-return-{x}-{dx}',(x+dx+inset,11.1,25),(x+dx+.2+inset,13.9,27.16),'bronze',parent=carriage)
        x0,x1 = (16,16.8) if x == 18 else (31.2,32)
        box(f'carrier-guide-riser-{x}',(x0,10.45,23.05),(x1,12.55,28.45),parent=carriage)
    # Ratchet, working pawl, pin bearings and mechanical trip line.
    ratchet=wheel('holding-ratchet',(27,36,31),4,16,'iron')
    for x in (25.7,28.3):
        box(f'pawl-bearing-cheek-{x}',(x-.4,39.5,34),(x+.4,43,36.5))
    axle('pawl-cross-pin',25,29,40.5,35,.45)
    pawl=pivot('holding-pawl',(27,40.5,35))
    box('pawl-arm',(26.5,40.35,30.7),(27.5,41.1,35.5),parent=pawl)
    box('pawl-loaded-toe',(26.21,40.33,30.6),(27.79,41.18,31.6),'bronze',parent=pawl)
    box('pawl-release-tail',(26.7,40,34.5),(27.7,41,36.98),parent=pawl)
    box('release-link-vertical',(43.4,18.2,41.55),(43.8,40.95,41.95))
    box('release-link-underframe',(17,17.8,5),(43.8,18.2,5.4))
    box('release-link-rearward',(43.4,17.8,5.4),(43.8,18.2,41.95))
    box('release-link-crown',(27.35,40.55,41.55),(43.4,40.95,41.95))
    box('release-link-crown-elbow',(27.35,40.55,36.98),(27.66,40.95,41.55))
    box('release-link-front',(16.8,17.8,2.98),(17.2,18.2,5))
    fork=pivot('input-disconnect-fork',(20,22,31))
    box('selector-fork-upper',(19.5,23,30),(20,24,33),parent=fork)
    box('selector-fork-lower',(19.5,20,30),(20,21,33),parent=fork)
    box('selector-fork-back',(19.5,20,33),(20,24,33.7),parent=fork)
    axle('input-sliding-selector-collar',19.9,20.2,22,31,1.1,input_gear)
    box('selector-rail',(15,22.7,33.7),(24,23.2,34.15))
    shear=pivot('spent-temporal-shear-key',(21,27,31),parent=temporal)
    axle('keyed-temporal-lock',20.4,21.4,27,29.26,.26,shear)
    # Drive the existing front witness and handle without changing the skeleton.
    from gearwright_graphics.model import ElementRef
    witness=ElementRef(s.id,'witness-pointer')
    handle=ElementRef(s.id,'release-handle')
    animation=animate(s,'Wind, hold, strike and spent',ANIMATION_CODE,FRAME_COUNT,
                      version=1,on_activity_stopped='Stop',on_animation_end='Hold')
    for frame in range(FRAME_COUNT):
        p=motion(frame)
        animation.keyframe(frame,carriage,offsetY=p['lift'])
        for target,value in ((drum,p['drum']),(hoist,p['drum']),
                             (temporal,p['temporal']),(ratchet,p['drum']),
                             (input_shaft,p['input'])):
            animation.keyframe(frame,target,rotationX=value,rotShortestDistanceX=False)
        animation.keyframe(frame,input_gear,rotationX=p['input'],rotShortestDistanceX=False,
                           offsetX=2.4*p['disengage'])
        animation.keyframe(frame,fork,offsetX=2.4*p['disengage'])
        bob=3*math.sin(math.radians(p['drum']*8))**2 if frame<240 else 0
        animation.keyframe(frame,pawl,rotationX=bob+32*p['release'])
        animation.keyframe(frame,shear,offsetX=2.2*p['spent'])
        for i,sign in ((0,-1),(1,1)):
            animation.keyframe(frame,s.ref('temporal-fracture-sector-'+str(i)),
                               offsetX=sign*.63*p['spent'],offsetY=-.7*p['spent'],rotationX=sign*7*p['spent'])
        animation.keyframe(frame,witness,offsetY=5*p['lift']/LIFT)
        animation.keyframe(frame,handle,offsetY=-1.5*p['release'])
        for side,x in (('left',13),('right',35)):
            for i in range(CHAIN_LINKS):
                y,z,angle=band_pose(p['lift'],i+.5)
                animation.keyframe(frame,s.ref(f'{side}-band-link-{i}'),
                                   offsetY=y-(8+i+.5),offsetZ=z-BAND_TANGENT_Z,
                                   rotationX=angle,rotShortestDistanceX=False)
    s.add_animation(animation.build())
    return s


if __name__ == '__main__':
    import json
    import sys
    from gearwright_graphics.compiler import compile_shape
    document = compile_shape(temporal_shape())
    audit = mechanism_audit()
    if not audit['passed']:
        raise RuntimeError(audit['errors'])
    print(json.dumps({'shape': 'c-worldspike-temporal-hoist',
                      'rootElements': len(document['elements']),
                      'frames': FRAME_COUNT, 'mechanismAudit': audit}, indent=2))
    if '--clearance' in sys.argv:
        print(json.dumps(clearance_audit(), indent=2))
