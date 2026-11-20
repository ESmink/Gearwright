"""D: three direct temporal inputs and a quick, reversible helical stamp cam."""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import dataclass, replace
from functools import lru_cache
from math import atan2, ceil, cos, degrees, hypot, pi, radians, sin
from pathlib import Path
from types import FunctionType
import hashlib
import json
import shutil

import numpy as np

from graphics.models.parts import cartography_arm as arm
from graphics.review import cartography_astra_arm as review
from graphics.review import cartography_meshing_carriage as baseline
from graphics.review.cartography_drive_options import remove_parts, temporal_wheel
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import ElementRef, Keyframe, ModelPackage, Vec3

REVIEW_ROOT = Path('generated/cartography-direct-review')
CANDIDATE = 'd-direct-pulse'
CAM_STEPS = 64
STAMP_FRAMES = 5
GEAR_Z = 11.6
CAM_ALLOWANCE = .002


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


# The approved solver has fixed cuboid/toe dimensions. Reuse its exact SAT
# implementation with an isolated profile binding; never mutate the runtime
# arm module or its caches while constructing this review-only cam.
_solve = FunctionType(arm.cam_lift.__wrapped__.__code__,
    {**arm.cam_lift.__wrapped__.__globals__, 'cam_facets': cam_facets}, 'helical_contact')


@lru_cache(maxsize=4096)
def cam_lift(angle): return _solve(angle)-_solve(0.)


def cam_report():
    errors = [float(a*.6/90-cam_lift(float(a))) for a in np.linspace(0, 90, 721)]
    return {'samples': len(errors), 'maximumOverlapUnits': max(0., max(errors)),
        'maximumReliefUnits': max(0., -min(errors)), 'toeShiftUnits': _solve(0.),
        'restLiftUnits': cam_lift(0.), 'seatedLiftUnits': cam_lift(90.),
        'allowanceUnits': CAM_ALLOWANCE, 'ratio': 'quarter-turn drives 0.6 model units of normal stamp travel'}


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
            frames = STAMP_FRAMES if segment.drive == ('z',) else ceil(segment.frames/baseline.SPEED)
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
                z = 90*baseline.ease(t if phase.delta > 0 else 1-t)
            return {**state, 'old': old, 'z': z, 'lift': .6*z/90, 'phase': phase.label}
        elapsed += phase.frames
    old = timeline(u, v)[-1].old_end
    return {**arm.drive_state(old, u, v), 'old': old, 'z': 0., 'lift': 0., 'phase': 'parked'}


def make_direct_sources(d):
    baseline.make_outputs(d)
    remove = {'m-shared-belt-base'}
    for axis in baseline.CENTRES:
        remove.add(f'm-{axis}-gear')
        remove.update(e.name for e in d.shape.elements if e.name.startswith((f'm-{axis}-key-hub-', f'm-{axis}-shared-wheel-')))
    remove_parts(d, remove)
    for i, e in enumerate(d.shape.elements):
        if e.name == 'm-bearing-crossbeam':
            delta = Vec3(0, 0, 3.5)
            d.shape.elements[i] = replace(e, from_=e.from_+delta+Vec3(0, -2.95, 0), to=e.to+delta+Vec3(0, -2.95, 0))
        if any(e.name.startswith(f'm-{axis}-{side}-foot') for axis in baseline.CENTRES for side in ('left', 'right')):
            d.shape.elements[i] = replace(e, from_=Vec3(e.from_.x, -4., e.from_.z+3.5), to=e.to+Vec3(0, 0, 3.5))
        for axis in baseline.CENTRES:
            if e.name == f'm-{axis}-shaft':
                d.shape.elements[i] = replace(e, to=Vec3(e.to.x, e.to.y, 11.95))
            if e.name in (f'm-{axis}-left-cheek', f'm-{axis}-right-cheek'):
                d.shape.elements[i] = replace(e, to=Vec3(e.to.x, e.to.y, 11.25))
            if e.name.startswith((f'm-{axis}-bearing-rear-', f'm-{axis}-journal-rear-', f'm-{axis}-thrust-rear-', f'm-{axis}-rear-')):
                delta = Vec3(0, 0, 3.5)
                d.shape.elements[i] = replace(e, from_=e.from_+delta, to=e.to+delta,
                    rotation_origin=e.rotation_origin+delta if e.rotation_origin else None)
    for axis in baseline.CENTRES:
        output = ElementRef(d.shape.id, f'm-{axis}-output')
        wheel = d.pivot(f'd-{axis}-temporal-axis', (0, 0, GEAR_Z), parent=output)
        temporal_wheel(d, f'd-{axis}-temporal', wheel, 1.65)
        d.join(f'd-{axis}-temporal-hub', f'm-{axis}-shaft', 'Independent temporal source keyed directly to its retained rod', .53)
        for label, z in (('front', 11.3), ('rear', 11.86)):
            d.annulus(f'd-{axis}-wheel-retainer-{label}', .12, .38, z, z+.04, parent=output)
            d.interface([f'm-{axis}-shaft'], baseline.ring(f'd-{axis}-wheel-retainer-{label}'), 'Own temporal hub retained axially on its keyed shaft', .06)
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
        d.interface([f'pulse-cam-rise-{i}', f'pulse-cam-rib-{i}'], baseline.ring('lift-cam-web'), 'Own helical track and rib roots seated in the retained cam web', .16)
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
    for i, (axis, x) in enumerate(baseline.CENTRES.items()):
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


def support_report():
    d = design(animate=False); geometry = compile_shape(d.shape)
    shape = {**geometry, 'animations': [{'code': 'support', 'quantityframes': 2, 'keyframes': [{'frame': 0, 'elements': {}}]}]}
    boxes = {b[0]: b for b in review.register_reference.posed_boxes(shape, 0, 'support')}
    joints = []
    for a, b in d.support_connections:
        first, second = boxes[a], boxes[b]; delta = second[2]-first[2]; depth = float('inf')
        axes = [*first[3].T, *second[3].T, *[np.cross(x, y) for x in first[3].T for y in second[3].T]]
        for axis in axes:
            length = np.linalg.norm(axis)
            if length < 1e-9: continue
            axis = axis/length
            overlap = np.abs(axis @ first[3]) @ first[4]+np.abs(axis @ second[3]) @ second[4]-abs(axis @ delta)
            depth = min(depth, float(overlap)*16)
        joints.append({'parts': [a, b], 'separationUnits': max(0., -depth)})
    obstructions = []
    for name in d.support_members:
        lo, hi = review.register_reference.paper_projection(boxes[name])
        if hi[2] > 1e-6 and hi[0] > 0 and lo[0] < 23.8 and hi[1] > 0 and lo[1] < 11.9:
            obstructions.append(name)
    return {'jointCount': len(joints), 'maximumSeparationUnits': max(j['separationUnits'] for j in joints),
        'separatedJoints': [j for j in joints if j['separationUnits'] > .005], 'joints': joints,
        'paperObstructions': obstructions,
        'geometrySha256': hashlib.sha256(json_bytes(geometry)).hexdigest()}


def design(state='assembly', *, animate=True):
    d = arm.arm_geometry(state); original = list(d.shape.animations)
    remove_parts(d, {e.name for e in d.shape.elements if e.name.startswith(('source-', 'engine-cradle-', 'temporal-'))
        or e.name == 'common-input-axle' or any(e.name.startswith(f'{a}-power-belt') or e.name.startswith(f'{a}-source-wheel') for a in baseline.CENTRES)})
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
            for axis, x in baseline.CENTRES.items():
                angle = pose[f'{axis}-fixed-output']['rotationZ']-(180 if axis == 'b' else 0)
                pose[f'm-{axis}-output'] = {'rotationZ': angle}
                pose[f'{axis}-input-pulley'] = {'rotationZ': angle}
                length = np.hypot(x, arm.SHOULDER[1]-baseline.ROW_Y)
                pose[f'{axis}-power-belt-seam'] = arm.belt_pose(length, .744, angle*.704/.744)
            keys.append(Keyframe(frame, OrderedDict((n, OrderedDict(sorted(p.items()))) for n, p in sorted(pose.items()))))
        animations.append(replace(animation, quantityframes=duration(u, v)+1, keyframes=tuple(keys)))
    d.shape.animations = animations
    return d


README = '''# D — Three direct temporal drives and a short stamp pulse

Three compact temporal wheels are keyed directly to the three supported input
rods. There is no carriage, rack, shared lower belt or engagement sequence. A/B
turn together for the folded swing; B alone aims and folds the forearm; Z stamps.
Only the required sources turn. This costs one more temporal gear than C3 and
removes its switching delay. The accepted map shelf remains.

The arm's positioning and return durations match C3. Existing upper clutches
switch in one native frame. The stamp lowers in five frames, holds for two and
returns in five: 0.4 seconds total at 30 fps. Five-frame eased travel keeps the
normal acceleration near gravity's component down the inclined table.

A reversible two-start helical face cam replaces the old dwell-shaped cam. Its
working quarter-turn produces nearly linear 0.6-unit normal travel, allowing
the faster stamp without the former profile's large interpolation steps. The
rounded follower toes are seated against the new profile; both end positions
retain exact support. The existing brake holds Z at either end. The cam has 64
named cuboid sectors and uses a 0.002-unit local faceting bound. The carrier's
lower crosspiece is relieved forward by 0.2 units to clear the inactive cam
faces; its two posts and follower stems remain connected to that crosspiece.

Each source has front/rear journals, retaining collars and two wheel washers.
Oak cartridge cheeks and the common crossbeam carry loads into two bed posts
and the original engine bed. Oak remains the main structure; bronze is used for
keyed shafts, journals and cam wear faces. The exposed state retains all internals.

The three pylons now share an upper header seated against the tabletop's back
face. Upper mounting blocks tie their cheeks into it, with one stepped block
clearing the diagonal shoulder belt. Each pylon also
has a backstrap and a rear stay into a crossrail held by both rear table legs.
Corner knees brace the rear frame and lower drive bed; two short front knees
carry the upper header into the front legs. The map and temporal wheels remain
clear. The arm and stamp animation data are unchanged by this reinforcement.

This is a review candidate. Runtime assets, map controls and saved data are unchanged.
'''


def build_staging(root):
    root = Path(root).resolve(); stage = root/REVIEW_ROOT/'.current-build'
    stage.resolve().relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    package = ModelPackage('cartography_direct_pulse_review'); assembly = design().shape
    package.shape(assembly, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/assembly.shape.json')
    exposed = design('exposed-mechanism', animate=False).shape; exposed.animations = assembly.animations
    package.shape(exposed, f'{REVIEW_ROOT.as_posix()}/.current-build/{CANDIDATE}/exposed-mechanism.shape.json')
    build_package(package, root, write=True)
    (stage/'.gearwright-review.json').write_bytes(json_bytes({'version': 1, 'source': 'graphics/review/cartography_direct_pulse.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current', 'candidates': [CANDIDATE], 'states': ['assembly', 'exposed-mechanism'],
        'animations': [f'stamp-{n}' for n in arm.TARGETS], 'decision': {'status': 'awaiting-maintainer', 'runtimePromotion': False},
        'surface': review.SURFACE, 'timing': {'fps': 30, 'stampFrames': STAMP_FRAMES*2+2, 'cycleFrames': {n: duration(*uv) for n, uv in arm.TARGETS.items()}},
        'sourceSha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest()}))
    (stage/'README.md').write_text(README, encoding='utf-8'); return stage


def audit(step=1):
    d = design(animate=False)
    shape = json.loads((REVIEW_ROOT/'.current-build'/CANDIDATE/'assembly.shape.json').read_text())
    for key, value in compile_shape(d.shape).items():
        if shape[key] != value: raise ValueError('Staged geometry differs from source')
    return review.audit(step=step, design=d, compiled=shape, drive_frame=lambda f, u, v: state_at(f, u, v)['old'])


def render(root, game, stage):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image, ImageSequence
    folder = stage/CANDIDATE; shape = json.loads((folder/'assembly.shape.json').read_text())
    animation = next(a for a in shape['animations'] if a['code'] == 'stamp-centre')
    preview = folder/'.photoshoot-input.json'; preview.write_bytes(json_bytes({**shape, 'animations': [animation]}))
    parser = build_parser(); common = ['--vintage-story', str(game), '--mod', str(root), '--model', str(preview), '--strict-textures',
        '--orthographic', '--light-direction', '.6,.7,-1', '--animation', 'stamp-centre']
    full = [*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5']
    run(parser.parse_args([*full, '--views', 'front-right,front,back,left,right,top', '--frames', '0', '--size', '640x640',
        '--contact-sheet', '--output', str(folder/'assembly-stills')]), root)
    elapsed = 0; ports = {}
    for phase in timeline(.5, .5):
        if phase.delta:
            axis = 'a' if 'a' in phase.axes else phase.axes[0]
            if axis not in ports: ports[axis] = elapsed+phase.frames//2
        elapsed += phase.frames
    run(parser.parse_args([*common, '--only', 'm-*', '--only', 'd-*', '--orthographic-scale', '2.1', '--camera-target', '1,.7,.6',
        '--views', 'front-right,back', '--frames', ','.join(map(str, [0, *ports.values()])), '--size', '640x640',
        '--contact-sheet', '--output', str(folder/'drive-detail')]), root)
    total = animation['quantityframes']-1; frames = list(range(total))
    paths = run(parser.parse_args([*full, '--views', 'front-right', '--frames', ','.join(map(str, frames)), '--size', '480x480',
        '--output', str(folder/'motion-frames')]), root)
    images = []
    for path in paths:
        with Image.open(path) as im: images.append(im.convert('RGB'))
    times = [round(f/30*100)*10 for f in [*frames, total]]
    images[0].save(folder/'direct-pulse.gif', save_all=True, append_images=images[1:], duration=[b-a for a, b in zip(times, times[1:])], loop=0, optimize=False)
    with Image.open(folder/'direct-pulse.gif') as saved: ms = sum(f.info.get('duration', 0) for f in ImageSequence.Iterator(saved))
    if ms != times[-1]: raise ValueError('Motion preview duration differs')
    (stage/'motion-evidence.json').write_bytes(json_bytes({'lastFrame': total, 'sourceFps': 30, 'durationMilliseconds': ms, 'frameStep': 1}))
    sheet = Image.new('RGB', (960, 720), (20, 23, 28))
    for i in range(12): sheet.paste(images[round(i*(len(images)-1)/11)].resize((240, 240), Image.Resampling.NEAREST), ((i%4)*240, (i//4)*240))
    sheet.save(folder/'motion-phase-inspection.png'); preview.unlink(); print('Rendered direct pulse', flush=True)


def publish(root):
    root = Path(root).resolve(); managed = root/REVIEW_ROOT
    stage, current, old = (managed/n for n in ('.current-build', 'current', '.current-old'))
    for path in (stage, current, old): path.resolve().relative_to(root)
    shape = json.loads((stage/CANDIDATE/'assembly.shape.json').read_text()); evidence = json.loads((stage/CANDIDATE/'clearance.json').read_text())
    if evidence['collisions'] or evidence['parkedPaperObstructions'] or evidence['stepFrames'] > 1: raise ValueError('Clearance evidence is incomplete')
    if evidence['shapeSha256'] != hashlib.sha256(json_bytes(shape)).hexdigest() or shape != compile_shape(design().shape): raise ValueError('Review evidence is stale')
    report = json.loads((stage/'stamp-cam.json').read_text())
    if max(report['maximumOverlapUnits'], report['maximumReliefUnits']) > CAM_ALLOWANCE: raise ValueError('Stamp cam contact exceeds its bound')
    support = json.loads((stage/'support-joints.json').read_text())
    geometry = {key: value for key, value in shape.items() if key != 'animations'}
    if support['separatedJoints'] or support['paperObstructions'] or support['geometrySha256'] != hashlib.sha256(json_bytes(geometry)).hexdigest():
        raise ValueError('The structural joints are disconnected or their evidence is stale')
    if not (stage/'motion-evidence.json').is_file(): raise ValueError('Missing motion evidence')
    manifest = json.loads((stage/'.gearwright-review.json').read_text())
    manifest['sourceSha256'] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    (stage/'.gearwright-review.json').write_bytes(json_bytes(manifest))
    (stage/'README.md').write_text(README, encoding='utf-8')
    if old.exists(): shutil.rmtree(old)
    if current.exists(): current.replace(old)
    stage.replace(current)
    if old.exists(): shutil.rmtree(old)
    return current


def main():
    import argparse
    p = argparse.ArgumentParser(description=__doc__)
    for flag in ('probe', 'build', 'contacts', 'audit', 'render', 'publish'): p.add_argument('--'+flag, action='store_true')
    p.add_argument('--step', type=float, default=1); p.add_argument('--vintage-story', type=Path)
    args = p.parse_args(); root = Path.cwd(); stage = root/REVIEW_ROOT/'.current-build'
    if args.probe: print(json.dumps(cam_report()), flush=True)
    if args.build: build_staging(root)
    if args.contacts:
        report = cam_report(); (stage/'stamp-cam.json').write_bytes(json_bytes(report)); print(json.dumps(report), flush=True)
        report = support_report(); (stage/'support-joints.json').write_bytes(json_bytes(report))
        print(json.dumps({'supportJoints': report['jointCount'], 'maximumSeparationUnits': report['maximumSeparationUnits'], 'separatedJoints': report['separatedJoints'], 'paperObstructions': report['paperObstructions']}), flush=True)
    if args.audit:
        evidence = audit(args.step); (stage/CANDIDATE/'clearance.json').write_bytes(json_bytes(evidence))
        print(json.dumps({'collisions': len(evidence['collisions']), 'samples': evidence['sampleCount'], 'parked': evidence['parkedPaperObstructions']}), flush=True)
    if args.render: render(root, args.vintage_story, stage)
    if args.publish: print(publish(root).relative_to(root))


if __name__ == '__main__': main()
