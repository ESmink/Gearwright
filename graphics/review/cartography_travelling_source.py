"""Option C: one temporal gear walks between three directly driven shaft sockets."""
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
from graphics.review import cartography_astra_arm as review
from graphics.review.cartography_drive_options import remove_parts, temporal_wheel
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import ElementRef, Keyframe, ModelPackage, Vec3

REVIEW_ROOT = Path('generated/cartography-traveller-review')
CANDIDATE = 'c-travelling-temporal-gear'
CENTRES = {'a': -7., 'b': 0., 'z': 7.}
ROW_Y = 2.0
RACK_RADIUS = 1.1
RACK_PITCH = 2*pi*RACK_RADIUS/12
CAM_TIME = 72
CAM_ALLOWANCE = .06


@dataclass(frozen=True)
class Phase:
    label: str
    frames: int
    start: dict
    end: dict
    power: str | None = None


def ease(t): return t*t*t*(10+t*(-15+6*t))
def rack_angle(x): return -degrees((x-CENTRES['a'])/RACK_RADIUS)
HEAD_DATUM = .2
TOE_HALF_WIDTH = .04
def head_offset(cam): return source_cam_support(cam)


@lru_cache(maxsize=4096)
def source_cam_support(angle):
    """Actual first contact of the wider source-head shoes with its authored cam."""
    cams = []
    for theta, height, tilt in arm.cam_facets():
        t, q = radians(theta+angle), radians(tilt)
        radial = np.array((cos(t), sin(t), 0.))
        tangent = np.array((-sin(t), cos(t), 0.))
        across = tangent*cos(q)+np.array((0, 0, sin(q)))
        normal = -tangent*sin(q)+np.array((0, 0, cos(q)))
        cams.append((.8*radial+np.array((0, 0, 8.6+2*height))+.1*normal,
            np.array((radial, across, normal)).T, np.array((.26, .11/cos(q), .1))))
        cams.append((.8*radial+np.array((0, 0, (8.8+2*height+10.2)/2)),
            np.array((radial, tangent, (0, 0, 1))).T, np.array((.2, .09, (.7-height)))))
    aa, bb, ah, bh, delta = [], [], [], [], []
    for center, axes, half in cams:
        for sign in (-1, 1):
            for i in range(4):
                q = radians(i*45)
                aa.append(axes); ah.append(half)
                bb.append(np.array(((1, 0, 0), (0, cos(q), -sin(q)), (0, sin(q), cos(q)))))
                bh.append((TOE_HALF_WIDTH, .24, .24*(2**.5-1)))
                delta.append(np.array((sign*.8, 0, 8.36-HEAD_DATUM))-center)
    aa, bb, ah, bh, delta = map(np.array, (aa, bb, ah, bh, delta))
    ar, br = aa.transpose(0, 2, 1), bb.transpose(0, 2, 1)
    axes = np.concatenate((ar, br, np.cross(ar[:, :, None, :], br[:, None, :, :]).reshape(-1, 9, 3)), axis=1)
    norms = np.linalg.norm(axes, axis=2); valid = norms > 1e-9
    axes = axes/np.where(valid, norms, 1)[:, :, None]
    radius = np.sum(np.abs(np.einsum('nki,nij->nkj', axes, aa))*ah[:, None, :], axis=2)
    radius += np.sum(np.abs(np.einsum('nki,nij->nkj', axes, bb))*bh[:, None, :], axis=2)
    distance = np.einsum('nki,ni->nk', axes, delta); speed = axes[:, :, 2]
    movable = np.abs(speed) > 1e-9
    denominator = np.where(movable, speed, 1)
    first, last = (-radius-distance)/denominator, (radius-distance)/denominator
    lower = np.where(valid & movable, np.minimum(first, last), -np.inf).max(axis=1)
    upper = np.where(valid & movable, np.maximum(first, last), np.inf).min(axis=1)
    separated = np.any(valid & ~movable & (np.abs(distance) > radius+1e-9), axis=1)
    candidates = lower[(lower <= upper+1e-9) & ~separated]
    if not len(candidates): raise ValueError('Source face cam lost support')
    return float(candidates.min())
def gang_at(st):
    return min(.2, max(0., head_offset(0)+.2-st['head'])) if abs(st['x']+7) < 1e-8 else 0.


@lru_cache(maxsize=16)
def timeline(u, v):
    phases = []
    state = dict(old=0., x=CENTRES['a'], cam=90., theta=0., nose=0., plug=.55,
                 camClutch=0., rackClutch=0., gang=0.)
    def add(label, frames, *, power=None, **updates):
        nonlocal state
        end = {**state, **updates}
        phases.append(Phase(label, max(1, int(frames)), dict(state), end, power))
        state = end
    def lift():
        if state['plug'] < .5:
            add('release shaft socket; hold both arm axes', 12, plug=.55, gang=0.)
        if state['cam'] < 89:
            add('retain withdrawal cam', 8, camClutch=.1)
            add('withdraw the complete temporal head', CAM_TIME, cam=90., theta=state['theta']+90)
            add('retain withdrawn cam dwell', 8, camClutch=0.)
    def dock(axis):
        target = CENTRES[axis]
        if abs(state['x']-target) > 1e-8:
            lift()
            add('retain walking rack pinion', 8, rackClutch=.1)
            dx = target-state['x']
            add(f'walk temporal gear to {axis.upper()} socket', ceil(abs(dx)/2.5*30),
                x=target, theta=state['theta']-degrees(dx/RACK_RADIUS))
            add('hold carriage at its shaft socket', 8, rackClutch=0.)
        if state['cam'] > 1:
            output = arm.drive_state(state['old'], u, v)[axis]-(180 if axis == 'b' else 0)
            # The square drive repeats every 90 degrees. The final cam quarter-turn
            # rotates the source by -90, so this aligns the male key before insertion.
            aligned = state['nose']+(output-state['nose']+45) % 90-45
            add('grip free drive key for alignment', 8, plug=0.)
            add('align the stopped square drive', 24, nose=aligned, theta=state['theta']+aligned-state['nose'])
            add('hold aligned key; release source clutch', 8, plug=.55)
            add('retain docking cam', 8, camClutch=.1)
            add('seat temporal gear beside its selected socket', CAM_TIME,
                cam=0., theta=state['theta']-90)
            add('release docking cam drive', 8, camClutch=0.)
            add('insert square key; retain coupled swing if needed', 12, plug=0., gang=.2 if axis == 'a' else 0.)
    original = 0
    for i, segment in enumerate(arm.sequence(u, v)):
        if not segment.delta:
            if segment.drive:
                axis = 'a' if 'a' in segment.drive else segment.drive[0]
                dock(axis)
            elif i == len(arm.sequence(u, v))-1:
                lift()
            add(segment.label, segment.frames, old=original+segment.frames)
        else:
            axis = 'a' if 'a' in segment.drive else segment.drive[0]
            add(segment.label, segment.frames, old=original+segment.frames,
                theta=state['theta']+segment.delta, nose=state['nose']+segment.delta, power=axis)
        original += segment.frames
    return tuple(phases)


def duration(u, v): return sum(p.frames for p in timeline(u, v))


def state_at(frame, u, v):
    elapsed = 0
    for phase in timeline(u, v):
        t = min(1., max(0., (frame-elapsed)/phase.frames))
        if frame <= elapsed+phase.frames:
            k = t if phase.end['old'] != phase.start['old'] or phase.end['cam'] != phase.start['cam'] else ease(t)
            result = {n: a+(phase.end[n]-a)*k for n, a in phase.start.items()}
            if phase.power:
                current = arm.drive_state(result['old'], u, v)[phase.power]
                before = arm.drive_state(phase.start['old'], u, v)[phase.power]
                result['theta'] = phase.start['theta']+current-before
                result['nose'] = phase.start['nose']+current-before
            return {**result, 'label': phase.label, 'power': phase.power,
                    'transport': phase.end['old'] == phase.start['old'],
                    'head': head_offset(result['cam']), 'rack': rack_angle(result['x'])}
        elapsed += phase.frames
    last = timeline(u, v)[-1]
    return {**last.end, 'label': 'parked', 'power': None, 'transport': False,
            'head': head_offset(last.end['cam']), 'rack': rack_angle(last.end['x'])}


def ring(name): return [f'{name}-{i}' for i in range(8)]
def tube(name): return [f'{name}-{side}' for side in ('left', 'right', 'bottom', 'top')]


def pinion(d, parent):
    root = (1.1-.28)*.9238795325
    d.annulus('c-walk-rim', .4, root, -.18, .18, parent=parent)
    d.annulus('c-walk-hub', .12, .56, -.18, .18, parent=parent)
    d.interface(['c-rack-shaft'], ring('c-walk-hub'), 'Walking pinion keyed directly onto its retained auxiliary shaft', .06)
    d.interface(ring('c-walk-hub'), ring('c-walk-rim'), 'One bronze walking pinion blank', .18)
    for i in range(12):
        n = f'c-walk-tooth-{i}'
        d.box(n, (-.13253, root-.06, -.18), (.13253, 1.22, .18), d.bronze,
              parent=parent, rotation_origin=(0, 0, 0), rotation=(0, 0, i*30))
        d.interface([n], ring('c-walk-rim'), 'Bronze pinion tooth seated in its own rim', .22)


@lru_cache(maxsize=1)
def rack_profile():
    """Conjugate oak rack cut from the swept boundary of the actual cuboid teeth.

    Each small horizontal tread stays below the pinion throughout one rolling
    pitch. Sampling error is measured separately, not hidden by a gear exclusion.
    """
    root = (1.1-.28)*.9238795325
    bins = 16
    tops = np.full(bins, np.inf)
    bounds = np.linspace(-RACK_PITCH/2, RACK_PITCH/2, bins+1)
    for phase in np.linspace(0, RACK_PITCH, 721):
        angle = -phase/RACK_RADIUS
        for tooth in range(12):
            a = angle+radians(tooth*30)
            c, s = cos(a), sin(a)
            polygon = [(x*c-y*s+phase, x*s+y*c) for x, y in
                       ((-.13253, root-.06), (.13253, root-.06), (.13253, 1.22), (-.13253, 1.22))]
            for shift in range(-3, 4):
                points = [(x-shift*RACK_PITCH, y) for x, y in polygon]
                lo, hi = min(p[0] for p in points), max(p[0] for p in points)
                for i, (left, right) in enumerate(zip(bounds, bounds[1:])):
                    if right < lo or left > hi: continue
                    clipped = clip_x(clip_x(points, left, True), right, False)
                    if clipped: tops[i] = min(tops[i], *(p[1] for p in clipped))
    return tuple((float(a), float(b), float(h)-.002) for a, b, h in zip(bounds, bounds[1:], tops))


def clip_x(polygon, edge, above):
    result = []
    for a, b in zip(polygon, polygon[1:]+polygon[:1]):
        ia, ib = (a[0] >= edge, b[0] >= edge) if above else (a[0] <= edge, b[0] <= edge)
        if ia: result.append(a)
        if ia != ib:
            t = (edge-a[0])/(b[0]-a[0])
            result.append((edge, a[1]+t*(b[1]-a[1])))
    return result


@lru_cache(maxsize=4096)
def nose_brake_contact(angle):
    boundary = 0.
    for i in range(8):
        c, s = cos(radians(angle+i*45)), sin(radians(angle+i*45))
        polygon = [(x*c-y*s, x*s+y*c) for x, y in
                   ((-.48*.41422, .145), (.48*.41422, .145), (.48*.41422, .48), (-.48*.41422, .48))]
        clipped = clip_x(clip_x([(y, x) for x, y in polygon], -.06, True), .06, False)
        if clipped: boundary = max(boundary, *(p[1] for p in clipped))
    return boundary


def make_frame_and_sockets(d):
    # A completely new linear bed replaces the previous triangular gearbox and archive.
    for x, side in ((-10.5, 'left'), (10.5, 'right')):
        d.box(f'c-{side}-bed-post', (16+x-.3, 3, 9.7), (16+x+.3, 9.1, 10.3))
        d.box(f'c-{side}-bed-cap', (16+x-.45, 9.1, 9.55), (16+x+.45, 9.4, 10.45))
    bed = d.pivot('c-socket-bed', (0, ROW_Y, 0), parent=d.desk)
    d.box('c-front-bed-beam', (-10.5, -.9, 6.0), (10.5, -.5, 6.4), parent=bed)
    for side, x in (('left', -10.5), ('right', 10.5)):
        d.box(f'c-{side}-longitudinal-bed', (x-.2, -.8, 6.0), (x+.2, -.4, 12.35), parent=bed)
        d.join(f'c-{side}-longitudinal-bed', 'c-front-bed-beam', 'Longitudinal oak rail lapped into the socket crossbeam', .41)
        d.interface([f'c-{side}-longitudinal-bed'], [f'c-{side}-bed-post', f'c-{side}-bed-cap'], 'Inclined linear bed seated on its own vertical oak foot', .65)
    for axis, x in CENTRES.items():
        fixed = d.pivot(f'c-{axis}-socket', (x, ROW_Y, 0), parent=d.desk)
        output = d.pivot(f'c-{axis}-output', (0, 0, 0), parent=fixed)
        level = 1.9+list(CENTRES).index(axis)*.9
        d.box(f'c-{axis}-shaft', (-.12, -.12, level-.12), (.12, .12, 6.98), d.bronze, parent=output)
        d.annulus(f'c-{axis}-belt-wheel', .12, .65, level-.1, level+.1, parent=output)
        d.interface([f'c-{axis}-shaft'], ring(f'c-{axis}-belt-wheel'), 'Direct pulley keyed to its own retained shaft', .06)
        for label, z in (('front', level+.35), ('rear', 6.3)):
            d.square_tube(f'c-{axis}-bearing-{label}', .21, .4, z, z+.3, parent=fixed)
            d.annulus(f'c-{axis}-journal-{label}', .12, .19, z, z+.3, parent=output)
            d.interface([f'c-{axis}-shaft'], ring(f'c-{axis}-journal-{label}'), 'Round journal keyed to this direct shaft', .06)
            for side, xx in (('left', -.95), ('right', .4)):
                d.box(f'c-{axis}-{label}-{side}-bridge', (xx, -.2, z), (xx+.55, .2, z+.3), parent=fixed)
        for label, z in (('front', 6.25), ('rear', 6.6)):
            d.annulus(f'c-{axis}-thrust-{label}', .12, .43, z, z+.05, parent=output)
            d.interface([f'c-{axis}-shaft'], ring(f'c-{axis}-thrust-{label}'), 'Two collars retain each output in its rear journal', .06)
        for side, xx in (('left', -1.1), ('right', .9)):
            d.box(f'c-{axis}-{side}-cheek', (xx, -.2, level+.35), (xx+.2, .2, 6.6), parent=fixed)
            d.box(f'c-{axis}-{side}-bed-tenon', (xx, -.7, 6.0), (xx+.2, -.2, 6.4), parent=fixed)
            d.join(f'c-{axis}-{side}-bed-tenon', 'c-front-bed-beam', 'Socket cartridge tenon seated in the common linear oak bed', .3)
            for label in ('front', 'rear'):
                d.join(f'c-{axis}-{label}-{side}-bridge', f'c-{axis}-{side}-cheek', 'Bearing bridge lapped into its own oak cheek', .31)
        # Square female socket: no free gear, reduction wheel or lower selector bank.
        d.square_tube(f'c-{axis}-female-key', .205, .36, 7.0, 7.4, parent=output)
        d.annulus(f'c-{axis}-socket-boss', .12, .4, 6.85, 7.0, parent=output)
        d.interface([f'c-{axis}-shaft'], ring(f'c-{axis}-socket-boss'), 'Socket boss keyed onto the continuous output shaft', .06)
        d.interface(tube(f'c-{axis}-female-key'), ring(f'c-{axis}-socket-boss'), 'Replaceable square socket retained in its shaft boss', .08)
        length = hypot(x, arm.SHOULDER[1]-ROW_Y)
        angle = degrees(atan2(arm.SHOULDER[1]-ROW_Y, -x))
        base = d.pivot(f'{axis}-power-belt-base', (x, ROW_Y, 0), (0, 0, angle), parent=d.desk)
        d.belt(f'{axis}-power-belt', length, .704, level, parent=base)
        for end, pulley in (('start', f'c-{axis}-belt-wheel'), ('end', f'{axis}-input-wheel')):
            d.interface(ring(pulley), [f'{axis}-power-belt-{end}-bend-{i}' for i in range(8)], 'Its own direct leather belt against its own pulley facets', .014)
            d.interface(ring(pulley), [f'{axis}-power-belt-stitch'], 'Leather seam at the same material speed as its own pulley', .014)


def make_gang(d):
    first = len(d.shape.elements)
    # One explicit A-to-B coupling is required by the accepted folded-arm swing.
    # It is separate from selecting power: only a parked head at socket A can press its bar.
    aout = ElementRef(d.shape.id, 'c-a-output')
    bfixed = ElementRef(d.shape.id, 'c-b-socket')
    bout = ElementRef(d.shape.id, 'c-b-output')
    d.annulus('c-gang-a-wheel', .12, .65, 5.9, 6.1, parent=aout)
    free = d.pivot('c-gang-b-free', (0, 0, 6), parent=bfixed)
    d.annulus('c-gang-b-wheel', .28, .65, -.1, .1, parent=free)
    d.annulus('c-gang-journal', .12, .255, 5.9, 6.1, parent=bout)
    for label, z in (('front', 5.85), ('rear', 6.1)):
        d.annulus(f'c-gang-thrust-{label}', .12, .32, z, z+.05, parent=bout)
        d.interface(['c-b-shaft'], ring(f'c-gang-thrust-{label}'), 'Free coupled-swing pulley retained on both sides of its B-shaft journal', .06)
    d.interface(['c-a-shaft'], ring('c-gang-a-wheel'), 'Coupled-swing belt wheel keyed onto A', .06)
    d.interface(['c-b-shaft'], ring('c-gang-journal'), 'Free gang wheel rides on its own B-shaft journal', .06)
    belt = d.pivot('c-gang-belt-base', (-7, ROW_Y, 0), parent=d.desk)
    d.belt('c-gang-belt', 7, .704, 6, parent=belt)
    for end, pulley in (('start', 'c-gang-a-wheel'), ('end', 'c-gang-b-wheel')):
        d.interface(ring(pulley), [f'c-gang-belt-{end}-bend-{i}' for i in range(8)], 'Coupled-swing leather belt against its own pulley', .014)
        d.interface(ring(pulley), ['c-gang-belt-stitch'], 'Moving gang-belt seam against its own pulley', .014)
    collar = d.pivot('c-gang-collar', (0, 0, 6.42), parent=bout)
    d.annulus('c-gang-face', .35, .6, -.12, .02, parent=collar)
    d.square_tube('c-gang-key-sleeve', .12, .19, -.02, .26, parent=collar)
    d.annulus('c-gang-web', .12, .4, -.02, .02, parent=collar)
    d.interface(['c-b-shaft'], ring('c-gang-web'), 'Sliding gang collar stays keyed to B', .06)
    d.interface(tube('c-gang-key-sleeve'), ring('c-gang-web'), 'Gang sleeve keyed to its friction face', .08)
    d.interface(ring('c-gang-face'), ring('c-gang-web'), 'Gang web and face are one stepped collar', .04)
    fork = d.pivot('c-gang-fork', (0, ROW_Y, 0), parent=d.desk)
    d.box('c-gang-pushbar', (-5.9, 1.5, 5.65), (-.85, 1.6, 5.75), d.bronze, parent=fork)
    d.box('c-gang-fork-stem', (-.95, .25, 5.65), (-.85, 1.6, 5.75), d.bronze, parent=fork)
    d.box('c-gang-fork-hook', (-1.2, .25, 5.65), (-.85, .35, 6.62), d.bronze, parent=fork)
    d.box('c-gang-fork-back', (-1.2, -.35, 6.58), (-1.1, .35, 6.62), d.brass, parent=fork)
    for side, y in (('near', -.35), ('far', .25)):
        d.box(f'c-gang-fork-{side}', (-1.1, y, 6.56), (-.55, y+.1, 6.64), d.brass, parent=fork)
    for side, z in (('near', .10), ('far', .22)):
        d.annulus(f'c-gang-groove-{side}', .19, .7, z, z+.04, parent=collar)
        d.interface(tube('c-gang-key-sleeve'), ring(f'c-gang-groove-{side}'), 'Fork groove lips retained on the B gang sleeve', .08)
    d.join('c-gang-pushbar', 'c-gang-fork-stem', 'Rigid end of the A-station gang pushbar', .1)
    d.interface(['c-gang-fork-stem', 'c-gang-fork-back'], ['c-gang-fork-hook'], 'Guided crossbar carries its rigid return hook and fork', .1)
    d.interface(['c-gang-fork-back'], ['c-gang-fork-near', 'c-gang-fork-far'], 'Both fork tines seated in their own crossbar', .1)
    d.join('c-gang-fork-hook', 'c-gang-fork-far', 'Gang return hook seated against its outer fork tine', .1)
    # The existing upper B brake holds the shaft while this light selector releases.
    for i, x in enumerate((-5.8, -1.2)):
        guide = d.pivot(f'c-gang-guide-{i}', (x, ROW_Y+1.55, 0), parent=d.desk)
        d.square_tube(f'c-gang-slide-{i}', .055, .13, 5.2, 5.45, parent=guide)
        stem = d.pivot(f'c-gang-pushrod-{i}-axis', (x, 1.55, 0), parent=fork)
        d.box(f'c-gang-pushrod-{i}', (-.05, -.05, 5), (.05, .05, 5.65), d.bronze, parent=stem)
        d.join(f'c-gang-pushrod-{i}', 'c-gang-pushbar', 'Retained gang pushrod fixed to its crossbar', .1)
        d.square_tube(f'c-gang-return-stop-{i}', .055, .14, 5.75, 5.8, parent=guide)
        if i == 1:
            d.box(f'c-gang-guide-stand-{i}', (x-.2, ROW_Y-.6, 5.2), (x+.2, ROW_Y+.2, 5.8), parent=d.desk)
            d.box(f'c-gang-guide-upper-{i}', (x-.2, ROW_Y+.4, 5.2), (x+.2, ROW_Y+1.42, 5.8), parent=d.desk)
            d.box(f'c-gang-guide-front-{i}', (x-.2, ROW_Y-.6, 5), (x+.2, ROW_Y+1.42, 5.2), parent=d.desk)
            d.interface([f'c-gang-guide-front-{i}'], [f'c-gang-guide-stand-{i}', f'c-gang-guide-upper-{i}'], 'Front brace joins the two sides of the open gang-fork passage', .21)
        else:
            d.box(f'c-gang-guide-stand-{i}', (x-.2, ROW_Y-.6, 5.2), (x+.2, ROW_Y+1.42, 5.8), parent=d.desk)
        d.box(f'c-gang-guide-foot-{i}', (x-.2, ROW_Y-.7, 5.8), (x+.2, ROW_Y-.5, 7.5), parent=d.desk)
        d.join(f'c-gang-guide-stand-{i}', 'c-a-right-cheek' if i == 0 else 'c-b-left-cheek', 'Gang-guide oak stand lapped into its adjacent shaft cheek', .21)
        if i == 1: d.join('c-gang-guide-front-1', 'c-b-left-cheek', 'Front guide brace seated in the B cartridge cheek', .11)
        d.interface([f'c-gang-guide-upper-{i}' if i == 1 else f'c-gang-guide-stand-{i}'], tube(f'c-gang-return-stop-{i}'), 'Return stop pressed into its own oak guide stand', .011)
    for i in range(first, len(d.shape.elements)):
        e = d.shape.elements[i]
        if e.parent and not e.parent.startswith('c-gang'):
            delta = Vec3(0, 0, -1.5)
            d.shape.elements[i] = replace(e, from_=e.from_+delta, to=e.to+delta,
                rotation_origin=e.rotation_origin+delta if e.rotation_origin else None)


def make_carriage(d):
    # The trolley carries two offset auxiliary shafts. This keeps the cam,
    # walking gear and their small clutches clear of the sliding source hub.
    track = d.pivot('c-track', (0, ROW_Y, 0), parent=d.desk)
    for side, y in (('lower', -4.), ('upper', 3.2)):
        d.box(f'c-{side}-rail', (-11, y-.15, 11), (11, y+.15, 11.35), parent=track)
    for side, x in (('left', -10.5), ('right', 10.5)):
        d.box(f'c-{side}-rail-tie', (x-.25, -4.15, 11), (x+.25, 3.35, 11.35), parent=track)
        d.interface([f'c-{side}-rail-tie'], ['c-lower-rail', 'c-upper-rail', f'c-{side}-longitudinal-bed'],
                    'Oak runner tie seated on its own bed cheek', .46)
        d.interface([f'c-{side}-rail-tie'], [f'c-{side}-bed-post', f'c-{side}-bed-cap'],
                    'Runner end seated in the fixed oak bed foot', .55)
    for period in range(-3, 31):
        for i, (left, right, top) in enumerate(rack_profile()):
            x = -8.8+period*RACK_PITCH
            if x+left < -10.5 or x+right > 8.2: continue
            d.box(f'c-rack-tread-{period+3}-{i}', (x+left, -3.1, 11.35),
                  (x+right, top-1.3, 11.65), parent=track)
    d.box('c-rack-backbone', (-10.5, -3.3, 11.0), (8.2, -3.1, 11.65), parent=track)
    d.join('c-rack-backbone', 'c-lower-rail', 'Rack backing is seated on the lower oak runner', .36)
    d.join('c-rack-backbone', 'c-left-rail-tie', 'Fixed rack backing seats in the end tie', .3)
    for i, x in enumerate((-8., -2., 4.)):
        d.box(f'c-rack-front-bearer-{i}', (x-.2, -4., 10.7), (x+.2, -3.1, 11.), parent=track)
        d.interface([f'c-rack-front-bearer-{i}'], ['c-rack-backbone', 'c-lower-rail'], 'Fixed front crossbearer supports the rack clear of the sliding runner', .01)
    carriage = d.pivot('c-carriage', (0, ROW_Y, 0), parent=d.desk)
    for side, y in (('lower', -4.), ('upper', 3.2)):
        d.box(f'c-{side}-runner', (-1.3, y-.15, 11.35), (1.3, y+.15, 11.5), d.bronze, parent=carriage)
        for edge, yy in (('front', y-.25), ('back', y+.15)):
            d.box(f'c-{side}-runner-{edge}', (-1.3, yy, 11), (1.3, yy+.1, 11.5), d.bronze, parent=carriage)
        d.box(f'c-{side}-trolley-upright', (-.18, y-.15, 11.5), (.18, y+.15, 14.6), parent=carriage)
        d.box(f'c-{side}-rear-rib', (-.18, y if y < 0 else .4, 14.3),
              (.18, -.4 if y < 0 else y, 14.6), parent=carriage)
        d.join(f'c-{side}-rear-rib', f'c-{side}-trolley-upright', 'Rear trolley crosshead laps its own upright', .31)
    source = d.pivot('c-source-axis', (0, 0, 0), parent=carriage)
    d.square_tube('c-source-shaft', .09, .12, 9.3, 14.65, parent=source)
    for label, z in (('front', 13.5), ('rear', 14.3)):
        d.square_tube(f'c-source-bearing-{label}', .21, .4, z, z+.3, parent=carriage)
        d.annulus(f'c-source-journal-{label}', .13, .19, z, z+.3, parent=source)
        d.interface(tube('c-source-shaft'), ring(f'c-source-journal-{label}'), 'Round source journal keyed to its retained shaft', .06)
        for end, zz in (('near', z-.05), ('far', z+.3)):
            d.annulus(f'c-source-thrust-{label}-{end}', .13, .44, zz, zz+.05, parent=source)
            d.interface(tube('c-source-shaft'), ring(f'c-source-thrust-{label}-{end}'), 'Source spindle axial retaining collar', .06)
    d.box('c-source-front-bearing-arm', (-.18, .4, 13.5), (.18, 3.6, 13.8), parent=carriage)
    d.box('c-source-front-upright', (-.18, 3.4, 11.5), (.18, 3.6, 14.5), parent=carriage)
    d.box('c-lower-outboard-upright', (-.18, -3.6, 11.5), (.18, -3.4, 14.5), parent=carriage)
    d.box('c-lower-support-beam', (-2.7, -3.6, 14.35), (2.7, -3.4, 14.5), parent=carriage)
    d.box('c-lower-outrigger-foot', (-.3, -3.85, 11.35), (.3, -3.4, 11.5), parent=carriage)
    d.join('c-lower-outrigger-foot', 'c-lower-runner-back', 'Lower outboard upright seats on its own trolley runner', .16)
    d.join('c-lower-support-beam', 'c-lower-outboard-upright', 'Lower selector frame carried by its own outboard upright', .16)
    d.interface(['c-lower-outboard-upright', 'c-lower-support-beam'], ['c-lower-rear-rib'], 'Lower outboard frame lapped into the rear trolley crosshead', .21)
    d.join('c-lower-outboard-upright', 'c-lower-runner-front', 'Lower outboard frame seated on the trolley runner cheek', .051)
    d.box('c-outboard-support-beam', (-2.7, 3.4, 14.35), (2.7, 3.6, 14.5), parent=carriage)
    d.join('c-outboard-support-beam', 'c-source-front-upright', 'Source bearing upright lapped into the outboard support beam', .15)
    d.join('c-source-front-bearing-arm', 'c-source-front-upright', 'Front bearing support reacts into the upper trolley runner', .3)
    d.join('c-source-front-bearing-arm', 'c-upper-trolley-upright', 'Front source bearing arm lapped into the upper trolley upright', .37)
    d.join('c-source-front-upright', 'c-upper-runner-back', 'Source bearing frame fixed to its outboard runner cheek', .051)
    head = d.pivot('c-moving-head', (0, 0, 0), parent=carriage)
    rotor = d.pivot('c-moving-source-rotor', (0, 0, 0), parent=head)
    wheel = d.pivot('c-temporal-wheel-position', (0, 0, 8.2), parent=rotor)
    temporal_wheel(d, 'c-temporal', wheel, 1.85)
    d.interface(['c-temporal-hub'], tube('c-source-shaft'), 'Temporal hub slides on its square retained source spindle', .53)
    d.box('c-nose-drive-shaft', (-.09, -.09, 7.0), (.09, .09, 12.3), d.bronze, parent=rotor)
    d.join('c-nose-drive-shaft', 'c-temporal-hub', 'Telescoping nose spindle keyed inside the temporal hub', .53)
    d.annulus('c-wheel-neck', .12, .18, 7.84, 7.94, parent=rotor)
    d.annulus('c-wheel-front-retainer', .12, .55, 7.84, 7.88, parent=rotor)
    d.interface(ring('c-wheel-neck'), ring('c-wheel-front-retainer'), 'Neck and axial shoulder form one keyed source hub', .06)
    d.interface(tube('c-source-shaft'), ring('c-wheel-neck')+ring('c-wheel-front-retainer'), 'Sliding source hub and its retained thrust neck', .06)
    d.interface(['c-nose-drive-shaft'], ring('c-wheel-neck')+ring('c-wheel-front-retainer'), 'Wheel thrust neck keyed to the telescoping nose spindle', .05)
    d.annulus('c-wheel-head-housing', .2, .55, 7.88, 7.94, parent=head)
    for side, x in (('left', -2.9), ('right', 2.9)):
        d.box(f'c-head-guide-{side}', (x-.1, 2.8, 7.8), (x+.1, 3., 14.3), d.bronze, parent=carriage)
        column_x = -2.70 if x < 0 else 2.70
        d.box(f'c-head-outer-column-{side}', (column_x-.08, 2.8, 7.65), (column_x+.08, 3., 9.56), d.brass, parent=head)
        shoe = d.pivot(f'c-head-shoe-{side}-axis', (x, 2.9, 0), parent=head)
        d.square_tube(f'c-head-shoe-{side}', .105, .14, 7.5, 12.1, parent=shoe)
        d.interface([f'c-head-outer-column-{side}'], tube(f'c-head-shoe-{side}'), 'Moving outer column seated in its own open guide shoe', .1)
    d.box('c-guide-rear-beam', (-3.1, 2.8, 14.3), (3.1, 3., 14.5), parent=carriage)
    d.join('c-guide-rear-beam', 'c-upper-rear-rib', 'Retained head guide rods fixed to the rear trolley crosshead', .3)
    d.box('c-head-front-crossbar', (-2.78, 2.7, 7.5), (2.78, 2.9, 7.65), d.brass, parent=head)
    d.box('c-head-rear-crossbar', (-2.78, 2.7, 9.5), (2.78, 2.9, 9.56), d.brass, parent=head)
    d.box('c-head-wheel-crossbar', (-2.78, 2.7, 7.88), (2.78, 2.9, 7.94), d.brass, parent=head)
    for side in ('left', 'right'):
        d.interface([f'c-head-outer-column-{side}', 'c-head-front-crossbar', 'c-head-rear-crossbar'], tube(f'c-head-shoe-{side}'), 'Rigid head frame seated in its own long open guide shoe', .1)
        d.join(f'c-head-outer-column-{side}', 'c-head-rear-crossbar', 'Rear crossbar seated on its own outer head column', .061)
    d.box('c-wheel-housing-arm', (-.08, .55, 7.88), (.08, 2.9, 7.94), d.brass, parent=head)
    d.interface(['c-wheel-housing-arm'], ring('c-wheel-head-housing')+['c-head-wheel-crossbar'], 'Wheel thrust housing retained by its own head frame', .1)
    for side in ('left', 'right'):
        d.join(f'c-head-outer-column-{side}', 'c-head-wheel-crossbar', 'Source-wheel thrust crossbar retained on the outer head column', .1)
        d.interface(['c-head-wheel-crossbar'], tube(f'c-head-shoe-{side}'), 'Thrust crossbar seated in its own open head guide shoe', .03)
    # A free, retained square nose can stay aligned while the source turns its cam.
    plug = d.pivot('c-drive-plug', (0, 0, 0), parent=head)
    d.square_tube('c-square-male-key', .145, .2, 6.97, 7.5, parent=plug)
    d.annulus('c-drive-key-head', .145, .48, 7.5, 7.6, parent=plug)
    d.interface(tube('c-square-male-key'), ring('c-drive-key-head'), 'Male square drive fixed to its free nose hub', .1)
    d.annulus('c-nose-housing', .53, .62, 7.5, 7.6, parent=head)
    remove_parts(d, {'c-nose-housing-6'})
    d.annulus('c-nose-front-stop', .29, .62, 7.45, 7.5, parent=head)
    d.annulus('c-nose-rear-stop', .29, .35, 7.6, 7.65, parent=head)
    d.box('c-nose-housing-arm', (-.08, .62, 7.5), (.08, 2.9, 7.6), d.brass, parent=head)
    d.interface(['c-nose-housing-arm'], [n for n in ring('c-nose-housing') if n != 'c-nose-housing-6']+ring('c-nose-front-stop')+['c-head-front-crossbar'], 'Free drive nose retained in the front head frame', .1)
    d.annulus('c-nose-source-journal', .09, .13, 7., 7.65, parent=rotor)
    d.interface(['c-nose-drive-shaft'], ring('c-nose-source-journal'), 'Nose journal keyed to its telescoping spindle', .04)
    clutch = d.pivot('c-output-clutch', (0, 0, 7.71), parent=rotor)
    d.annulus('c-output-clutch-face', .4, .6, -.03, .03, parent=clutch)
    d.annulus('c-output-clutch-key', .09, .25, .03, .11, parent=clutch)
    d.interface(['c-nose-drive-shaft']+ring('c-nose-source-journal'), ring('c-output-clutch-key'), 'Nose collar slides on its keyed telescoping spindle', .1)
    make_fork(d, 'c-output', 7.71, .6, head, clutch)
    brake = d.pivot('c-nose-brake', (0, 0, 0), parent=head)
    d.box('c-nose-brake-lining', (.48, -.06, 7.52), (.515, .06, 7.58), d.leather, parent=brake)
    d.box('c-nose-brake-back', (.515, -.06, 7.52), (.61, .06, 7.58), d.brass, parent=brake)
    d.box('c-nose-brake-stem', (.61, -.02, 7.53), (1.1, .02, 7.57), d.bronze, parent=brake)
    d.join('c-nose-brake-stem', 'c-nose-brake-back', 'Brake shoe seated on its retained radial control stem', .04)
    brake_guide = d.pivot('c-nose-brake-guide-axis', (0, 0, 7.55), (0, 90, 0), parent=head)
    d.square_tube('c-nose-brake-guide', .025, .07, .85, 1.0, parent=brake_guide)
    d.box('c-nose-brake-support', (.85, .07, 7.48), (1.0, 2.9, 7.62), d.brass, parent=head)
    d.join('c-nose-brake-support', 'c-head-front-crossbar', 'Radial nose brake reacts into the front head frame', .15)
    # One offset shaft operates the withdrawal cam; another operates the walking rack.
    cam_axis = make_auxiliary(d, carriage, source, 'cam', (1.7, 1.4), 12.9, 10.0, 12.25)
    walk_axis = make_auxiliary(d, carriage, source, 'rack', (-1.8, -1.3), 13.2, 10.7, 12.5)
    walk = d.pivot('c-walk-gear-position', (0, 0, 11.5), parent=walk_axis)
    pinion(d, walk)
    make_face_cam(d, cam_axis, head)
    # Only socket A has this gang actuator. Withdrawn transit clears its crossbar.
    plunger = d.pivot('c-gang-plunger', (0, 0, 0), parent=head)
    d.box('c-gang-actuator-nose', (1.5, 1.5, 4.05-head_offset(0)), (1.6, 1.6, 7.0), d.bronze, parent=plunger)
    d.box('c-gang-nose-root', (-.05, 1.5, 7.0), (1.6, 1.6, 7.15), d.bronze, parent=plunger)
    d.box('c-gang-nose-return', (-.05, 1.5, 7.15), (.05, 1.6, 7.4), d.bronze, parent=plunger)
    slide = d.pivot('c-gang-plunger-guide-axis', (0, 1.55, 0), parent=head)
    d.square_tube('c-gang-plunger-guide', .055, .09, 7.2, 7.45, parent=slide)
    d.box('c-gang-plunger-guide-tab', (-.12, 1.45, 7.45), (-.07, 1.65, 7.5), d.brass, parent=head)
    d.join('c-gang-actuator-nose', 'c-gang-nose-root', 'Moving source nose presses the A-only coupling bar', .1)
    d.join('c-gang-nose-root', 'c-gang-nose-return', 'Short retained slide lets the A-only plunger absorb face-cam relief', .1)
    d.join('c-gang-plunger-guide-tab', 'c-nose-housing-arm', 'Gang plunger guide retained on the front head frame', .1)


def make_fork(d, name, z, radius, fixed, collar):
    compact = name == 'c-output'
    for label, zz in (('near', .03 if compact else .04), ('far', .09 if compact else .15)):
        d.annulus(f'{name}-fork-groove-{label}', .25, radius+.06, zz, zz+(.02 if compact else .03), parent=collar)
        d.interface(ring(f'{name}-fork-groove-{label}'), ring(f'{name}-clutch-key'), 'Fork groove lip retained on its own keyed clutch sleeve', .08)
    fork = d.pivot(f'{name}-fork', (0, 0, z), parent=fixed)
    sign = -1 if name == 'c-rack' else 1
    def bar(suffix, lo, hi, material):
        a, b = sorted((sign*lo[0], sign*hi[0]))
        d.box(f'{name}-{suffix}', (a, lo[1], lo[2]), (b, hi[1], hi[2]), material, parent=fork)
    bar('fork-tine', (-radius-.2, -.12, .05 if compact else .07), (-radius+.03, .12, .09 if compact else .15), d.brass)
    bar('fork-back', (-radius-.5, -.04, .05 if compact else .07), (-radius-.15, .04, .09 if compact else .15), d.brass)
    bar('selector-stem', (-radius-.5, -.04, .04), (-radius-.4, .04, .25 if compact else .4), d.bronze)
    d.interface([f'{name}-fork-back'], [f'{name}-fork-tine', f'{name}-selector-stem'], 'Guided low-force selector fork and retained stem', .08)
    gx = sign*(-radius-.45)
    guide = d.pivot(f'{name}-selector-guide-axis', (gx, 0, z), parent=fixed)
    d.square_tube(f'{name}-selector-guide', .055, .1, .12 if compact else .2, .17 if compact else .3, parent=guide)
    top = 2.9 if compact else 3.6-(1.4 if name == 'c-cam' else -1.3)
    bottom_y, top_y = (-2.3, -.1) if name == 'c-rack' else (.1, top)
    d.box(f'{name}-selector-support', (gx-.1, bottom_y, z+.12 if compact else z+.2), (gx+.1, top_y, z+.17 if compact else z+.3), d.brass, parent=fixed)
    if compact:
        d.join(f'{name}-selector-support', 'c-head-wheel-crossbar', 'Source output selector reacts into the wheel thrust crossbar', .11)
    else:
        yy = 1.4 if name == 'c-cam' else -1.3
        y0, y1 = (-3.6-yy, -3.4-yy) if name == 'c-rack' else (3.4-yy, 3.6-yy)
        d.box(f'{name}-selector-return', (gx-.1, y0, z+.3), (gx+.1, y1, 14.5), parent=fixed)
        d.join(f'{name}-selector-return', 'c-lower-support-beam' if name == 'c-rack' else 'c-outboard-support-beam', 'Auxiliary selector retained on its outboard trolley beam', .16)
        if name == 'c-cam':
            d.interface([f'{name}-selector-support', f'{name}-selector-return'], ['c-cam-outboard-return'], 'Cam selector fitting seated on its own oak bearing frame', .06)


def make_auxiliary(d, carriage, source, name, xy, belt_z, front_z, rear_z):
    x, y = xy
    fixed = d.pivot(f'c-{name}-axis', (x, y, 0), parent=carriage)
    output = d.pivot('c-withdrawal-cam' if name == 'cam' else 'c-walk-pinion', (0, 0, 0), parent=fixed)
    d.box(f'c-{name}-shaft', (-.12, -.12, front_z-.1), (.12, .12, belt_z+.6), d.bronze, parent=output)
    for label, z in (('front', front_z), ('rear', rear_z)):
        d.square_tube(f'c-{name}-bearing-{label}', .21, .4, z, z+.25, parent=fixed)
        d.annulus(f'c-{name}-journal-{label}', .12, .19, z, z+.25, parent=output)
        d.interface([f'c-{name}-shaft'], ring(f'c-{name}-journal-{label}'), 'Auxiliary shaft journal keyed to its own axle', .06)
        for end, zz in (('near', z-.05), ('far', z+.25)):
            d.annulus(f'c-{name}-thrust-{label}-{end}', .12, .44, zz, zz+.05, parent=output)
            d.interface([f'c-{name}-shaft'], ring(f'c-{name}-thrust-{label}-{end}'), 'Auxiliary shaft axial retention', .06)
    # A bed below the complete rotation envelope carries two separate pedestals.
    low, high = (1.35, 1.6) if name == 'rack' else (-1.6, -1.35)
    d.box(f'c-{name}-bearing-bed', (-.9, low, front_z), (.9, high, rear_z+.25), parent=fixed)
    for label, z in (('front', front_z), ('rear', rear_z)):
        d.box(f'c-{name}-bearing-pedestal-{label}', (-.2, .4 if name == 'rack' else -1.35, z), (.2, 1.35 if name == 'rack' else -.4, z+.25), parent=fixed)
    post0, post1 = (-1., -.6) if name == 'cam' else (.6, 1.)
    d.box(f'c-{name}-outboard-post', (post0, low, rear_z), (post1, 3.6-y, rear_z+.25), parent=fixed)
    d.box(f'c-{name}-outboard-return', (post0, 3.4-y, rear_z+.25), (post1, 3.6-y, 14.5), parent=fixed)
    d.interface([f'c-{name}-bearing-bed'], [f'c-{name}-bearing-pedestal-front', f'c-{name}-bearing-pedestal-rear', f'c-{name}-outboard-post'], 'Own bearing pedestals seated on their low oak bed', .26)
    d.join(f'c-{name}-outboard-return', 'c-outboard-support-beam', 'Auxiliary shaft bed reacts through the outboard trolley frame', .16)
    d.join(f'c-{name}-outboard-return', 'c-upper-runner-back', 'Auxiliary bed attaches to the outboard runner frame', .11)
    free = d.pivot(f'c-{name}-input', (0, 0, belt_z), parent=fixed)
    d.annulus(f'c-{name}-input-wheel', .28, .6, -.1, .1, parent=free)
    d.annulus(f'c-{name}-free-journal', .12, .255, belt_z-.1, belt_z+.1, parent=output)
    for side, z in (('front', belt_z-.15), ('rear', belt_z+.1)):
        d.annulus(f'c-{name}-free-thrust-{side}', .12, .36, z, z+.05, parent=output)
        d.interface([f'c-{name}-shaft'], ring(f'c-{name}-free-thrust-{side}'), 'Free input pulley captured on its own output shaft', .06)
    d.interface([f'c-{name}-shaft'], ring(f'c-{name}-free-journal'), 'Free input-pulley journal keyed to the auxiliary shaft', .06)
    d.annulus(f'c-{name}-source-wheel', .13, .6, belt_z-.1, belt_z+.1, parent=source)
    d.interface(tube('c-source-shaft'), ring(f'c-{name}-source-wheel'), 'Constant-length branch belt driven directly by the source axle', .06)
    length = hypot(x, y)
    belt = d.pivot(f'c-{name}-branch-belt-base', (0, 0, 0), (0, 0, degrees(atan2(y, x))), parent=carriage)
    d.belt(f'c-{name}-branch-belt', length, .65, belt_z, parent=belt)
    for end, pulley in (('start', f'c-{name}-source-wheel'), ('end', f'c-{name}-input-wheel')):
        d.interface(ring(pulley), [f'c-{name}-branch-belt-{end}-bend-{i}' for i in range(8)], 'Own leather branch belt against its own faceted pulley', .014)
        d.interface(ring(pulley), [f'c-{name}-branch-belt-stitch'], 'Branch-belt seam follows its own pulley surface', .014)
    clutch_z = belt_z+.24
    clutch = d.pivot(f'c-{name}-clutch', (0, 0, clutch_z), parent=output)
    d.annulus(f'c-{name}-clutch-face', .4, .6, -.04, .04, parent=clutch)
    d.annulus(f'c-{name}-clutch-key', .12, .25, .04, .18, parent=clutch)
    d.interface([f'c-{name}-shaft'], ring(f'c-{name}-clutch-key'), 'Auxiliary friction collar keyed to its own output shaft', .06)
    make_fork(d, f'c-{name}', clutch_z, .6, fixed, clutch)
    return output


def make_face_cam(d, output, head):
    # Exact two-times copy of the contact-solved profile, translated off the main axis.
    d.annulus('c-cam-web', .12, 1.08, 11.9, 12.2, parent=output)
    d.interface(['c-cam-shaft'], ring('c-cam-web'), 'Face-cam web keyed onto its retained bronze shaft', .06)
    for i, (theta, h, tilt) in enumerate(arm.cam_facets()):
        orient = d.pivot(f'c-cam-sector-{i}', (0, 0, 0), (0, 0, theta), parent=output)
        z = 10.6+2*h
        d.box(f'c-cam-rise-{i}', (.54, -.11/cos(radians(tilt)), z),
              (1.06, .11/cos(radians(tilt)), z+.2), d.bronze,
              parent=orient, rotation_origin=(.8, 0, z), rotation=(tilt, 0, 0))
        d.box(f'c-cam-rib-{i}', (.6, -.09, z+.2), (1., .09, 12.2), parent=orient)
        d.interface([f'c-cam-rise-{i}', f'c-cam-rib-{i}'], ring('c-cam-web'), 'Own radial face-cam track and web root', .32)
        for j in range(arm.CAM_FRAMES):
            separation = min(abs(i-j), arm.CAM_FRAMES-abs(i-j))
            if separation <= 3:
                if i != j: d.join(f'c-cam-rise-{i}', f'c-cam-rise-{j}', 'Adjacent facets of this continuous face cam', .4)
                d.join(f'c-cam-rise-{i}', f'c-cam-rib-{j}', 'Own track facet seated in its neighboring oak rib', .44)
            if separation == 1: d.join(f'c-cam-rib-{i}', f'c-cam-rib-{j}', 'Adjacent oak cam ribs', .064)
    for side, sign in (('left', -1), ('right', 1)):
        x = 1.7+sign*.8
        d.box(f'c-cam-follower-{side}-stem', (x-.04, 1.37, 9.5), (x+.04, 1.43, 10.4-HEAD_DATUM), d.bronze, parent=head)
        outer_x = .3 if sign < 0 else 3.1
        d.box(f'c-cam-follower-{side}-radial-arm', (min(x, outer_x)-.04, 1.36, 9.5), (max(x, outer_x)+.04, 1.44, 9.65), d.bronze, parent=head)
        d.box(f'c-cam-follower-{side}-outer-arm', (outer_x-.04, 1.4, 9.5), (outer_x+.04, 2.64, 9.65), d.bronze, parent=head)
        d.box(f'c-cam-follower-{side}-return-arm', (min(x, outer_x)-.04, 2.56, 9.5), (max(x, outer_x)+.04, 2.64, 9.65), d.bronze, parent=head)
        d.box(f'c-cam-follower-{side}-arm', (x-.04, 2.6, 9.5), (x+.04, 2.9, 9.65), d.bronze, parent=head)
        chain = ['stem', 'radial-arm', 'outer-arm', 'return-arm', 'arm']
        for a, b in zip(chain, chain[1:]):
            d.join(f'c-cam-follower-{side}-{a}', f'c-cam-follower-{side}-{b}', 'Rigid return yoke routes around the outside of the face cam', .16)
        d.interface([f'c-cam-follower-{side}-arm'], [f'c-cam-follower-{side}-stem', 'c-head-rear-crossbar'], 'Moving head retains its own cam follower', .16)
        for i in range(4):
            toe = f'c-cam-follower-{side}-{i}'
            d.box(toe, (x-TOE_HALF_WIDTH, 1.16, 10.36-HEAD_DATUM-.24*(2**.5-1)), (x+TOE_HALF_WIDTH, 1.64, 10.36-HEAD_DATUM+.24*(2**.5-1)), d.bronze,
                  parent=head, rotation_origin=(x, 1.4, 10.36-HEAD_DATUM), rotation=(i*45, 0, 0))
            d.join(toe, f'c-cam-follower-{side}-stem', 'Rounded toe retained on its own follower stem', .1)
            for j in range(i): d.join(toe, f'c-cam-follower-{side}-{j}', 'Facets of one rounded bronze toe', .17)
            for j in range(arm.CAM_FRAMES):
                for part in ('rise', 'rib'):
                    d.join(toe, f'c-cam-{part}-{j}', 'Scaled contact-solved withdrawal cam interpolation relief', CAM_ALLOWANCE)

def design(state='assembly', *, animate=True):
    d = arm.arm_geometry(state)
    remove = {e.name for e in d.shape.elements if e.name.startswith(('source-', 'engine-cradle-', 'temporal-', 'archive-'))
              or e.name == 'common-input-axle' or any(e.name.startswith(f'{a}-power-belt') or e.name.startswith(f'{a}-source-wheel') for a in CENTRES)}
    remove_parts(d, remove)
    original = list(d.shape.animations)
    make_frame_and_sockets(d); make_gang(d); make_carriage(d)
    if not animate:
        d.shape.animations = []
        return d
    names = {e.name for e in d.shape.elements}
    animations = []
    for animation in original:
        u, v = arm.TARGETS[animation.code.removeprefix('stamp-')]
        reference = {'quantityframes': animation.quantityframes,
            'keyframes': [{'frame': k.frame, 'elements': k.elements} for k in animation.keyframes]}
        keys = []
        for frame in range(duration(u, v)+1):
            st = state_at(frame, u, v)
            upper = arm.drive_state(st['old'], u, v)
            pose = {n: dict(p) for n, p in evaluate_animation(reference, st['old']).items() if n in names}
            for axis, x in CENTRES.items():
                output = upper[axis]-(180 if axis == 'b' else 0)
                pose[f'c-{axis}-output'] = {'rotationZ': output}
                pose[f'{axis}-input-pulley'] = {'rotationZ': output}
                pose[f'{axis}-power-belt-seam'] = arm.belt_pose(hypot(x, arm.SHOULDER[1]-ROW_Y), .744, output*.704/.744)
                # Independent lower feeds make upper clutches permanent capture;
                # the original upper brakes now hold the whole direct shaft.
                pose[f'{axis}-clutch-collar'] = {'offsetZ': .1}
                pose[f'{axis}-selector-fork'] = {'offsetZ': .1}
                if st['transport']:
                    pose[f'{axis}-brake-shoe'] = {'offsetZ': 0}
            pose.update({
                'c-carriage': {'offsetX': st['x']},
                'c-moving-head': {'offsetZ': st['head']},
                'c-source-axis': {'rotationZ': st['theta']},
                'c-moving-source-rotor': {'rotationZ': st['theta']},
                'c-walk-pinion': {'rotationZ': st['rack']},
                'c-withdrawal-cam': {'rotationZ': st['cam']},
                'c-cam-clutch': {'offsetZ': -st['camClutch']},
                'c-cam-fork': {'offsetZ': -st['camClutch']},
                'c-rack-clutch': {'offsetZ': -st['rackClutch']},
                'c-rack-fork': {'offsetZ': -st['rackClutch']},
                'c-cam-input': {'rotationZ': st['theta']},
                'c-rack-input': {'rotationZ': st['theta']},
                'c-drive-plug': {'rotationZ': st['nose']},
                'c-output-clutch': {'offsetZ': -.08*(1-st['plug']/.55)},
                'c-output-fork': {'offsetZ': -.08*(1-st['plug']/.55)},
                'c-nose-brake': {'offsetX': nose_brake_contact(st['nose'])-.48+
                    (.6-nose_brake_contact(st['nose']))*(1-st['plug']/.55)},
                'c-gang-b-free': {'rotationZ': upper['a']},
                'c-gang-collar': {'offsetZ': -gang_at(st)},
                'c-gang-fork': {'offsetZ': -gang_at(st)},
                'c-gang-plunger': {'offsetZ': max(0., head_offset(0)-st['head'])},
                'c-gang-belt-seam': arm.belt_pose(7, .744, upper['a']*.704/.744),
            })
            for kind, xy in (('cam', (1.7, 1.4)), ('rack', (-1.8, -1.3))):
                pose[f'c-{kind}-branch-belt-seam'] = arm.belt_pose(hypot(*xy), .69, st['theta']*.65/.69)
            keys.append(Keyframe(frame, OrderedDict((n, OrderedDict(sorted(p.items()))) for n, p in sorted(pose.items()))))
        animations.append(replace(animation, keyframes=tuple(keys), quantityframes=duration(u, v)+1))
    d.shape.animations = animations
    return d


def build_staging(root):
    root = Path(root).resolve(); stage = root/REVIEW_ROOT/'.current-build'
    stage.resolve().relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    package = ModelPackage('cartography_travelling_source_review')
    assembly = design().shape
    package.shape(assembly, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/assembly.shape.json')
    exposed = design('exposed-mechanism', animate=False).shape
    exposed.animations = assembly.animations
    package.shape(exposed, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/exposed-mechanism.shape.json')
    build_package(package, root, write=True)
    (stage/'.gearwright-review.json').write_bytes(json_bytes({
        'version': 1, 'source': 'graphics/review/cartography_travelling_source.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current', 'candidates': [CANDIDATE],
        'states': ['assembly', 'exposed-mechanism'], 'animations': [f'stamp-{n}' for n in arm.TARGETS],
        'decision': {'status': 'awaiting-maintainer', 'runtimePromotion': False},
        'surface': review.SURFACE, 'sourceSha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
    }))
    (stage/'README.md').write_text(README, encoding='utf-8')
    return stage


README = '''# C — Travelling temporal gear

One cyan temporal gear physically withdraws, walks along two oak runners and
docks directly into three spaced square shaft sockets. The previous lower
gearbox and archive cabinet are removed. There are no three free reduction
wheels or three lower selector cartridges. The accepted map and upper arm remain.

The source gear slides on a retained keyed bronze spindle. Two short 1:1 belts
feed small offset auxiliary shafts. One operates the withdrawal face cam; the
other operates the walking pinion. Their friction collars connect one branch at
a time. The bronze pinion walks along a fixed oak rack. Walking distance and
actual pinion rotation share the same pitch radius.
The pinion is free while the head powers a shaft. The source stops, withdraws its
square key, moves and realigns the key before insertion. Upper brakes hold the
arm throughout transport. No external motor, fuel or second temporal source is used.

At A, the seated head presses a separate coupling bar. A short, constant-length
1:1 belt then carries A to B for the folded-arm swing. At B, that coupling is
released and B alone unfolds the arm. Z drives the stamp. This explicit coupling
preserves the accepted two-input upper mechanism without pretending that one
source can directly occupy two sockets at once.

The upper capture clutches stay latched on these independent shaft feeds. The
upper brakes therefore hold each complete shaft while the travelling source is
elsewhere. A separate retained, braked nose hub keeps its square key aligned
while the temporal gear turns the withdrawal cam. A short sliding plunger at A
absorbs the faceted cam's small low-dwell relief without overdriving the gang bar.

Oak carries rails, bed, bearing cheeks and replaceable rack treads. Bronze carries
journals, keyed shafts and sliding wear surfaces; brass is limited to lightly
loaded forks and crossarms. Leather remains on the belts. The travelling head
uses front/rear support and retained guides. Gravity holds the opposed cam shoes
against the inclined face cam; powered cam travel raises the head when docking.
The temporal controller commands only the small selector strokes and job phases.

The rack is cut from the swept boundary of the actual cuboid pinion teeth. The
withdrawal cam uses twice the accepted upper profile. Its rounded shoes use a
separate exact support solver on those authored cuboids. The new cam permits up
to 0.06 model units of local interpolation relief (0.00375 blocks), measured at
sixteen samples per authored frame. Steady dwells use the exact contact solution.
No complete moving owner or gear pair is excluded. CPU pictures are
diagnostic. Native poses and target contact are checked separately.

This is a review candidate. Runtime assets, block codes and saved data are unchanged.
'''


def audit(step=30, *, rest=False):
    d = design(animate=False)
    compiled = json.loads((Path.cwd()/REVIEW_ROOT/'.current-build'/CANDIDATE/'assembly.shape.json').read_text())
    for key, value in compile_shape(d.shape).items():
        if compiled[key] != value: raise ValueError('Staged shape differs from current geometry')
    return review.audit(step=1e9 if rest else step, targets=('centre',) if rest else None,
        design=d, compiled=compiled,
        drive_frame=lambda f, u, v: state_at(f, u, v)['old'])


def contact_report():
    samples = []
    for direction in (1, -1):
        angles = [90*f/CAM_TIME for f in range(CAM_TIME+1)]
        if direction < 0: angles.reverse()
        heights = [head_offset(a) for a in angles]
        for a, b, ha, hb in zip(angles, angles[1:], heights, heights[1:]):
            for i in range(1, 16):
                t = i/16
                samples.append(ha+(hb-ha)*t-head_offset(a+(b-a)*t))
    return {'samples': len(samples), 'maximumOverlapUnits': max(0., max(samples)),
            'maximumReliefUnits': max(0., -min(samples)), 'allowanceUnits': CAM_ALLOWANCE,
            'normalStrokeUnits': head_offset(90)-head_offset(0),
            'measurement': 'Interpolated translated head against the exact scaled cuboid-cam support solver'}


def rack_report():
    root = (1.1-.28)*.9238795325
    rack = [(period*RACK_PITCH+(a+b)/2, (h-1.8)/2, (b-a)/2, (h+1.8)/2)
            for period in range(-3, 5) for a, b, h in rack_profile()]
    rc = np.array([(a, b) for a, b, _, _ in rack])
    rh = np.array([(a, b) for _, _, a, b in rack])
    overlaps, gaps = [], []
    for x in np.linspace(0, RACK_PITCH, 361):
        nearest = -100.
        for tooth in range(12):
            a = radians(tooth*30)-x/RACK_RADIUS
            c, s = cos(a), sin(a)
            axes = np.array(((c, s), (-s, c)))
            center = np.array((x, 0)) + axes.T @ np.array((0, (root-.06+1.22)/2))
            half = np.array((.13253, (1.22-root+.06)/2))
            tests = np.concatenate((np.eye(2), axes))
            reach = np.abs(tests@axes.T)@half
            other = np.abs(tests)[None, :, :]@rh[:, :, None]
            depth = (reach[None, :]+other[:, :, 0]-np.abs((rc-center)@tests.T)).min(axis=1)
            nearest = max(nearest, float(depth.max()))
        overlaps.append(max(0., nearest)); gaps.append(max(0., -nearest))
    return {'samples': 361, 'pitchRadiusUnits': RACK_RADIUS, 'toothCount': 12,
            'pitchUnits': RACK_PITCH, 'treadsPerPitch': len(rack_profile()),
            'maximumOverlapUnits': max(overlaps), 'maximumSeparationUnits': max(gaps),
            'measurement': 'All four planar SAT axes on the authored pinion teeth and swept-cut rack treads'}


def render(root, game, stage, *, motion=False):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image, ImageSequence
    parser = build_parser(); folder = stage/CANDIDATE
    shape = json.loads((folder/'assembly.shape.json').read_text())
    animation = next(a for a in shape['animations'] if a['code'] == 'stamp-centre')
    # Photoshoot copies the input for every posed frame. Keep only the target
    # shown here; the audited package still carries all six native animations.
    preview_path = folder/'.photoshoot-input.json'
    preview_path.write_bytes(json_bytes({**shape, 'animations': [animation]}))
    seated = [k['frame'] for k in animation['keyframes'] if abs(k['elements']['lift-platform']['offsetZ']-.6) < 1e-6]
    contact = seated[len(seated)//2]
    common = ['--vintage-story', str(game), '--mod', str(root), '--model', str(preview_path),
        '--strict-textures', '--orthographic', '--light-direction', '.6,.7,-1', '--animation', 'stamp-centre']
    run(parser.parse_args([*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
        '--views', 'front-right,front,back,left,right,top', '--frames', '0', '--size', '640x640',
        '--contact-sheet', '--output', str(folder/'assembly-stills')]), root)
    run(parser.parse_args([*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
        '--views', 'front-right', '--frames', str(contact), '--size', '640x640', '--output', str(folder/'stamp-contact')]), root)
    lower = [*common, '--only', 'c-*', '--orthographic-scale', '2.0', '--camera-target', '1,.55,.6']
    phases = timeline(.5, .5); elapsed = 0; ports = {}
    for phase in phases:
        if phase.power and phase.power not in ports: ports[phase.power] = elapsed+phase.frames//2
        elapsed += phase.frames
    run(parser.parse_args([*lower, '--views', 'front-right,back', '--frames', ','.join(map(str, [0, *ports.values()])),
        '--size', '640x640', '--contact-sheet', '--output', str(folder/'drive-detail')]), root)
    if motion:
        total = animation['quantityframes']-1
        frames = list(range(0, total, 15))
        paths = [folder/'motion-frames'/f'front-right-stamp-centre-{f}.png' for f in frames]
        missing = [f for f, path in zip(frames, paths) if not path.is_file()]
        if missing:
            run(parser.parse_args([*lower, '--views', 'front-right', '--frames', ','.join(map(str, missing)),
                '--size', '384x384', '--output', str(folder/'motion-frames')]), root)
        images = []
        for path in paths:
            with Image.open(path) as im: images.append(im.convert('RGB'))
        deadlines = [round(f/30*100)*10 for f in [*frames, total]]
        images[0].save(folder/'travelling-source.gif', save_all=True, append_images=images[1:],
            duration=[b-a for a, b in zip(deadlines, deadlines[1:])], loop=0, optimize=False)
        with Image.open(folder/'travelling-source.gif') as saved:
            durations = [im.info.get('duration', 0) for im in ImageSequence.Iterator(saved)]
        if sum(durations) != deadlines[-1]: raise ValueError('GIF duration differs from authored timing')
        sheet = Image.new('RGB', (960, 720), (20, 23, 28))
        for i in range(12):
            sheet.paste(images[round(i*(len(images)-1)/11)].resize((240, 240), Image.Resampling.NEAREST), ((i%4)*240, (i//4)*240))
        sheet.save(folder/'motion-phase-inspection.png')
        (stage/'motion-evidence.json').write_bytes(json_bytes({'lastFrame': total, 'sourceFps': 30,
            'decodedFrames': len(durations), 'durationMilliseconds': sum(durations), 'frameStep': 15,
            'speed': 'Actual authored duration; the reviewer plays the native 30 fps animation'}))
    preview_path.unlink()
    print('Rendered option C', flush=True)


def publish(root):
    root = Path(root).resolve(); managed = root/REVIEW_ROOT
    stage, current, backup = (managed/n for n in ('.current-build', 'current', '.current-old'))
    for path in (stage, current, backup): path.resolve().relative_to(root)
    shape = json.loads((stage/CANDIDATE/'assembly.shape.json').read_text())
    evidence = json.loads((stage/CANDIDATE/'clearance.json').read_text())
    if evidence['collisions'] or evidence['parkedPaperObstructions'] or evidence['stepFrames'] > 45:
        raise ValueError('Option C still needs a complete, clear sampled cycle audit')
    if evidence['shapeSha256'] != hashlib.sha256(json_bytes(shape)).hexdigest():
        raise ValueError('Audit differs from the staged shape')
    expected = compile_shape(design().shape)
    if expected != shape: raise ValueError('Review shape differs from current source')
    for filename in ('cam-contact.json', 'rack-contact.json'):
        report = json.loads((stage/filename).read_text())
        if report['maximumOverlapUnits'] > (CAM_ALLOWANCE if filename.startswith('cam') else .003):
            raise ValueError('Contact relief exceeded')
    if not (stage/'motion-evidence.json').is_file(): raise ValueError('Missing motion preview')
    manifest = json.loads((stage/'.gearwright-review.json').read_text())
    manifest['sourceSha256'] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    (stage/'.gearwright-review.json').write_bytes(json_bytes(manifest))
    (stage/'README.md').write_text(README, encoding='utf-8')
    if backup.exists(): shutil.rmtree(backup)
    if current.exists(): current.replace(backup)
    stage.replace(current)
    if backup.exists(): shutil.rmtree(backup)
    return current


def main():
    import argparse
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--build', action='store_true'); p.add_argument('--audit', action='store_true')
    p.add_argument('--step', type=float, default=60)
    p.add_argument('--rest', action='store_true')
    p.add_argument('--contacts', action='store_true'); p.add_argument('--render', action='store_true')
    p.add_argument('--motion', action='store_true'); p.add_argument('--publish', action='store_true')
    p.add_argument('--vintage-story', type=Path)
    args = p.parse_args(); root = Path.cwd(); stage = root/REVIEW_ROOT/'.current-build'
    if args.build: build_staging(root)
    if args.contacts:
        for filename, report in (('cam-contact.json', contact_report()), ('rack-contact.json', rack_report())):
            (stage/filename).write_bytes(json_bytes(report)); print(json.dumps(report), flush=True)
    if args.audit:
        evidence = audit(args.step, rest=args.rest)
        (stage/CANDIDATE/'clearance.json').write_bytes(json_bytes(evidence))
        print(json.dumps({'collisions': len(evidence['collisions']), 'samples': evidence['sampleCount'],
            'parked': evidence['parkedPaperObstructions']}), flush=True)
    if args.render: render(root, args.vintage_story, stage, motion=args.motion)
    if args.publish: print(publish(root).relative_to(root))


if __name__ == '__main__': main()
