"""Approved D: three direct temporal drives, helical stamp cam and braced frame."""
from __future__ import annotations
from collections import OrderedDict
from dataclasses import dataclass, replace
from functools import lru_cache
from math import atan2, ceil, cos, degrees, hypot, pi, radians, sin
from types import FunctionType
import numpy as np
from graphics.models.parts import cartography_arm as arm, cartography_gearbox as gears
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.model import ElementRef, Keyframe, Vec3

CENTRES = {'a': -7., 'b': -2.3, 'z': 2.4}
ROW_Y, OUTPUT_GEAR_Z, SPEED = 2., 8., 4.
CAM_STEPS, STAMP_FRAMES, GEAR_Z, CAM_ALLOWANCE = 64, 5, 11.6, .002


def remove_parts(d, names):
    names = set(names)
    for e in d.shape.elements:
        if e.parent in names:
            names.add(e.name)
    d.shape.elements = [e for e in d.shape.elements if e.name not in names]
    d.shape._refs = {e.name: ElementRef(d.shape.id, e.name) for e in d.shape.elements}
    d.contacts = {p: c for p, c in d.contacts.items() if not set(p) & names}
    return names


def temporal_wheel(d, name, parent, radius):
    """Same inspected temporal material and cast silhouette as the accepted wheel."""
    for i in range(8):
        n = f'{name}-rim-{i}'
        d.box(n, (-radius*.38, radius*.74, -.19), (radius*.38, radius*.94, .19),
              d.temporal, parent=parent, rotation_origin=(0, 0, 0), rotation=(0, 0, i*45))
        d.join(n, f'{name}-rim-{(i+1)%8}', 'Adjacent cast rim sectors of this temporal wheel', .26)
    for i in range(12):
        n = f'{name}-tooth-{i}'
        d.box(n, (-.14, radius*.87, -.16), (.14, radius*1.12, .16), d.temporal,
              parent=parent, rotation_origin=(0, 0, 0), rotation=(0, 0, i*30))
        for j in range(8):
            if abs((i*30-j*45+180)%360-180) <= 30:
                d.join(n, f'{name}-rim-{j}', 'Cast temporal tooth seated in its adjacent rim sector', .26)
    d.box(f'{name}-hub', (-.4, -.4, -.26), (.4, .4, .26), d.temporal, parent=parent)
    for i in range(4):
        n = f'{name}-spoke-{i}'
        d.box(n, (-.13, .35, -.13), (.13, radius*.84, .13), d.temporal,
              parent=parent, rotation_origin=(0, 0, 0), rotation=(0, 0, i*90))
        d.join(n, f'{name}-hub', 'Cast spoke tenon in its own temporal hub', .06)
        d.join(n, f'{name}-rim-{i*2}', 'Cast spoke tenon in its own temporal rim', .22)


def ring(name): return [f'{name}-{i}' for i in range(8)]


def ease(t): return t*t*t*(10+t*(-15+6*t))


def keyed(d, name, fixed, output, start, end, *, shaft_start=None):
    d.box(f'{name}-shaft', (-.12, -.12, start if shaft_start is None else shaft_start), (.12, .12, end), d.bronze, parent=output)
    for label, z in (('front', start+.15), ('rear', end-.8)):
        d.square_tube(f'{name}-bearing-{label}', .21, .4, z, z+.3, parent=fixed)
        d.annulus(f'{name}-journal-{label}', .12, .19, z, z+.3, parent=output)
        d.interface([f'{name}-shaft'], ring(f'{name}-journal-{label}'), 'Round journal keyed to the retained square shaft', .06)
        for side, zz in (('near', z-.05), ('far', z+.3)):
            d.annulus(f'{name}-thrust-{label}-{side}', .12, .30, zz, zz+.05, parent=output)
            d.interface([f'{name}-shaft'], ring(f'{name}-thrust-{label}-{side}'), 'Axial collar on its own retained shaft', .06)


def belt_contacts(d, name, a, b):
    for end, pulley in (('start', a), ('end', b)):
        d.interface(ring(pulley), [f'{name}-{end}-bend-{i}' for i in range(8)], 'Own leather belt against its pulley facets', .014)
        d.interface(ring(pulley), [f'{name}-stitch'], 'Its seam follows the same pulley surface', .014)


def make_outputs(d):
    bed = d.pivot('m-bed', (0, 0, 0), parent=d.desk)
    d.box('m-bearing-crossbeam', (-10.6, .95, 7.0), (4.9, 1.35, 7.4), parent=bed)
    for i, (axis, x) in enumerate(CENTRES.items()):
        fixed = d.pivot(f'm-{axis}-fixed', (x, ROW_Y, 0), parent=d.desk)
        output = d.pivot(f'm-{axis}-output', (0, 0, 0), parent=fixed)
        level = 1.9+i*.9
        keyed(d, f'm-{axis}', fixed, output, level+.15, 8.25, shaft_start=level-.2)
        wheel = d.pivot(f'm-{axis}-gear', (0, 0, OUTPUT_GEAR_Z), parent=output)
        gears.gear(d, f'm-{axis}', 24, 2.2, wheel, wood=True, phase=7.5)
        d.annulus(f'm-{axis}-key-hub', .12, .32, 7.8, 8.2, parent=output)
        d.interface([f'm-{axis}-shaft'], ring(f'm-{axis}-key-hub'), 'Wooden end wheel keyed to its rod through a bronze hub', .06)
        d.interface(ring(f'm-{axis}-key-hub'), ring(f'm-{axis}-hub'), 'Bronze keyed insert in its wooden end-wheel hub', .05)
        d.annulus(f'm-{axis}-belt-wheel', .12, .65, level-.1, level+.1, parent=output)
        d.interface([f'm-{axis}-shaft'], ring(f'm-{axis}-belt-wheel'), 'Upper-feed pulley keyed to its own rod', .06)
        for side, xx in (('left', -1.1), ('right', .9)):
            d.box(f'm-{axis}-{side}-cheek', (xx, -.2, level+.3), (xx+.2, .2, 7.75), parent=fixed)
            d.box(f'm-{axis}-{side}-foot', (xx, -1.05, 7.), (xx+.2, -.2, 7.4), parent=fixed)
            d.join(f'm-{axis}-{side}-foot', 'm-bearing-crossbeam', 'Cartridge foot seated in the common oak crossbeam', .4)
            for label, z in (('front', level+.3), ('rear', 7.45)):
                d.box(f'm-{axis}-{label}-{side}-bridge', ((xx if side == 'left' else .4), -.2, z), ((-.4 if side == 'left' else xx+.2), .2, z+.3), parent=fixed)
                d.join(f'm-{axis}-{label}-{side}-bridge', f'm-{axis}-{side}-cheek', 'Journal bridge lapped into its own support cheek', .4)
        length = hypot(x, arm.SHOULDER[1]-ROW_Y)
        angle = degrees(atan2(arm.SHOULDER[1]-ROW_Y, -x))
        base = d.pivot(f'{axis}-power-belt-base', (x, ROW_Y, 0), (0, 0, angle), parent=d.desk)
        d.belt(f'{axis}-power-belt', length, .704, level, parent=base)
        belt_contacts(d, f'{axis}-power-belt', f'm-{axis}-belt-wheel', f'{axis}-input-wheel')
        if axis in ('a', 'b'):
            d.annulus(f'm-{axis}-shared-wheel', .12, .65, 4.8, 5., parent=output)
            d.interface([f'm-{axis}-shaft'], ring(f'm-{axis}-shared-wheel'), 'Shared folded-swing feed keyed to its input rod', .06)
    shared = d.pivot('m-shared-belt-base', (CENTRES['a'], ROW_Y, 0), parent=d.desk)
    d.belt('m-shared-belt', CENTRES['b']-CENTRES['a'], .704, 4.9, parent=shared)
    belt_contacts(d, 'm-shared-belt', 'm-a-shared-wheel', 'm-b-shared-wheel')


def cam_height(theta):
    phase = (theta+135)%180-135
    return min(.65, max(-.2, -phase*.6/90))


@lru_cache(maxsize=1)
def cam_facets():
    result = []
    for i in range(CAM_STEPS):
        theta = i*360/CAM_STEPS
        slope = (cam_height(theta+.001)-cam_height(theta-.001))/.002
        tilt = degrees(atan2(slope*180/pi, .4))
        # The reset edges lie outside the working quarter-turn. Keep their
        # faces level rather than creating an extreme tangent across the reset.
        if abs(slope) > .01: tilt = 0.
        result.append((theta, cam_height(theta), tilt))
    return tuple(result)




_solve = FunctionType(arm.cam_lift.__wrapped__.__code__,
    {**arm.cam_lift.__wrapped__.__globals__, 'cam_facets': cam_facets}, 'helical_contact')

@lru_cache(maxsize=4096)
def cam_lift(angle): return _solve(angle)-_solve(0.)


@dataclass(frozen=True)
class Phase:
    label: str
    frames: int
    old_start: int
    old_end: int
    axes: tuple
    delta: float


@lru_cache(maxsize=16)
def timeline(u, v):
    result = []; old = 0
    for segment in arm.sequence(u, v):
        if segment.delta:
            frames = STAMP_FRAMES if segment.drive == ('z',) else ceil(segment.frames/SPEED)
        else:
            frames = 2 if segment.label == 'supported contact dwell' else 1
        result.append(Phase(segment.label, max(1, frames), old, old+segment.frames, segment.drive, segment.delta))
        old += segment.frames
    return tuple(result)


def duration(u, v): return sum(p.frames for p in timeline(u, v))


def state_at(frame, u, v):
    elapsed = 0
    for phase in timeline(u, v):
        t = min(1., max(0., (frame-elapsed)/phase.frames))
        if frame <= elapsed+phase.frames:
            old = phase.old_start+(phase.old_end-phase.old_start)*t
            state = arm.drive_state(old, u, v)
            z = state['z']
            if phase.delta and phase.axes == ('z',):
                z = 90*ease(t if phase.delta > 0 else 1-t)
            return {**state, 'old': old, 'z': z, 'lift': .6*z/90, 'phase': phase.label}
        elapsed += phase.frames
    old = timeline(u, v)[-1].old_end
    return {**arm.drive_state(old, u, v), 'old': old, 'z': 0., 'lift': 0., 'phase': 'parked'}


def make_direct_sources(d):
    make_outputs(d)
    remove = {'m-shared-belt-base'}
    for axis in CENTRES:
        remove.add(f'm-{axis}-gear')
        remove.update(e.name for e in d.shape.elements if e.name.startswith((f'm-{axis}-key-hub-', f'm-{axis}-shared-wheel-')))
    remove_parts(d, remove)
    for i, e in enumerate(d.shape.elements):
        if e.name == 'm-bearing-crossbeam':
            delta = Vec3(0, 0, 3.5)
            d.shape.elements[i] = replace(e, from_=e.from_+delta+Vec3(0, -2.95, 0), to=e.to+delta+Vec3(0, -2.95, 0))
        if any(e.name.startswith(f'm-{axis}-{side}-foot') for axis in CENTRES for side in ('left', 'right')):
            d.shape.elements[i] = replace(e, from_=Vec3(e.from_.x, -4., e.from_.z+3.5), to=e.to+Vec3(0, 0, 3.5))
        for axis in CENTRES:
            if e.name == f'm-{axis}-shaft':
                d.shape.elements[i] = replace(e, to=Vec3(e.to.x, e.to.y, 11.95))
            if e.name in (f'm-{axis}-left-cheek', f'm-{axis}-right-cheek'):
                d.shape.elements[i] = replace(e, to=Vec3(e.to.x, e.to.y, 11.25))
            if e.name.startswith((f'm-{axis}-bearing-rear-', f'm-{axis}-journal-rear-', f'm-{axis}-thrust-rear-', f'm-{axis}-rear-')):
                delta = Vec3(0, 0, 3.5)
                d.shape.elements[i] = replace(e, from_=e.from_+delta, to=e.to+delta,
                    rotation_origin=e.rotation_origin+delta if e.rotation_origin else None)
    for axis in CENTRES:
        output = ElementRef(d.shape.id, f'm-{axis}-output')
        wheel = d.pivot(f'd-{axis}-temporal-axis', (0, 0, GEAR_Z), parent=output)
        temporal_wheel(d, f'd-{axis}-temporal', wheel, 1.65)
        d.join(f'd-{axis}-temporal-hub', f'm-{axis}-shaft', 'Independent temporal source keyed directly to its retained rod', .53)
        for label, z in (('front', 11.3), ('rear', 11.86)):
            d.annulus(f'd-{axis}-wheel-retainer-{label}', .12, .38, z, z+.04, parent=output)
            d.interface([f'm-{axis}-shaft'], ring(f'd-{axis}-wheel-retainer-{label}'), 'Own temporal hub retained axially on its keyed shaft', .06)
    for side, x in (('left', 5.5), ('right', 20.4)):
        d.box(f'd-{side}-bed-post', (x, 3., 6.), (x+.5, 6.75, 6.6))
        d.join(f'd-{side}-bed-post', 'm-bearing-crossbeam', 'Common inclined bearing bed seated on its vertical oak post', .55)
    d.box('d-bed-stretcher', (6., 4., 6.), (20.4, 4.4, 6.6))


def make_pulse_cam(d):
    remove_parts(d, {e.name for e in d.shape.elements if e.name.startswith('cam-sector-')})
    shift = _solve(0.)
    for i, e in enumerate(d.shape.elements):
        if e.name.startswith('cam-follower-') and '-pad-' in e.name:
            delta = Vec3(0, 0, shift)
            d.shape.elements[i] = replace(e, from_=e.from_+delta, to=e.to+delta,
                rotation_origin=e.rotation_origin+delta if e.rotation_origin else None)
        if e.name == 'lift-carrier-cap':
            d.shape.elements[i] = replace(e, from_=e.from_+Vec3(0, 0, -.2), to=Vec3(e.to.x, 1.18, e.to.z-.2))
        if e.name in ('lift-carrier-left-post', 'lift-carrier-right-post', 'cam-follower-left-stem', 'cam-follower-right-stem'):
            d.shape.elements[i] = replace(e, from_=Vec3(e.from_.x, e.from_.y, -5.05))
    parent = ElementRef(d.shape.id, 'z-fixed-output')
    for i, (theta, h, tilt) in enumerate(cam_facets()):
        p = d.pivot(f'pulse-cam-sector-{i}', (0, 0, 0), (0, 0, theta), parent=parent)
        width = .055/cos(radians(tilt))
        d.box(f'pulse-cam-rise-{i}', (.27, -width, -4.2+h), (.53, width, -4.1+h), d.bronze,
            parent=p, rotation_origin=(.4, 0, -4.2+h), rotation=(tilt, 0, 0))
        d.box(f'pulse-cam-rib-{i}', (.30, -.045, -4.1+h), (.50, .045, -3.4), parent=p)
        d.interface([f'pulse-cam-rise-{i}', f'pulse-cam-rib-{i}'], ring('lift-cam-web'), 'Own helical track and rib roots seated in the retained cam web', .16)
        for j in range(CAM_STEPS):
            sep = min(abs(i-j), CAM_STEPS-abs(i-j))
            if sep <= 6:
                if i != j: d.join(f'pulse-cam-rise-{i}', f'pulse-cam-rise-{j}', 'Adjacent faces of the continuous helical wear track', .2)
                d.join(f'pulse-cam-rise-{i}', f'pulse-cam-rib-{j}', 'Own helical track face seated in its neighboring support rib', .22)
            if sep <= 3 and i != j:
                d.join(f'pulse-cam-rib-{i}', f'pulse-cam-rib-{j}', 'Adjacent radial support ribs within one cam body', .09)
        for side in ('left', 'right'):
            for toe in range(4):
                for part in ('rise', 'rib'):
                    pair = tuple(sorted((f'cam-follower-{side}-pad-{toe}', f'pulse-cam-{part}-{i}')))
                    d.join(*pair, 'Measured rounded follower contact on the reversible helical stamp track', CAM_ALLOWANCE)
                    d.contacts[pair]['phase'] = 'normal-stroke-only'


def desk_point(x, y, z):
    angle = radians(55)
    return (16+x, 16.4+y*cos(angle)-z*sin(angle), 1.5+y*sin(angle)+z*cos(angle))


def beam_yz(d, name, start, end, *, width=.4, thickness=.35):
    x, y, z = start
    if abs(end[0]-x) > 1e-8: raise ValueError('YZ brace must stay in its side plane')
    dy, dz = end[1]-y, end[2]-z; length = hypot(dy, dz)
    axis = d.pivot(name+'-axis', start, (-degrees(atan2(dy, dz)), 0, 0))
    d.box(name, (-width/2, -thickness/2, -.06), (width/2, thickness/2, length+.06), parent=axis)


def beam_xy(d, name, start, end, *, width=.4, thickness=.4):
    x, y, z = start
    if abs(end[2]-z) > 1e-8: raise ValueError('XY brace must stay in its frame plane')
    dx, dy = end[0]-x, end[1]-y; length = hypot(dx, dy)
    axis = d.pivot(name+'-axis', start, (0, 0, degrees(atan2(dy, dx))))
    d.box(name, (-.06, -width/2, -thickness/2), (length+.06, width/2, thickness/2), parent=axis)


def make_support_frame(d):
    connections = []
    def seat(a, b, reason, limit):
        d.join(a, b, reason, limit); connections.append((a, b))
    present = {e.name for e in d.shape.elements}
    header = 'd-tabletop-header'
    d.box(header, (-13.5, 1.6, 1.), (13.5, 2.95, 1.6), parent=d.desk)
    for board in ('board-left', 'board-middle', 'board-right'):
        if board in present: seat(header, board, 'Upper header seated against the back face of the tabletop', .01)
    for i, (axis, x) in enumerate(CENTRES.items()):
        fixed = ElementRef(d.shape.id, f'm-{axis}-fixed'); level = 1.9+i*.9
        for side, xx in (('left', -1.1), ('right', .9)):
            mount = f'd-{axis}-{side}-upper-mount'
            offset = axis == 'a' and side == 'right'
            y0, y1 = (.5, .9) if offset else (-.2, .2)
            d.box(mount, (xx, y0, 1.55), (xx+.2, y1, level+.35), parent=fixed)
            seat(mount, header, 'Pylon upper tenon seated in the shared tabletop header', .06)
            foot = mount
            if offset:
                foot = 'd-a-right-upper-mount-foot'
                d.box(foot, (xx, .1, level+.15), (xx+.2, .9, level+.35), parent=fixed)
                seat(mount, foot, 'Offset upper mount clears the diagonal shoulder belt', .21)
            seat(foot, f'm-{axis}-{side}-cheek', 'Upper tenon lapped into its own pylon cheek', .06)
            d.join(foot, f'm-{axis}-front-{side}-bridge', 'Upper pylon tenon meets its own front journal bridge', .06)
        strap = f'd-{axis}-backstrap'
        d.box(strap, (-1.1, .22, 5.8), (1.1, .5, 6.2), parent=fixed)
        for side, xx in (('left', -1.1), ('right', .9)):
            tab = f'd-{axis}-{side}-backstrap-tenon'
            d.box(tab, (xx, .1, 5.8), (xx+.2, .3, 6.2), parent=fixed)
            seat(tab, f'm-{axis}-{side}-cheek', 'Backstrap end tenon seated in its pylon cheek', .11)
            seat(tab, strap, 'Pylon backstrap lapped onto its two end tenons', .09)
        stay = f'd-{axis}-rear-stay'
        beam_yz(d, stay, desk_point(x, 2.5, 6.), (16+x, 13.3, 12.9))
        seat(stay, strap, 'Rear stay seated behind the rod on its pylon backstrap', .4)
        seat(stay, 'd-rear-frame-rail', 'Pylon stay tenon seated in the common rear frame rail', .45)
    d.box('d-rear-frame-rail', (3.1, 13., 12.6), (28.9, 13.6, 13.2))
    for side in ('left', 'right'):
        seat('d-rear-frame-rail', f'{side}-rear-leg', 'Rear rail tenon let into the table leg', .35)
    for side, x in (('left', 3.), ('right', 29.)):
        name = f'd-{side}-tabletop-knee'
        beam_yz(d, name, (x, 15.05, 2.8), desk_point(x-16, 1.7, 1.3), width=.45, thickness=.4)
        seat(name, f'{side}-front-leg', 'Tabletop header knee seated into the front leg', .5)
        seat(name, header, 'Tabletop knee tenon seated in the underside header', .45)
        d.join(name, f'{side}-board-saddle', 'Header knee meets the existing board saddle', .25)
    for side, a, b in (
        ('left', (3., 10.8, 12.9), (6.4, 13.3, 12.9)),
        ('right', (29.2, 10.8, 12.9), (26.2, 13.3, 12.9)),
    ):
        name = f'd-{side}-rear-frame-knee'; beam_xy(d, name, a, b)
        seat(name, f'{side}-rear-leg', 'Rear corner knee seated in its table leg', .5)
        seat(name, 'd-rear-frame-rail', 'Rear corner knee seated beneath its crossrail', .5)
    for side, a, b in (
        ('left', (5.75, 4.8, 6.3), (8.1, 6.55, 6.3)),
        ('right', (20.65, 4.8, 6.3), (18.2, 6.55, 6.3)),
    ):
        name = f'd-{side}-bed-knee'; beam_xy(d, name, a, b, thickness=.35)
        seat(name, f'd-{side}-bed-post', 'Lower bed knee seated in its post', .45)
        seat(name, 'm-bearing-crossbeam', 'Lower knee supports the drive-bed crossbeam', .5)
        if side == 'left':
            seat(name, 'm-a-left-foot', 'Bed knee shoulder seated beneath the adjacent pylon foot', .35)
    d.support_connections = tuple(connections)
    d.support_members = tuple(e.name for e in d.shape.elements if e.name not in present and e.faces)


def design(state='assembly', *, animate=True):
    d = arm.arm_geometry(state); original = list(d.shape.animations)
    remove_parts(d, {e.name for e in d.shape.elements if e.name.startswith(('source-', 'engine-cradle-', 'temporal-'))
        or e.name == 'common-input-axle' or any(e.name.startswith(f'{a}-power-belt') or e.name.startswith(f'{a}-source-wheel') for a in CENTRES)})
    make_direct_sources(d); make_pulse_cam(d); make_support_frame(d)
    if not animate: d.shape.animations = []; return d
    names = {e.name for e in d.shape.elements}; animations = []
    for animation in original:
        u, v = arm.TARGETS[animation.code.removeprefix('stamp-')]
        reference = {'quantityframes': animation.quantityframes, 'keyframes': [{'frame': k.frame, 'elements': k.elements} for k in animation.keyframes]}
        keys = []
        for frame in range(duration(u, v)+1):
            st = state_at(frame, u, v)
            pose = {n: dict(p) for n, p in evaluate_animation(reference, st['old']).items() if n in names}
            pose['z-fixed-output'] = {'rotationZ': st['z']}; pose['lift-platform'] = {'offsetZ': st['lift']}
            for axis, x in CENTRES.items():
                angle = pose[f'{axis}-fixed-output']['rotationZ']-(180 if axis == 'b' else 0)
                pose[f'm-{axis}-output'] = {'rotationZ': angle}
                pose[f'{axis}-input-pulley'] = {'rotationZ': angle}
                length = np.hypot(x, arm.SHOULDER[1]-ROW_Y)
                pose[f'{axis}-power-belt-seam'] = arm.belt_pose(length, .744, angle*.704/.744)
            keys.append(Keyframe(frame, OrderedDict((n, OrderedDict(sorted(p.items()))) for n, p in sorted(pose.items()))))
        animations.append(replace(animation, quantityframes=duration(u, v)+1, keyframes=tuple(keys)))
    d.shape.animations = animations
    return d
