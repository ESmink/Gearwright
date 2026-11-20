"""C3: fixed-height freewheeling drive, separate carriage power and the map shelf."""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import dataclass, replace
from functools import lru_cache
from math import atan2, ceil, cos, degrees, hypot, pi, radians, sin
from pathlib import Path
import hashlib
import json
import shutil

import numpy as np

from graphics.models.parts import cartography_arm as arm
from graphics.models.parts import cartography_gearbox as gears
from graphics.review import cartography_astra_arm as review
from graphics.review.cartography_drive_options import remove_parts
from graphics.review import cartography_travelling_source as previous
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import ElementRef, Keyframe, ModelPackage, Vec3

REVIEW_ROOT = Path('generated/cartography-meshing-review')
CANDIDATE = 'c3-freewheeling-carriage'
CENTRES = {'a': -7., 'b': -2.3, 'z': 2.4}
ROW_Y, GEAR_Z, WALK_Y, WALK_Z = 2., 8., -5., 9.4
PARK = CENTRES['a']
RADIUS = 1.1
FLANK_ALLOWANCE = .015
FAST_CAM_RELIEF = .04
SPEED = 4.
MOTION_STEP = 2


def ring(name): return [f'{name}-{i}' for i in range(8)]
def tube(name): return [f'{name}-{s}' for s in ('left', 'right', 'bottom', 'top')]
def ease(t): return t*t*t*(10+t*(-15+6*t))
def shaft(st, axis): return st['z'] if axis == 'z' else st['ab']


def head_y(x):
    return ROW_Y-3.3


def nearest(x): return min(CENTRES, key=lambda a: abs(x-CENTRES[a]))
def polar(x, axis): return degrees(atan2(ROW_Y-head_y(x), CENTRES[axis]-x))


@lru_cache(maxsize=1)
def stamp_path():
    """Spend native frames on the cam's real bends instead of its flat dwells."""
    angles = np.linspace(0, 90, 721)
    lifts = np.array([arm.cam_lift(float(a)) for a in angles])
    nodes = {0, len(angles)-1}
    def split(a, b):
        chord = lifts[a]+(lifts[b]-lifts[a])*(angles[a:b+1]-angles[a])/(angles[b]-angles[a])
        errors = np.abs(lifts[a:b+1]-chord); index = a+int(errors.argmax())
        if errors.max() > .016:
            nodes.add(index); split(a, index); split(index, b)
    split(0, len(angles)-1)
    nodes = sorted(nodes)
    counts = [1]*(len(nodes)-1)
    if len(counts) > 24: raise ValueError('Stamp cam needs more than 24 native frame intervals')
    for _ in range(24-len(counts)):
        i = max(range(len(counts)), key=lambda j: (angles[nodes[j+1]]-angles[nodes[j]])/counts[j])
        counts[i] += 1
    result = [(float(angles[0]), float(lifts[0]))]
    for a, b, count in zip(nodes, nodes[1:], counts):
        for j in range(1, count+1):
            t = j/count
            result.append((float(angles[a]+(angles[b]-angles[a])*t), float(lifts[a]+(lifts[b]-lifts[a])*t)))
    # Keep fast interpolation on the clear side of the accepted cam's cuboid
    # step edges. Relief is transient; both supported end dwells remain exact.
    for i in range(24):
        a, b = result[i], result[i+1]
        excess = max(a[1]+(b[1]-a[1])*t-arm.cam_lift(a[0]+(b[0]-a[0])*t)
            for t in np.linspace(0, 1, 33))-.018
        if excess > 0:
            for j in (i, i+1):
                if j not in (0, 24): result[j] = (result[j][0], result[j][1]-excess)
    return tuple(result)


def stamp_pose(progress):
    path = stamp_path(); position = min(24., max(0., progress*24)); i = min(23, int(position)); t = position-i
    return tuple(a+(b-a)*t for a, b in zip(path[i], path[i+1]))


@dataclass(frozen=True)
class Phase:
    label: str
    frames: int
    start: dict
    end: dict
    kind: str
    axis: str | None = None
    mode: str | None = None


@lru_cache(maxsize=16)
def timeline(u, v):
    phases = []
    st = dict(old=0., x=PARK, ab=0., z=0., theta=0.)
    def add(label, frames, kind, axis=None, mode=None, **changes):
        nonlocal st
        end = {**st, **changes}
        phases.append(Phase(label, max(1, ceil(frames/SPEED)), dict(st), end, kind, axis, mode)); st = end
    def dock(axis):
        target = PARK if axis is None else CENTRES[axis]
        if abs(target-st['x']) < 1e-8: return
        add('hold the rods; release drive torque', 8, 'lock')
        base = -2*shaft(st, axis) if axis else st['theta']
        coast = st['theta']+60*np.sign(target-st['x'])
        angle = base+360*round((coast-base)/360)
        start_axis = nearest(st['x']); target_axis = nearest(target)
        if abs(target-st['x']) > 4.71: raise ValueError('Traverse neighbouring rod gears one at a time')
        sign = float(np.sign(target-st['x'])); clear = 1.5
        departure = st['x']+sign*clear; entry = target-sign*clear
        leave_angle = st['theta']+3*(polar(departure, start_axis)-90)
        enter_angle = angle+3*(polar(entry, target_axis)-90)
        add('roll freely off the held rod gear', 6*SPEED, 'travel', start_axis, 'depart', x=departure, theta=leave_angle)
        add('cross the clear gap; coast into tooth phase', 3*SPEED, 'travel', target_axis, 'coast', x=entry, theta=enter_angle)
        add('freewheel into mesh without lowering the source', 6*SPEED, 'travel', target_axis, 'arrive', x=target, theta=angle)
    old = 0
    for i, segment in enumerate(arm.sequence(u, v)):
        axis = 'a' if 'a' in segment.drive else segment.drive[0] if segment.drive else None
        if not segment.delta:
            if axis: dock(axis)
            elif i == len(arm.sequence(u, v))-1: dock(None)
            frames = 20 if segment.label == 'supported contact dwell' else segment.frames
            add(segment.label, frames, 'handoff', axis, old=old+segment.frames)
        else:
            field = 'z' if axis == 'z' else 'ab'
            frames = 24*SPEED if axis == 'z' else segment.frames
            add(segment.label, frames, 'work', axis, old=old+segment.frames,
                theta=st['theta']-2*segment.delta, **{field: st[field]+segment.delta})
        old += segment.frames
    return tuple(phases)


def duration(u, v): return sum(p.frames for p in timeline(u, v))


def state_at(frame, u, v):
    elapsed = 0
    phases = timeline(u, v)
    for index, phase in enumerate(phases):
        t = min(1., max(0., (frame-elapsed)/phase.frames))
        if frame <= elapsed+phase.frames:
            k = t if phase.kind in ('work', 'handoff') or phase.mode == 'coast' else t*t if phase.mode == 'depart' else 1-(1-t)**2 if phase.mode == 'arrive' else ease(t)
            st = {n: a+(phase.end[n]-a)*k for n, a in phase.start.items()}
            if phase.kind == 'work':
                delta = arm.drive_state(st['old'], u, v)[phase.axis]-arm.drive_state(phase.start['old'], u, v)[phase.axis]
                if phase.axis == 'z':
                    angle, lift = stamp_pose(t if phase.end['z'] > phase.start['z'] else 1-t)
                    delta = angle-phase.start['z']; st['lift'] = lift
                st['theta'] = phase.start['theta']-2*delta
                st['z' if phase.axis == 'z' else 'ab'] = shaft(phase.start, phase.axis)+delta
            if phase.kind == 'travel':
                # Near a tooth flank the unloaded wheel rolls around the held
                # rod wheel: 12 theta + 24 psi = 36 polar + constant.
                if phase.mode in ('depart', 'arrive'):
                    st['theta'] = phase.start['theta']+3*(polar(st['x'], phase.axis)-polar(phase.start['x'], phase.axis))
            leaving_guard = phase.kind == 'handoff' and index > 0 and phases[index-1].kind == 'travel'
            capture = 1. if phase.kind in ('travel', 'settle') else ease(t) if phase.kind == 'lock' else 1-ease(t) if leaving_guard else 0.
            return {**st, 'lift': st.get('lift', arm.cam_lift(st['z'])), 'head': head_y(st['x']), 'walk': -degrees((st['x']-PARK)/RADIUS),
                    'kind': phase.kind, 'axis': phase.axis, 'capture': capture, 'label': phase.label}
        elapsed += phase.frames
    return {**phases[-1].end, 'lift': 0., 'head': head_y(PARK), 'walk': 0., 'kind': 'park', 'axis': None, 'capture': 1., 'label': 'parked'}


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
        wheel = d.pivot(f'm-{axis}-gear', (0, 0, GEAR_Z), parent=output)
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


def make_track(d):
    base = d.pivot('m-track', (0, 0, 0), parent=d.desk)
    for side, x in (('left', -10.6), ('right', 4.8)):
        d.box(f'm-{side}-bed-cheek', (x, -5.8, 11.5), (x+.2, 1.35, 11.8), parent=base)
        d.box(f'm-{side}-bed-cap', (x, 1.05, 7.2), (x+.2, 1.35, 11.5), parent=base)
        d.box(f'm-{side}-bed-bottom', (x, -5.8, 9.2), (x+.2, -5.5, 11.5), parent=base)
        d.box(f'm-{side}-rail-spreader', (x, -.25, 10.7), (x+.2, .05, 11.5), parent=base)
        d.box(f'm-{side}-rack-end', (x, -7.05, 9.2), (x+.2, -5.8, 9.6), parent=base)
        d.join(f'm-{side}-bed-cap', 'm-bearing-crossbeam', 'Crossbeam tenon carried by the open end-frame cap', .2)
        # Normal-space side cheeks react into two vertical feet on the engine bed.
        wx = 16+x
        z0, z1, top = (8.6, 9.2, 8.6) if side == 'right' else (6.25, 6.85, 10.8)
        d.box(f'm-{side}-bed-post', (wx-.3, 3., z0), (wx+.1, top, z1))
        d.join(f'm-{side}-bed-post', f'm-{side}-bed-cheek', 'Inclined oak cheek seated on its vertical bed foot', .45)
        d.join(f'm-{side}-bed-post', f'm-{side}-bed-cap', 'Open oak end-frame cap seated in its bed-post notch', .45)
    for side, y in (('lower', -5.8), ('upper', -.1)):
        d.box(f'm-{side}-rail', (-10.6, y-.15, 10.7), (4.9, y+.15, 10.9), parent=base)
        d.interface([f'm-{side}-rail'], ['m-left-bed-cheek', 'm-right-bed-cheek'], 'Runner tenons carried by both fixed end cheeks', .2)
        d.interface([f'm-{side}-rail'], [f'm-{end}-{part}' for end in ('left', 'right') for part in ('bed-bottom', 'rail-spreader')], 'Runner ends carried by the open end-frame crosspieces', .2)
    for period in range(-3, 28):
        for i, (a, b, h) in enumerate(previous.rack_profile()):
            x = PARK+period*previous.RACK_PITCH
            if x+a < -10.4 or x+b > 4.7: continue
            d.box(f'm-rack-tread-{period+3}-{i}', (x+a, WALK_Y-1.8, WALK_Z-.15), (x+b, WALK_Y+h, WALK_Z+.15), parent=base)
    d.box('m-rack-backing', (-10.4, WALK_Y-2., WALK_Z-.15), (4.9, WALK_Y-1.8, WALK_Z+.15), parent=base)
    d.interface(['m-rack-backing'], ['m-left-rack-end', 'm-right-rack-end'], 'Fixed oak rack ends seated in their oak end toes', .2)


def make_carriage(d):
    carriage = d.pivot('m-carriage', (0, 0, 0), parent=d.desk)
    for side, y in (('lower', -5.8), ('upper', -.1)):
        for label, z0, z1 in (('front', 10.55, 10.7), ('back', 10.9, 11.05)):
            d.box(f'm-{side}-runner-{label}', (-1., y-.25, z0), (1., y+.25, z1), d.bronze, parent=carriage)
        for label, y0, y1 in (('bottom', y-.25, y-.15), ('top', y+.15, y+.25)):
            d.box(f'm-{side}-runner-{label}', (-1., y0, 10.7), (1., y1, 10.9), d.bronze, parent=carriage)
    for side, x in (('left', -1.15), ('right', 1.)):
        d.box(f'm-carriage-{side}-upright', (x, -5.8, 11.05), (x+.15, -.1, 11.2), parent=carriage)
        d.interface([f'm-carriage-{side}-upright'], ['m-lower-runner-back', 'm-upper-runner-back'], 'Trolley side bars fastened to their captured runner shoes', .15)
    head = d.pivot('m-drive-head', (0, head_y(0), 0), parent=carriage)
    drive = d.pivot('m-arm-wheel', (0, 0, GEAR_Z), parent=head)
    gears.gear(d, 'm-arm-temporal', 12, RADIUS, drive)
    # Both cyan wheels use the same inspected material; the actual contact tooth
    # profile is the already-measured 12/24 and rack profile, not a decorative rim.
    recolor = {e.name for e in d.shape.elements if e.name.startswith('m-arm-temporal-')}
    rotor = d.pivot('m-arm-rotor', (0, 0, 0), parent=head)
    keyed(d, 'm-arm', head, rotor, 8.2, 10.75, shaft_start=7.8)
    d.interface(['m-arm-shaft'], ring('m-arm-temporal-hub'), 'Temporal gear keyed directly to its retained source spindle', .06)
    for label, z in (('front', 8.35), ('rear', 9.95)):
        d.box(f'm-head-{label}-bearing-tie', (-1.15, -.55, z), (1.15, -.4, z+.3), parent=head)
        d.interface([f'm-head-{label}-bearing-tie'], tube(f'm-arm-bearing-{label}'), 'Own bronze journal carried by its short oak crosshead', .01)
    for side, outer in (('left', -1.15), ('right', 1.)):
        d.box(f'm-head-{side}-tie', (outer, -.55, 8.35), (outer+.15, -.4, 11.05), parent=head)
        d.interface([f'm-head-{side}-tie'], ['m-head-front-bearing-tie', 'm-head-rear-bearing-tie'], 'Rigid bearing yoke joins its front and rear journals', .15)
        d.join(f'm-head-{side}-tie', f'm-carriage-{side}-upright', 'Fixed source yoke bolted directly to the carriage side bar', .15)
    walkfixed = d.pivot('m-walk-fixed', (0, WALK_Y, 0), parent=carriage)
    walk = d.pivot('m-travel-wheel', (0, 0, WALK_Z), parent=walkfixed)
    previous.pinion(d, walk)
    recolor.update(e.name for e in d.shape.elements if e.name.startswith('c-walk-'))
    # Rename generic walking pinion parts into this review's namespace.
    mapping = {e.name: e.name.replace('c-walk-', 'm-walk-') for e in d.shape.elements if e.name.startswith('c-walk-')}
    d.shape.elements = [replace(e, name=mapping.get(e.name, e.name),
        faces={k: replace(f, texture=d.temporal) for k, f in e.faces.items()} if e.name in recolor else e.faces) for e in d.shape.elements]
    d.contacts = {tuple(sorted(mapping.get(n, n) for n in pair)): entry for pair, entry in d.contacts.items() if 'c-rack-shaft' not in pair}
    d.shape._refs = {e.name: ElementRef(d.shape.id, e.name) for e in d.shape.elements}
    spin = d.pivot('m-walk-rotor', (0, 0, 0), parent=walkfixed)
    keyed(d, 'm-walk', walkfixed, spin, 9.6, 11.1, shaft_start=9.2)
    d.interface(['m-walk-shaft'], ring('m-walk-hub'), 'Travel temporal gear directly drives the walking rack', .06)
    for label, z in (('front', 9.75), ('rear', 10.3)):
        d.box(f'm-walk-{label}-tie', (-1.15, .4, z), (1.15, .55, z+.3), parent=walkfixed)
        d.interface([f'm-walk-{label}-tie'], tube(f'm-walk-bearing-{label}'), 'Travel source journal seated on its own trolley crosshead', .01)
        for side, x in (('left', -1.15), ('right', 1.)):
            if label == 'front':
                d.box(f'm-walk-{side}-foot', (x, .4, z), (x+.15, .55, 11.05), parent=walkfixed)
            d.join(f'm-walk-{side}-foot', f'm-walk-{label}-tie', 'Travel bearing tie fastened to its own side support', .15)
            d.join(f'm-walk-{side}-foot', f'm-carriage-{side}-upright', 'Travel bearing loads react into the moving trolley', .15)
    for axis in CENTRES:
        d.interface([f'm-arm-temporal-tooth-{i}' for i in range(12)], [f'm-{axis}-tooth-{i}' for i in range(24)], 'Only the actual temporal/oak tooth flanks have bounded cuboid faceting relief', FLANK_ALLOWANCE)


def design(state='assembly', *, animate=True):
    d = arm.arm_geometry(state)
    original = list(d.shape.animations)
    remove_parts(d, {e.name for e in d.shape.elements if e.name.startswith(('source-', 'engine-cradle-', 'temporal-'))
        or e.name == 'common-input-axle' or any(e.name.startswith(f'{a}-power-belt') or e.name.startswith(f'{a}-source-wheel') for a in CENTRES)})
    make_outputs(d); make_track(d); make_carriage(d)
    if not animate:
        d.shape.animations = []; return d
    names = {e.name for e in d.shape.elements}
    animations = []
    for animation in original:
        u, v = arm.TARGETS[animation.code.removeprefix('stamp-')]
        reference = {'quantityframes': animation.quantityframes, 'keyframes': [{'frame': k.frame, 'elements': k.elements} for k in animation.keyframes]}
        keys = []
        for frame in range(duration(u, v)+1):
            st = state_at(frame, u, v)
            pose = {n: dict(p) for n, p in evaluate_animation(reference, st['old']).items() if n in names}
            for axis, x in CENTRES.items():
                angle = shaft(st, axis)
                pose[f'm-{axis}-output'] = {'rotationZ': angle}
                pose[f'{axis}-input-pulley'] = {'rotationZ': angle}
                pose[f'{axis}-power-belt-seam'] = arm.belt_pose(hypot(x, arm.SHOULDER[1]-ROW_Y), .744, angle*.704/.744)
                for part in ('clutch-collar', 'selector-fork'):
                    p = pose[f'{axis}-{part}']; p['offsetZ'] += (.1-p['offsetZ'])*st['capture']
                pose[f'{axis}-brake-shoe']['offsetZ'] *= 1-st['capture']
            pose.update({'m-carriage': {'offsetX': st['x']},
                'z-fixed-output': {'rotationZ': st['z']}, 'lift-platform': {'offsetZ': st['lift']},
                'm-arm-wheel': {'rotationZ': st['theta']}, 'm-arm-rotor': {'rotationZ': st['theta']},
                'm-travel-wheel': {'rotationZ': st['walk']}, 'm-walk-rotor': {'rotationZ': st['walk']},
                'm-shared-belt-seam': arm.belt_pose(CENTRES['b']-CENTRES['a'], .744, st['ab']*.704/.744)})
            keys.append(Keyframe(frame, OrderedDict((n, OrderedDict(sorted(p.items()))) for n, p in sorted(pose.items()))))
        animations.append(replace(animation, keyframes=tuple(keys), quantityframes=duration(u, v)+1))
    d.shape.animations = animations
    return d


README = '''# C3 — Fixed-height freewheeling carriage

Three wooden gears end the three input rods. A small cyan temporal gear meshes
directly with one rod gear. A second cyan temporal gear drives the carriage along
an oak rack. Two captured runners support the carriage. The arm source is fixed
rigidly to it through a two-bearing oak yoke. There is no vertical source motion,
cam rail, follower, sliding head or lowering mechanism. Both source spindles have
front/rear journals and axial collars.

During travel the arm source freewheels. Near each held rod wheel it follows the
actual external-gear phase, including the changing line of centres. Torque begins
only after the carriage stops and the teeth are seated. The 12-tooth temporal
wheel drives 24 replaceable oak teeth at a real 2:1 reduction. Only named tooth
flanks retain the accepted 0.015-unit cuboid faceting allowance.

A single 1:1 belt shares A/B input rotation for the folded-arm swing. The existing
upper friction clutches select A/B together or B alone, while the upper brakes
hold the unpowered outputs. Z remains separate. No lower selector bank is needed.
This compact assembly restores the accepted right-hand map shelf in full.

The full waypoint cycle targets five to six seconds. Carriage locks, tooth
seating and upper-clutch handoffs are brief. The stamp has a short contact dwell
and returns immediately. Both power paths keep their physical gear ratios at
the faster speed. The source mount stays rigid throughout travel and work.

The fast stamp path permits up to 0.04 model units (2.5 mm at a one-metre block)
of transient follower relief at the accepted cuboid cam's step edges. Its
existing 0.02-unit overlap bound is unchanged. Rest and supported stamp dwells
retain exact contact. This disclosed faceting allowance adds no new mechanism.

Runtime assets, map controls, block identifiers and saved data are unchanged.
CPU pictures are diagnostic; native poses and waypoint contact are checked too.
'''


def build_staging(root):
    root = Path(root).resolve(); stage = root/REVIEW_ROOT/'.current-build'
    stage.resolve().relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    package = ModelPackage('cartography_meshing_carriage_review')
    assembly = design().shape
    package.shape(assembly, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/assembly.shape.json')
    exposed = design('exposed-mechanism', animate=False).shape; exposed.animations = assembly.animations
    package.shape(exposed, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/exposed-mechanism.shape.json')
    build_package(package, root, write=True)
    (stage/'.gearwright-review.json').write_bytes(json_bytes({'version': 1, 'source': 'graphics/review/cartography_meshing_carriage.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current', 'candidates': [CANDIDATE], 'states': ['assembly', 'exposed-mechanism'],
        'animations': [f'stamp-{n}' for n in arm.TARGETS], 'decision': {'status': 'awaiting-maintainer', 'runtimePromotion': False},
        'timing': {'fps': 30, 'cycleFrames': {name: duration(*uv) for name, uv in arm.TARGETS.items()}},
        'surface': review.SURFACE, 'sourceSha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest()}))
    (stage/'README.md').write_text(README, encoding='utf-8')
    return stage


def audit(step=3):
    d = design(animate=False)
    shape = json.loads((REVIEW_ROOT/'.current-build'/CANDIDATE/'assembly.shape.json').read_text())
    for k, value in compile_shape(d.shape).items():
        if shape[k] != value: raise ValueError('Staged geometry differs from source')
    return review.audit(step=step, design=d, compiled=shape, drive_frame=lambda f, u, v: state_at(f, u, v)['old'])


def mesh_report():
    """Dense planar SAT of the actual gear author's cuboids, including approach."""
    probe = arm.ArmDesign(); probe.shape.elements = []; probe.shape._refs = {}; probe.contacts = {}
    for name, count, radius, phase in (('input', 12, 1.1, 0), ('output', 24, 2.2, 7.5)):
        parent = probe.pivot(name, (0, 0, 0))
        gears.gear(probe, name, count, radius, parent, wood=name == 'output', phase=phase)
    def profile(prefix):
        result = []
        for e in probe.shape.elements:
            if not e.faces or not e.name.startswith(prefix+'-'): continue
            angle = radians(e.rotation.z if e.rotation else 0)
            rot = np.array(((cos(angle), -sin(angle)), (sin(angle), cos(angle))))
            lo, hi = np.array(e.from_.values()[:2]), np.array(e.to.values()[:2])
            origin = np.array(e.rotation_origin.values()[:2]) if e.rotation_origin else np.zeros(2)
            result.append((e.name, origin+rot@((lo+hi)/2-origin), rot, (hi-lo)/2))
        return result
    def posed(profile, theta, center):
        c, s = cos(radians(theta)), sin(radians(theta)); r = np.array(((c, -s), (s, c)))
        return (np.array([r@p[1]+center for p in profile]), np.array([r@p[2] for p in profile]), np.array([p[3] for p in profile]))
    inp, out = profile('input'), profile('output')
    max_depth = 0.; seated_gap = 0.; invalid = []; samples = 0
    cases = []
    for dx in np.linspace(-1.4, 1.4, 29):
        x = CENTRES['a']+float(dx); y = head_y(x)
        phi = degrees(atan2(ROW_Y-y, -dx))
        for output_angle in np.linspace(0, 15, 61):
            cases.append((dx, y, 3*(phi-90)-2*output_angle, output_angle))
    for u, v in arm.TARGETS.values():
        for f in range(duration(u, v)):
            a, b = state_at(f, u, v), state_at(f+1, u, v)
            if a['kind'] != 'travel' and b['kind'] != 'travel': continue
            for k in range(1, 8):
                t = k/8; x = a['x']+(b['x']-a['x'])*t; y = a['head']+(b['head']-a['head'])*t
                axis = nearest(x); dx = x-CENTRES[axis]
                if hypot(dx, y-ROW_Y) > 3.55: continue
                cases.append((dx, y, a['theta']+(b['theta']-a['theta'])*t, shaft(a, axis)+(shaft(b, axis)-shaft(a, axis))*t))
    for dx, y, theta, output_angle in cases:
        ac, aa, ah = posed(inp, theta, np.array((dx, y)))
        bc, ba, bh = posed(out, output_angle, np.array((0., ROW_Y)))
        axes = np.concatenate((np.broadcast_to(aa[:, None].transpose(0, 1, 3, 2), (len(inp), len(out), 2, 2)),
            np.broadcast_to(ba[None].transpose(0, 1, 3, 2), (len(inp), len(out), 2, 2))), axis=2)
        ra = np.sum(np.abs(np.einsum('nmki,nij->nmkj', axes, aa))*ah[:, None, None, :], axis=3)
        rb = np.sum(np.abs(np.einsum('nmki,mij->nmkj', axes, ba))*bh[None, :, None, :], axis=3)
        depth = (ra+rb-np.abs(np.einsum('nmki,nmi->nmk', axes, bc[None]-ac[:, None]))).min(axis=2)
        max_depth = max(max_depth, float(depth.max())); samples += 1
        if abs(dx) < 1e-8: seated_gap = max(seated_gap, float(-depth.max()))
        for i, j in np.argwhere(depth > FLANK_ALLOWANCE+1e-6):
            invalid.append({'parts': [inp[i][0], out[j][0]], 'depth': float(depth[i, j]), 'dx': float(dx), 'output': float(output_angle)})
        for i, j in np.argwhere(depth > 1e-6):
            if '-tooth-' not in inp[i][0] or '-tooth-' not in out[j][0]:
                invalid.append({'parts': [inp[i][0], out[j][0]], 'depth': float(depth[i, j]), 'dx': float(dx), 'output': float(output_angle)})
    return {'samples': samples, 'maximumOverlapUnits': max(0., max_depth), 'maximumSeatedSeparationUnits': seated_gap,
        'invalidContacts': invalid, 'allowanceUnits': FLANK_ALLOWANCE,
        'ratio': '12-tooth temporal drive = -2 * 24-tooth rod rotation; freewheel phase includes 3 * line-of-centres angle'}


def stamp_cam_report():
    animation = design().shape.animations[0]
    reference = {'quantityframes': animation.quantityframes, 'keyframes': [{'frame': k.frame, 'elements': k.elements} for k in animation.keyframes]}
    overlap, relief, samples = 0., 0., 0
    worst = {}
    for f in range(animation.quantityframes-1):
        a, b = evaluate_animation(reference, f), evaluate_animation(reference, f+1)
        az, bz = a['z-fixed-output']['rotationZ'], b['z-fixed-output']['rotationZ']
        if abs(az-bz) < 1e-8: continue
        for i in range(17):
            t = i/16; angle = az+(bz-az)*t
            lift = a['lift-platform']['offsetZ']+(b['lift-platform']['offsetZ']-a['lift-platform']['offsetZ'])*t
            error = lift-arm.cam_lift(angle)
            if error > overlap:
                worst = {'frame': f+t, 'angle': angle, 'lift': lift, 'exactLift': arm.cam_lift(angle),
                    'left': [az, a['lift-platform']['offsetZ']], 'right': [bz, b['lift-platform']['offsetZ']]}
            overlap = max(overlap, error); relief = max(relief, -error); samples += 1
    return {'samples': samples, 'maximumOverlapUnits': overlap, 'maximumReliefUnits': relief,
        'allowanceUnits': arm.CAM_INTERPOLATION_ALLOWANCE, 'reliefAllowanceUnits': FAST_CAM_RELIEF, 'worstOverlap': worst,
        'measurement': 'Fast native-frame linear poses against the actual stamp-cam support envelope'}


def render(root, game, stage, *, motion=False):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image, ImageSequence
    folder = stage/CANDIDATE; shape = json.loads((folder/'assembly.shape.json').read_text())
    animation = next(a for a in shape['animations'] if a['code'] == 'stamp-centre')
    preview = folder/'.photoshoot-input.json'; preview.write_bytes(json_bytes({**shape, 'animations': [animation]}))
    parser = build_parser()
    common = ['--vintage-story', str(game), '--mod', str(root), '--model', str(preview), '--strict-textures',
        '--orthographic', '--light-direction', '.6,.7,-1', '--animation', 'stamp-centre']
    run(parser.parse_args([*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
        '--views', 'front-right,front,back,left,right,top', '--frames', '0', '--size', '640x640', '--contact-sheet', '--output', str(folder/'assembly-stills')]), root)
    lower = [*common, '--only', 'm-*', '--orthographic-scale', '1.65', '--camera-target', '.82,.53,.47']
    elapsed = 0; ports = {}
    for phase in timeline(.5, .5):
        if phase.kind == 'work' and phase.axis not in ports: ports[phase.axis] = elapsed+phase.frames//2
        elapsed += phase.frames
    run(parser.parse_args([*lower, '--views', 'front-right,back', '--frames', ','.join(map(str, [0, *ports.values()])),
        '--size', '640x640', '--contact-sheet', '--output', str(folder/'drive-detail')]), root)
    if motion:
        total = animation['quantityframes']-1; frames = list(range(0, total, MOTION_STEP))
        paths = run(parser.parse_args([*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
            '--views', 'front-right', '--frames', ','.join(map(str, frames)),
            '--size', '480x480', '--output', str(folder/'motion-frames')]), root)
        images = []
        for p in paths:
            with Image.open(p) as im: images.append(im.convert('RGB'))
        times = [round(f/30*100)*10 for f in [*frames, total]]
        images[0].save(folder/'meshing-carriage.gif', save_all=True, append_images=images[1:], duration=[b-a for a, b in zip(times, times[1:])], loop=0, optimize=False)
        with Image.open(folder/'meshing-carriage.gif') as saved: ms = sum(f.info.get('duration', 0) for f in ImageSequence.Iterator(saved))
        if ms != times[-1]: raise ValueError('Preview duration differs from authored motion')
        (stage/'motion-evidence.json').write_bytes(json_bytes({'lastFrame': total, 'sourceFps': 30, 'durationMilliseconds': ms, 'frameStep': MOTION_STEP}))
        sheet = Image.new('RGB', (960, 720), (20, 23, 28))
        for i in range(12): sheet.paste(images[round(i*(len(images)-1)/11)].resize((240, 240)), ((i%4)*240, (i//4)*240))
        sheet.save(folder/'motion-phase-inspection.png')
    preview.unlink()
    print('Rendered fixed-height C3', flush=True)


def publish(root):
    managed = Path(root).resolve()/REVIEW_ROOT
    stage, current, old = (managed/n for n in ('.current-build', 'current', '.current-old'))
    for p in (stage, current, old): p.resolve().relative_to(Path(root).resolve())
    shape = json.loads((stage/CANDIDATE/'assembly.shape.json').read_text())
    evidence = json.loads((stage/CANDIDATE/'clearance.json').read_text())
    if evidence['collisions'] or evidence['parkedPaperObstructions'] or evidence['stepFrames'] > 3: raise ValueError('Clearance check is incomplete')
    if evidence['shapeSha256'] != hashlib.sha256(json_bytes(shape)).hexdigest() or shape != compile_shape(design().shape): raise ValueError('Review evidence is stale')
    for name, allowance in (('gear-mesh.json', FLANK_ALLOWANCE), ('rack-contact.json', .003), ('stamp-cam.json', arm.CAM_INTERPOLATION_ALLOWANCE)):
        report = json.loads((stage/name).read_text())
        if report['maximumOverlapUnits'] > allowance or report.get('invalidContacts'): raise ValueError('A drive contact check failed')
        if name == 'stamp-cam.json' and report['maximumReliefUnits'] > FAST_CAM_RELIEF: raise ValueError('Fast stamp follower relief exceeded')
    if not (stage/'motion-evidence.json').is_file(): raise ValueError('Missing motion evidence')
    manifest = json.loads((stage/'.gearwright-review.json').read_text()); manifest['sourceSha256'] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    (stage/'.gearwright-review.json').write_bytes(json_bytes(manifest)); (stage/'README.md').write_text(README, encoding='utf-8')
    if old.exists(): shutil.rmtree(old)
    if current.exists(): current.replace(old)
    stage.replace(current)
    if old.exists(): shutil.rmtree(old)
    return current


def main():
    import argparse
    p = argparse.ArgumentParser(description=__doc__)
    for flag in ('build', 'audit', 'contacts', 'render', 'motion', 'publish'): p.add_argument('--'+flag, action='store_true')
    p.add_argument('--step', type=float, default=3); p.add_argument('--vintage-story', type=Path)
    args = p.parse_args(); root = Path.cwd(); stage = root/REVIEW_ROOT/'.current-build'
    if args.build: build_staging(root)
    if args.contacts:
        for name, report in (('gear-mesh.json', mesh_report()), ('rack-contact.json', previous.rack_report()), ('stamp-cam.json', stamp_cam_report())):
            (stage/name).write_bytes(json_bytes(report)); print(json.dumps(report), flush=True)
    if args.audit:
        evidence = audit(args.step); (stage/CANDIDATE/'clearance.json').write_bytes(json_bytes(evidence))
        print(json.dumps({'collisions': len(evidence['collisions']), 'samples': evidence['sampleCount'], 'parked': evidence['parkedPaperObstructions']}), flush=True)
    if args.render: render(root, args.vintage_story, stage, motion=args.motion)
    if args.publish: print(publish(root).relative_to(root))


if __name__ == '__main__': main()
