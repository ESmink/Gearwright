"""Review-only alternatives for the cartography table's temporal power train."""
from __future__ import annotations

from collections import OrderedDict
from dataclasses import replace
from functools import lru_cache
from math import asin, atan2, cos, degrees, hypot, radians, sin
from pathlib import Path
import hashlib
import json
import shutil

from graphics.models.parts import cartography_arm as arm
from graphics.models.parts import cartography_gearbox as gearbox
from graphics.review import cartography_astra_arm as review
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.model import ElementRef, Keyframe, ModelPackage, Vec3

REVIEW_ROOT = Path('generated/cartography-drive-review')
CANDIDATES = ('three-temporal-drives', 'temporal-cam-selector')
CAM_Y, CAM_Z, BASE_RADIUS = -3.8, 8.2, .85
CAM_STEPS = 48
INDEX_FRAMES = 48
STOPS = {'a': (90,), 'b': (90, 180), 'z': (270,)}
FACET_ALLOWANCE = .012
BRAKE_ALLOWANCE = .005


def edit(d, name, **changes):
    i = next(i for i, e in enumerate(d.shape.elements) if e.name == name)
    d.shape.elements[i] = replace(d.shape.elements[i], **changes)


def remove_parts(d, names):
    names = set(names)
    for e in d.shape.elements:
        if e.parent in names:
            names.add(e.name)
    d.shape.elements = [e for e in d.shape.elements if e.name not in names]
    d.shape._refs = {e.name: ElementRef(d.shape.id, e.name) for e in d.shape.elements}
    d.contacts = {p: c for p, c in d.contacts.items() if not set(p) & names}
    return names


def translate(d, names, z):
    for e in tuple(d.shape.elements):
        if e.name in names:
            delta = Vec3(0, 0, z)
            edit(d, e.name, from_=e.from_ + delta, to=e.to + delta)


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


def direct_drives(d):
    removed = remove_parts(d, {'gb-input-datum', *(
        e.name for e in d.shape.elements
        if any(e.name.startswith(f'gb-{axis}-{part}') for axis in gearbox.CENTRES
               for part in ('free-gear', 'gear-journal', 'gear-thrust', 'clutch-collar',
                            'selector-fork', 'selector-guide', 'brake-disc', 'brake-shoe', 'brake-guide'))
    )})
    for axis in gearbox.CENTRES:
        p = f'gb-{axis}'
        shaft = next(e for e in d.shape.elements if e.name == f'{p}-shaft')
        edit(d, shaft.name, to=Vec3(shaft.to.x, shaft.to.y, 12.55))
        rear = {e.name for e in d.shape.elements if e.name.startswith((f'{p}-bearing-rear-',
            f'{p}-journal-rear-', f'{p}-thrust-', f'{p}-rear-left-', f'{p}-rear-right-'))}
        translate(d, rear, 2.75)
        for side in ('selector', 'brake'):
            e = next(e for e in d.shape.elements if e.name == f'{p}-{side}-backbone')
            edit(d, e.name, to=Vec3(e.to.x, e.to.y, 11.5))
        wheel = d.pivot(f'direct-{axis}-wheel', (0, 0, 12.2), parent=ElementRef(d.shape.id, f'{p}-output'))
        temporal_wheel(d, f'direct-{axis}', wheel, 1.85)
        d.join(f'direct-{axis}-hub', f'{p}-shaft',
               'Independent temporal hub keyed directly to its retained, two-bearing output shaft', .53)
    return removed


def ease(t):
    return t*t*t*(10+t*(-15+6*t))


def selector_angle(frame, u, v):
    """Index only during stopped handoffs; AB is required for the folded swing."""
    elapsed = 0
    angle = 0.
    for segment in arm.sequence(u, v):
        mode = 90 if segment.drive == ('a', 'b') else 180 if segment.drive == ('b',) else 270 if segment.drive == ('z',) else 0
        # Sequence drive is a tuple; allow the same semantics if callers use lists.
        if set(segment.drive) == {'a', 'b'}: mode = 90
        elif set(segment.drive) == {'b'}: mode = 180
        elif set(segment.drive) == {'z'}: mode = 270
        delta = (mode-angle+180) % 360-180
        end = angle+delta
        duration = max(segment.frames, INDEX_FRAMES) if not segment.delta else segment.frames
        if frame <= elapsed+duration:
            if segment.delta:
                return angle
            return angle+delta*ease(min(1., max(0., (frame-elapsed)/INDEX_FRAMES)))
        angle = end
        elapsed += duration
    return angle


def selector_source_frame(frame, u, v):
    """Longer stopped handoffs expose indexing; powered arm travel keeps its timing."""
    original, elapsed = 0, 0
    for segment in arm.sequence(u, v):
        duration = max(segment.frames, INDEX_FRAMES) if not segment.delta else segment.frames
        if frame <= elapsed+duration:
            return original+min(1., (frame-elapsed)/duration)*segment.frames
        elapsed += duration
        original += segment.frames
    return original


def cam_radius(axis, kind, theta):
    stops = STOPS[axis]
    distance = min(abs((-theta-stop+180) % 360-180) for stop in stops)
    plateau, ramp, stroke = (20, 45, .65) if kind == 'clutch' else (4, 8, .06)
    value = 1-ease(min(1., max(0., (distance-plateau)/ramp)))
    return BASE_RADIUS+stroke*value


@lru_cache(maxsize=None)
def cam_sectors(axis, kind):
    """Continuous polygonal wear track: each cuboid follows a chord, not a radial step."""
    step = 360/CAM_STEPS
    sectors = []
    for i in range(CAM_STEPS):
        points = []
        for theta in (i*step, (i+1)*step):
            radius = cam_radius(axis, kind, theta)
            points.append((-radius*sin(radians(theta)), radius*cos(radians(theta))))
        (ay, az), (by, bz) = points
        dy, dz = by-ay, bz-az
        theta = degrees(atan2(-dz, -dy))
        sectors.append((theta, hypot(dy, dz)/2, (ay+by)/2, (az+bz)/2))
    return tuple(sectors)


def clip_y(polygon, edge, above):
    result = []
    for a, b in zip(polygon, polygon[1:]+polygon[:1]):
        ia, ib = (a[0] >= edge, b[0] >= edge) if above else (a[0] <= edge, b[0] <= edge)
        if ia: result.append(a)
        if ia != ib:
            t = (edge-a[0])/(b[0]-a[0])
            result.append((edge, a[1]+(b[1]-a[1])*t))
    return result


@lru_cache(maxsize=16384)
def cam_contact(axis, kind, angle):
    """Rear boundary of the actual cuboid cam track inside the follower's Y band."""
    rear = -100.
    for theta, half, cy, cz in cam_sectors(axis, kind):
        c, s = cos(radians(theta)), sin(radians(theta))
        ca, sa = cos(radians(angle)), sin(radians(angle))
        polygon = []
        for y, z in ((-half, -.18), (half, -.18), (half, 0), (-half, 0)):
            py, pz = cy+y*c-z*s, cz+y*s+z*c
            polygon.append((py*ca-pz*sa, py*sa+pz*ca))
        polygon = clip_y(clip_y(polygon, -.04, True), .04, False)
        if polygon: rear = max(rear, *(p[1] for p in polygon))
    return rear-BASE_RADIUS


def selector_geometry(d):
    fixed = d.pivot('selector-datum', (0, CAM_Y, CAM_Z), parent=d.desk)
    shaft = d.pivot('selector-camshaft', (0, 0, 0), parent=fixed)
    d.box('selector-shaft', (-7.6, -.12, -.12), (4.7, .12, .12), d.bronze, parent=shaft)
    wheel = d.pivot('selector-wheel-axis', (-7.2, 0, 0), (0, 90, 0), parent=shaft)
    temporal_wheel(d, 'selector-temporal', wheel, 1.7)
    d.join('selector-temporal-hub', 'selector-shaft', 'Secondary temporal wheel keys directly to the retained selector camshaft', .53)
    # Fixed quadrant marks and a moving pointer expose the quarter-turn indexing.
    d.box('selector-pointer', (-7.45, -.08, .35), (-7.35, .08, 1.72), d.brass, parent=shaft)
    d.interface(['selector-pointer'], ['selector-temporal-hub', 'selector-temporal-rim-2', 'selector-temporal-tooth-3'], 'Thin pointer fixed along the temporal wheel face', .051)
    for i in range(4):
        mark = d.pivot(f'selector-stop-{i}', (-7.4, 0, 0), (i*90, 0, 0), parent=fixed)
        d.box(f'selector-detent-mark-{i}', (-.12, -.10, 1.97), (-.08, .10, 2.12), d.bronze, parent=mark)
    bezel = d.pivot('selector-index-bezel-axis', (-7.52, 0, 0), (0, 90, 0), parent=fixed)
    d.annulus('selector-index-bezel', 1.97, 2.12, 0, .04, parent=bezel, material=d.brass)
    d.interface([f'selector-detent-mark-{i}' for i in range(4)], gearbox.ring('selector-index-bezel'), 'Four quadrant studs fixed to the index bezel', .04)
    d.box('selector-bezel-brace', (-7.52, -.1, 2.12), (-6.65, .1, 2.25), parent=fixed)
    d.interface(['selector-bezel-brace'], gearbox.ring('selector-index-bezel'), 'Index bezel fastened to its oak end brace', .05)
    d.join('selector-bezel-brace', 'selector-left-saddle', 'Index brace lapped into the left bearing saddle', .2)
    # Each end has a separate radial journal and two axial retainers.
    for label, x in (('left', -6.65), ('right', 4.15)):
        bearing = d.pivot(f'selector-{label}-bearing-axis', (x, 0, 0), (0, 90, 0), parent=fixed)
        journal = d.pivot(f'selector-{label}-journal-axis', (x, 0, 0), (0, 90, 0), parent=shaft)
        d.square_tube(f'selector-{label}-bearing', .21, .4, -.15, .15, parent=bearing)
        d.annulus(f'selector-{label}-journal', .12, .19, -.15, .15, parent=journal)
        d.interface(['selector-shaft'], gearbox.ring(f'selector-{label}-journal'), 'Round selector journal keyed onto its square shaft', .06)
        for end, z in (('near', -.21), ('far', .15)):
            d.annulus(f'selector-{label}-thrust-{end}', .12, .44, z, z+.06, parent=journal)
            d.interface(['selector-shaft'], gearbox.ring(f'selector-{label}-thrust-{end}'), 'Selector shaft axial retention against its end journal', .06)
        # A continuous normal brace meets a vertical oak foot seated on the bed.
        d.box(f'selector-{label}-saddle', (x-.15, -.4, .4), (x+.15, .4, 3.35), parent=fixed)
        world_y = 16.4+CAM_Y*cos(radians(55))-(CAM_Z+3.35)*sin(radians(55))
        world_z = 1.5+CAM_Y*sin(radians(55))+(CAM_Z+3.35)*cos(radians(55))
        d.box(f'selector-{label}-foot', (16+x-.4, 3, world_z-.25), (16+x+.4, world_y+.12, world_z+.25))
        d.join(f'selector-{label}-saddle', f'selector-{label}-foot', 'Oak selector saddle seats on its own bed foot', .4)
    for axis, (x, y) in gearbox.CENTRES.items():
        p = f'gb-{axis}'
        # Longer keyed collar stroke makes selection readable without moving the gear plane.
        for n in (f'{p}-clutch-collar', f'{p}-selector-fork'):
            e = next(e for e in d.shape.elements if e.name == n)
            edit(d, n, from_=Vec3(0, 0, 9.07), to=Vec3(0, 0, 9.07), rotation_origin=Vec3(0, 0, 9.07))
        stem = next(e for e in d.shape.elements if e.name == f'{p}-selector-stem')
        edit(d, stem.name, from_=Vec3(stem.from_.x, stem.from_.y, -1.2))
        translate(d, {e.name for e in d.shape.elements if e.name.startswith(f'{p}-fork-slide-')}, -.5)
        for kind, cx in (('clutch', x-1.15), ('brake', x+1.02)):
            orient = d.pivot(f'selector-{axis}-{kind}-cam', (cx, 0, 0), parent=shaft)
            for i, (theta, half, cy, cz) in enumerate(cam_sectors(axis, kind)):
                n = f'selector-{axis}-{kind}-track-{i}'
                facet = d.pivot(f'{n}-datum', (0, cy, cz), (theta, 0, 0), parent=orient)
                d.box(n, (-.075, -half, -.18), (.075, half, 0), d.bronze, parent=facet)
                for j in ((i-2) % CAM_STEPS, (i-1) % CAM_STEPS, (i+1) % CAM_STEPS, (i+2) % CAM_STEPS):
                    d.join(n, f'selector-{axis}-{kind}-track-{j}', 'Adjacent facets of one continuous replaceable cam track', .15)
                if i % 4 != 2:
                    continue
                # Broad oak radial web reaches its own replaceable wear sector.
                rib = f'selector-{axis}-{kind}-rib-{i}'
                radius = hypot(cy, cz)
                radial_angle = degrees(atan2(-cy, cz))
                d.box(rib, (-.06, -.055, .20), (.06, .055, radius-.14), d.wood,
                      parent=orient, rotation_origin=(0, 0, 0), rotation=(radial_angle, 0, 0))
                d.join(rib, n, 'Named oak radial web seats in its own bronze cam wear sector', .12)
                for j in ((i-2) % CAM_STEPS, (i-1) % CAM_STEPS, (i+1) % CAM_STEPS, (i+2) % CAM_STEPS):
                    d.join(rib, f'selector-{axis}-{kind}-track-{j}', 'Oak web seats against the neighboring facet at the cam wear-track joint', .14)
            hub = d.pivot(f'selector-{axis}-{kind}-hub-axis', (0, 0, 0), (0, 90, 0), parent=orient)
            d.annulus(f'selector-{axis}-{kind}-hub', .12, .22, -.075, .075, parent=hub)
            d.interface(['selector-shaft'], gearbox.ring(f'selector-{axis}-{kind}-hub'), 'Each selector cam is keyed to the single retained camshaft', .06)
            ribs = list(range(2, CAM_STEPS, 4))
            d.interface([f'selector-{axis}-{kind}-rib-{i}' for i in ribs], gearbox.ring(f'selector-{axis}-{kind}-hub'), 'Named radial webs seated into their own small cam hub', .12)
            # Neighbor radial webs form one oak body, with no exemption for another cam.
            for i in ribs:
                for j in ribs:
                    if j < i:
                        d.join(f'selector-{axis}-{kind}-rib-{i}', f'selector-{axis}-{kind}-rib-{j}', 'Constituent radial webs of this single oak cam blank', .12)
        follow = d.pivot(f'selector-{axis}-clutch-follower', (x-1.15, CAM_Y, CAM_Z+BASE_RADIUS), parent=d.desk)
        bend_y = -2.0 if axis == 'b' else -.5
        d.box(f'selector-{axis}-clutch-toe', (-.05, -.04, 0), (.21, .04, .1), d.bronze, parent=follow)
        d.box(f'selector-{axis}-clutch-rod', (.11, -.04, 0), (.21, bend_y-CAM_Y, .1), d.bronze, parent=follow)
        d.box(f'selector-{axis}-clutch-bend', (.11, bend_y-CAM_Y-.05, -1.45), (.21, bend_y-CAM_Y, .1), d.bronze, parent=follow)
        d.box(f'selector-{axis}-clutch-upper-rod', (.11, bend_y-CAM_Y-.05, -1.45), (.21, y-CAM_Y, -1.35), d.bronze, parent=follow)
        d.box(f'selector-{axis}-clutch-end', (-.05, y-CAM_Y-.04, -1.45), (.21, y-CAM_Y+.04, -1.35), d.bronze, parent=follow)
        d.box(f'selector-{axis}-clutch-hook', (-.05, y-CAM_Y-.04, -1.45), (.05, y-CAM_Y+.04, -.225), d.brass, parent=follow)
        for a, b in (('toe', 'rod'), ('rod', 'bend'), ('bend', 'upper-rod'), ('upper-rod', 'end'), ('end', 'hook')):
            d.join(f'selector-{axis}-clutch-{a}', f'selector-{axis}-clutch-{b}', 'Brazed corner of the rigid cranked clutch pushrod', .1)
        d.join(f'selector-{axis}-clutch-hook', f'{p}-fork-back', 'Pushrod hook seats against the guided fork crossbar', .036)
        d.join(f'selector-{axis}-clutch-hook', f'{p}-selector-stem', 'Cranked pushrod keyed to its own fork stem', .101)
        d.join(f'selector-{axis}-clutch-end', f'{p}-selector-stem', 'End crossbar keyed to its own fork stem below the guide', .101)
        d.interface([f'selector-{axis}-clutch-toe'], [f'selector-{axis}-clutch-track-{i}' for i in range(CAM_STEPS)], 'Actual sliding cam follower contact; local cuboid interpolation relief', FACET_ALLOWANCE)
        # A small opposed rocker turns positive cam travel into brake withdrawal.
        rocker = d.pivot(f'selector-{axis}-brake-rocker', (x+1.02, CAM_Y+1.8, CAM_Z+BASE_RADIUS), parent=d.desk)
        d.box(f'selector-{axis}-brake-lever', (.5, -1.84, 0), (.6, 1.84, .07), d.bronze, parent=rocker)
        d.box(f'selector-{axis}-brake-toe', (-.05, -1.84, 0), (.6, -1.76, .07), d.bronze, parent=rocker)
        d.box(f'selector-{axis}-brake-output-upright', (.5, 1.76, 0), (.6, 1.84, .67), d.bronze, parent=rocker)
        d.box(f'selector-{axis}-brake-output', (-.04, 1.76, .6), (.6, 1.84, .67), d.bronze, parent=rocker)
        d.interface([f'selector-{axis}-brake-output-upright'], [f'selector-{axis}-brake-lever', f'selector-{axis}-brake-output'], 'Raised output tab clears the fixed oak support and its bed tenon', .08)
        d.interface([f'selector-{axis}-brake-lever'], [f'selector-{axis}-brake-toe', f'selector-{axis}-brake-output'], 'End tabs of the rigid brake rocker', .08)
        out = d.pivot(f'selector-{axis}-brake-pullrod', (x+1.02, 0, CAM_Z+BASE_RADIUS), parent=d.desk)
        d.box(f'selector-{axis}-brake-rod', (-.04, min(y, -.2)-.04, -.85), (.04, max(y, -.2)+.04, -.78), d.bronze, parent=out)
        d.box(f'selector-{axis}-brake-yoke', (-.04, -.24, -.85), (.04, -.16, .67), d.bronze, parent=out)
        d.box(f'selector-{axis}-brake-return', (-.04, y-.025, 6.18-(CAM_Z+BASE_RADIUS)), (.04, y+.025, -.78), d.bronze, parent=out)
        d.join(f'selector-{axis}-brake-return', f'selector-{axis}-brake-rod', 'Rigid end return on the guided brake pullrod', .07)
        d.join(f'selector-{axis}-brake-yoke', f'selector-{axis}-brake-rod', 'Cranked yoke keeps the brake rod in front of the bed rail', .07)
        d.join(f'selector-{axis}-brake-return', f'{p}-brake-pad', 'Brake pullrod attaches to the back of its own shoe', .071)
        d.join(f'selector-{axis}-brake-yoke', f'selector-{axis}-brake-output', 'Rocker pin captured by the short output slider yoke', .08)
        d.interface([f'selector-{axis}-brake-toe'], [f'selector-{axis}-brake-track-{i}' for i in range(CAM_STEPS)], 'Brake rocker toe follows its own cam; bounded faceted contact relief', BRAKE_ALLOWANCE)
        d.interface([f'{p}-brake-lining'], gearbox.ring(f'{p}-brake-disc'), 'Leather shoe compression at the faceted base of its brake cam', BRAKE_ALLOWANCE)
        # Fixed crosspin and oak mount support the brake rocker from the existing bed.
        axle = d.pivot(f'selector-{axis}-rocker-pin-axis', (x+1.02, CAM_Y+1.8, CAM_Z+BASE_RADIUS), (0, 90, 0), parent=d.desk)
        d.box(f'selector-{axis}-rocker-pin', (-.06, -.06, -.17), (.06, .06, .7), d.bronze, parent=axle)
        for label, z in (('head', -.20), ('keeper', .7)):
            d.box(f'selector-{axis}-rocker-{label}', (-.1, -.1, z), (.1, .1, z+.03), d.brass, parent=axle)
        d.join(f'selector-{axis}-rocker-pin', f'selector-{axis}-brake-lever', 'Retained rocker pivot through the centre of its lever', .09)
        d.box(f'selector-{axis}-rocker-stand', (x+1.15, -2.12, 8.99), (x+1.4, min(0, y+.12), 9.5), parent=d.desk)
        if y > 0:
            d.box(f'selector-{axis}-rocker-stand-tenon', (x+1.15, .4, 8.99), (x+1.4, y+.12, 9.5), parent=d.desk)
            d.join(f'selector-{axis}-rocker-stand-tenon', f'{p}-brake-backbone', 'Rear half of the notched rocker support seated against the bed beam and output cheek', .25)
        d.join(f'selector-{axis}-rocker-pin', f'selector-{axis}-rocker-stand', 'Fixed fulcrum pin seated in a bore in its oak support cheek', .121)
        d.join(f'selector-{axis}-rocker-stand', f'{p}-brake-backbone', 'Rocker support cheek lapped into its existing output support', .25)
        # Notched rear bearing crossbars leave real passages for the longer guided strokes.
        for side, x0, x1, slot0, slot1, half_y in (
            ('left', -1.4, -.4, -1.26, -.9, .11),
            ('right', .4, 1.4, .97, 1.07, .035),
        ):
            old = f'{p}-rear-{side}-bridge'
            remove_parts(d, {old})
            members = []
            for label, lo, hi in (
                ('outer', (x0, -.2, 8.45), (slot0, .2, 8.75)),
                ('inner', (slot1, -.2, 8.45), (x1, .2, 8.75)),
                ('top', (slot0, half_y, 8.45), (slot1, .2, 8.75)),
            ):
                name = f'{old}-{label}'; members.append(name)
                d.box(name, lo, hi, parent=ElementRef(d.shape.id, f'{p}-datum'))
            backbone = f'{p}-'+('selector' if side == 'left' else 'brake')+'-backbone'
            d.interface(members, [backbone], 'Notched oak bearing crossbar lapped into its original cheek', .31)
        # The long sliding collars need an unobstructed approach behind the rear journal.
        rear = {e.name for e in d.shape.elements if e.name.startswith((f'{p}-bearing-rear-',
            f'{p}-journal-rear-', f'{p}-thrust-', f'{p}-rear-left-', f'{p}-rear-right-'))}
        translate(d, rear, -.65)
        # Long bronze bow leaves return the forks when their cam radius falls.
        spring = d.pivot(f'selector-{axis}-clutch-spring', (x-1.15, y+2.2, 8.3), parent=d.desk)
        leaf_geometry(d, f'selector-{axis}-clutch-spring', spring, 1.2)
        mount = f'selector-{axis}-spring-mount'
        beam_y = .4 if axis == 'b' else 3.7
        d.box(mount, (x-1.25, beam_y, 8.25), (x-1.05, y+2.25, 9.4), parent=d.desk)
        d.join(f'selector-{axis}-clutch-spring-leaf-0', mount, 'Bronze return leaf root seated in the slot of its oak clamp', .13)
        d.interface([f'selector-{axis}-clutch-spring-leaf-1'], [f'{p}-fork-back', f'{p}-fork-far'], 'Return leaf toe seats at the joint between its fork crossbar and outer tine', .04)
        # Small bronze hairpin springs apply each brake; the cam works against them.
        spring = d.pivot(f'selector-{axis}-brake-spring', (x+1.02, y+.085, 6.05), parent=d.desk)
        leaf_geometry(d, f'selector-{axis}-brake-spring', spring, .12)
        d.interface([f'selector-{axis}-brake-spring-leaf-0'], gearbox.tube(f'{p}-brake-slide'), 'Hairpin spring root seated on its brake guide', .025)
        d.join(f'selector-{axis}-brake-spring-leaf-1', f'{p}-brake-pad', 'Hairpin return spring bears on the back of its brake shoe', .025)
    return set()


def leaf_geometry(d, name, parent, length):
    for i in range(2):
        leaf = d.pivot(f'{name}-half-{i}', (0, 0, 0), parent=parent)
        d.box(f'{name}-leaf-{i}', (-.02, 0, -.008), (.02, length, .008), d.bronze, parent=leaf)
    d.join(f'{name}-leaf-0', f'{name}-leaf-1', 'Two fixed-length facets of one bent bronze return leaf', .025)


def leaf_pose(name, dy, dz, length, *, side=1):
    distance = hypot(dy, dz)
    if distance >= 2*length: raise ValueError('Return leaf stretched beyond its two facets')
    bow = (length*length-distance*distance/4)**.5*side
    my, mz = dy/2-dz/distance*bow, dz/2+dy/distance*bow
    return {
        f'{name}-half-0': {'rotationX': degrees(atan2(mz, my))},
        f'{name}-half-1': {'offsetY': my, 'offsetZ': mz, 'rotationX': degrees(atan2(dz-mz, dy-my))},
    }


def design(candidate, state='assembly'):
    if candidate not in CANDIDATES: raise ValueError(candidate)
    d = gearbox.design(state)
    removed = direct_drives(d) if candidate == CANDIDATES[0] else selector_geometry(d)
    names = {e.name for e in d.shape.elements}
    animations = []
    for animation in d.shape.animations:
        u, v = arm.TARGETS[animation.code.removeprefix('stamp-')]
        keys = []
        count = sum(max(s.frames, INDEX_FRAMES) if not s.delta else s.frames for s in arm.sequence(u, v))+1
        keys_source = animation.keyframes if candidate == CANDIDATES[0] else (Keyframe(i, {}) for i in range(count))
        reference = {'keyframes': [{'frame': k.frame, 'elements': k.elements} for k in animation.keyframes], 'quantityframes': animation.quantityframes}
        for key in keys_source:
            source = key.elements if candidate == CANDIDATES[0] else evaluate_animation(reference, selector_source_frame(key.frame, u, v))
            pose = {n: dict(p) for n, p in source.items() if n in names}
            if candidate == CANDIDATES[1]:
                angle = selector_angle(key.frame, u, v)
                pose['selector-camshaft'] = {'rotationX': angle}
                for axis in gearbox.CENTRES:
                    clutch = cam_contact(axis, 'clutch', angle)
                    brake = cam_contact(axis, 'brake', angle)
                    for name in (f'gb-{axis}-clutch-collar', f'gb-{axis}-selector-fork', f'selector-{axis}-clutch-follower'):
                        pose[name] = {'offsetZ': clutch}
                    pose[f'gb-{axis}-brake-shoe'] = {'offsetZ': -brake}
                    pose[f'selector-{axis}-brake-pullrod'] = {'offsetZ': -brake}
                    pose[f'selector-{axis}-brake-rocker'] = {'rotationX': -degrees(asin(brake/1.8))}
                    pose.update(leaf_pose(f'selector-{axis}-clutch-spring', -1.85, .51+clutch, 1.2))
                    pose.update(leaf_pose(f'selector-{axis}-brake-spring', 0, .13-brake, .12, side=-1))
            # The shared evaluator deliberately uses sets while evaluating targets.
            # Freeze a deterministic order before this becomes a compiled artifact.
            items = sorted(pose.items()) if candidate == CANDIDATES[1] else pose.items()
            keys.append(Keyframe(key.frame, OrderedDict((n, OrderedDict(sorted(p.items()))) for n, p in items)))
        animations.append(replace(animation, keyframes=tuple(keys), quantityframes=animation.quantityframes if candidate == CANDIDATES[0] else count))
    d.shape.animations = animations
    return d


def selector_sampling_report(d=None):
    """Measure interpolation against the actual faceted tracks through every index."""
    d = d or design(CANDIDATES[1])
    intervals = set()
    for animation in d.shape.animations:
        for a, b in zip(animation.keyframes, animation.keyframes[1:]):
            aa = a.elements['selector-camshaft']['rotationX']
            bb = b.elements['selector-camshaft']['rotationX']
            if abs(aa-bb) > 1e-9:
                intervals.add((round(aa % 360, 9), round(bb-aa, 9)))
    maxima = {kind: {'overlapUnits': 0., 'gapUnits': 0.} for kind in ('clutch', 'brake')}
    for angle, delta in sorted(intervals):
        for axis in gearbox.CENTRES:
            for kind in maxima:
                a, b = (cam_contact(axis, kind, p) for p in (angle, angle+delta))
                for i in range(1, 16):
                    t = i/16
                    actual = cam_contact(axis, kind, angle+delta*t)
                    error = actual-(a+(b-a)*t)
                    maxima[kind]['overlapUnits'] = max(maxima[kind]['overlapUnits'], error)
                    maxima[kind]['gapUnits'] = max(maxima[kind]['gapUnits'], -error)
    return {'uniqueIndexIntervals': len(intervals), 'subdivisionsPerFrame': 16,
            'contacts': maxima, 'contactAllowanceUnits': {'clutch': FACET_ALLOWANCE, 'brake': BRAKE_ALLOWANCE},
            'measurement': 'Interpolated follower offset against the authored cuboid cam boundary in its 0.08-unit toe band',
            'limitations': 'Finite samples; the full assembly SAT audit also checks the tilted brake toes'}


README = '''# Cartography temporal drives

Two review-only alternatives retain the accepted frame, live map surface and waypoint arm.

**A — three-temporal-drives.** Each temporal wheel keys directly to one retained shaft:
left shoulder A, lower absolute forearm B, right normal stamp Z. The two rotary
wheels turn together for the folded swing; B alone unfolds; Z alone stamps.
The redundant shared pinion, reduction wheels and lower selectors are removed.
Each shaft still has two spaced bronze journals, axial retention and a direct
leather belt to the accepted upper clutch/brake bank. There is no external power.

**B — temporal-cam-selector.** The original main temporal wheel powers the bronze
12-tooth input and three 24-tooth oak free gears. A second temporal wheel turns
a retained cross-shaft with three clutch cams and three brake cams. The guided
clutch rods visibly advance 0.65 model units; opposed rockers withdraw the leather
brakes by 0.06 units. Each follower contacts its actual faceted cam track. The
rods crank around the fixed bed beam and pass through real crossbar openings.
The upper brake/clutch bank remains synchronized as output capture. Long bronze
bow leaves return the clutch forks; small bronze hairpins apply the brakes when
their release cams withdraw. Each two-facet leaf keeps its authored length while
bending. These are low-force control springs, not load-bearing steel suspension.

Four quarter-turn stops select neutral, coupled A+B, B, or Z. Coupled A+B is
necessary to swing the folded arm without changing its elbow angle. A narrow
brake-release lobe lies within each wider engaged-clutch dwell: the source stops,
the brake seats, the selector shifts, the clutch seats and then the brake lifts.
Stopped handoffs last at least 48 frames (30 fps), exposing the selector action.
Powered arm travel retains its accepted speed, reach and stamp position.
The temporal controller still supplies waypoint coordinates and phase decisions;
this is a physical transmission, not a mechanical coordinate computer.

Oak carries the broad beds, bearing cheeks, cam webs and replaceable reduction
teeth. Bronze carries shafts, journals, cam tracks and repeated sliding contacts;
wood or copper would wear at those contacts. Brass is limited to light fittings
and the selector index bezel. Leather remains the belt and brake material.
The cyan temporal wheels are the power sources, not fuel reservoirs.

Load paths: both selector end journals have axial collars and oak saddles seated
on bed feet. Each cam is keyed to the same shaft; radial webs carry its wear track.
The clutch rods use the existing fork slides; the brake rockers react through
fixed fulcrum pins into oak cheeks and the original output bed. The three output
shafts retain front/rear journals and thrust collars, then drive constant-length
belts. The existing upper arm support matrix remains applicable.

Clearance files list every measured and declared contact. Named solid-body laps
and keyed hubs are distinct from moving contact tolerances. New cam faceting and
interpolation allow at most 0.012 model units at clutch toes and 0.005 at brake
toes (less than 0.001 blocks); the accepted gear flank,
leather pulley and upper normal cam allowances remain unchanged. Audits are finite
samples, not a continuous collision proof or a load/fatigue simulation. Native SDK
pose checks and diagnostic renders are separate from the maintainer's in-game check.

Runtime assets and saved data are unchanged. Choose a candidate before promotion.
'''


def build_staging(root):
    root = Path(root).resolve()
    stage = root/REVIEW_ROOT/'.current-build'
    stage.resolve().relative_to(root)
    if stage.exists(): shutil.rmtree(stage)
    package = ModelPackage('cartography_drive_options_review')
    for candidate in CANDIDATES:
        for state in ('assembly', 'exposed-mechanism'):
            package.shape(design(candidate, state).shape, f'{REVIEW_ROOT.as_posix()}/.current-build/{candidate}/{state}.shape.json')
    build_package(package, root, write=True)
    (stage/'README.md').write_text(README, encoding='utf-8')
    write_targets(stage)
    (stage/'.gearwright-review.json').write_bytes(json_bytes({
        'version': 1, 'source': 'graphics/review/cartography_drive_options.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current', 'candidates': list(CANDIDATES),
        'states': ['assembly', 'exposed-mechanism'], 'animations': [f'stamp-{n}' for n in arm.TARGETS],
        'decision': {'status': 'awaiting-maintainer', 'runtimePromotion': False},
        'surface': review.SURFACE, 'sourceSha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
    }))
    return stage


def write_targets(stage):
    targets = {}
    for candidate in CANDIDATES:
        shape = json.loads((stage/candidate/'assembly.shape.json').read_text())
        targets[candidate] = {}
        for name, metadata in review.target_metadata().items():
            animation = next(a for a in shape['animations'] if a['code'] == f'stamp-{name}')
            seated = [k['frame'] for k in animation['keyframes'] if abs(k['elements']['lift-platform']['offsetZ']-.6) < 1e-6]
            elapsed = 0
            phases = []
            for segment, phase in zip(arm.sequence(*arm.TARGETS[name]), metadata['phases']):
                duration = max(segment.frames, INDEX_FRAMES) if candidate == CANDIDATES[1] and not segment.delta else segment.frames
                phases.append({**phase, 'firstFrame': elapsed, 'lastFrame': elapsed+duration})
                elapsed += duration
            targets[candidate][name] = {**metadata, 'lastFrame': animation['quantityframes']-1,
                'durationSeconds': elapsed/30, 'phases': phases, 'seatedFrames': [min(seated), max(seated)]}
    (stage/'targets.json').write_bytes(json_bytes(targets))


def refresh_identical_shapes(root, stage):
    """Recompile field order only, preserving the reviewed poses and all render work."""
    package = ModelPackage('cartography_drive_options_review')
    for candidate in CANDIDATES:
        for state in ('assembly', 'exposed-mechanism'):
            shape = design(candidate, state).shape
            path = stage/candidate/f'{state}.shape.json'
            if json.loads(path.read_text()) != compile_shape(shape):
                raise ValueError('Shape refresh would change geometry or animation values')
            package.shape(shape, path.relative_to(root).as_posix())
    build_package(package, root, write=True)
    print('All four shapes are semantically identical; refreshed deterministic field order.', flush=True)


def audit(candidate, step=30):
    d = design(candidate)
    return review.audit(step=step, design=d, compiled=compile_shape(d.shape),
        drive_frame=selector_source_frame if candidate == CANDIDATES[1] else None)


def render(root, game, stage, *, motion=False):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image
    parser = build_parser()
    for candidate in CANDIDATES:
        dest = stage/candidate
        common = ['--vintage-story', str(game), '--mod', str(root), '--model', str(dest/'assembly.shape.json'),
                  '--strict-textures', '--orthographic', '--light-direction', '.6,.7,-1', '--animation', 'stamp-centre']
        run(parser.parse_args([*common, '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
            '--views', 'front-right,front,back,left,right,top', '--frames', '0', '--size', '640x640',
            '--contact-sheet', '--output', str(dest/'assembly-stills')]), root)
        lower = [*common, '--only', 'gb-*', '--only', 'direct-*', '--only', 'selector-*', '--only', 'temporal-*',
                 '--orthographic-scale', '1.55', '--camera-target', '.96,.45,.46']
        run(parser.parse_args([*lower, '--views', 'front-right,front,back', '--frames', '0,40',
            '--size', '800x800', '--contact-sheet', '--output', str(dest/'drive-detail')]), root)
        if motion:
            shape = json.loads((dest/'assembly.shape.json').read_text())
            total = next(a['quantityframes']-1 for a in shape['animations'] if a['code'] == 'stamp-lower-right')
            frames = list(range(0, total, 6))
            move = list(lower); move[move.index('--animation')+1] = 'stamp-lower-right'
            paths = run(parser.parse_args([*move, '--views', 'front-right', '--frames', ','.join(map(str, frames)),
                '--size', '480x480', '--output', str(dest/'motion-frames')]), root)
            images = []
            for path in paths:
                with Image.open(path) as im: images.append(im.convert('RGB'))
            deadlines = [round(f/30*100)*10 for f in [*frames, total]]
            images[0].save(dest/'drive-motion.gif', save_all=True, append_images=images[1:],
                duration=[b-a for a, b in zip(deadlines, deadlines[1:])], loop=0, optimize=False)
        print(f'Rendered {candidate}', flush=True)


def render_work_poses(root, game, stage):
    from gearwright_graphics.photoshoot import build_parser, run
    targets = json.loads((stage/'targets.json').read_text())
    for candidate in CANDIDATES:
        start, end = targets[candidate]['centre']['seatedFrames']
        run(build_parser().parse_args(['--vintage-story', str(game), '--mod', str(root),
            '--model', str(stage/candidate/'assembly.shape.json'), '--strict-textures',
            '--orthographic', '--orthographic-scale', '2.8', '--camera-target', '1,.9,.5',
            '--light-direction', '.6,.7,-1', '--views', 'front-right', '--animation', 'stamp-centre',
            '--frames', str((start+end)/2), '--size', '640x640',
            '--output', str(stage/candidate/'stamp-contact')]), root)


def publish(root):
    from PIL import Image, ImageSequence
    from gearwright_graphics.reviewer import ReviewCatalog
    root = Path(root).resolve(); managed = root/REVIEW_ROOT
    stage, current, backup = (managed/n for n in ('.current-build', 'current', '.current-old'))
    for path in (stage, current, backup): path.resolve().relative_to(root)
    motion_evidence = []
    for candidate in CANDIDATES:
        evidence = json.loads((stage/candidate/'clearance.json').read_text())
        shape = json.loads((stage/candidate/'assembly.shape.json').read_text())
        if evidence['collisions'] or evidence['parkedPaperObstructions']:
            raise ValueError(f'{candidate} has unresolved clipping or a parked map obstruction')
        if hashlib.sha256(json_bytes(shape)).hexdigest() != evidence['shapeSha256']:
            raise ValueError('Audit differs from the staged shape')
        for state in ('assembly', 'exposed-mechanism'):
            expected = compile_shape(design(candidate, state).shape)
            if json.loads((stage/candidate/f'{state}.shape.json').read_text()) != expected:
                raise ValueError('Current model source differs from the review package')
        frames = sorted((stage/candidate/'motion-frames').glob('front-right-stamp-lower-right-*.png'),
            key=lambda p: float(p.stem.rsplit('-', 1)[1]))
        if not frames: raise ValueError('Missing motion review')
        sheet = Image.new('RGB', (960, 720), (20, 23, 28))
        for i in range(12):
            with Image.open(frames[round(i*(len(frames)-1)/11)]) as im:
                sheet.paste(im.resize((240, 240), Image.Resampling.NEAREST), ((i % 4)*240, (i//4)*240))
        sheet.save(stage/candidate/'motion-phase-inspection.png')
        with Image.open(stage/candidate/'drive-motion.gif') as saved:
            durations = [im.info.get('duration', 0) for im in ImageSequence.Iterator(saved)]
        total = next(a['quantityframes']-1 for a in shape['animations'] if a['code'] == 'stamp-lower-right')
        if sum(durations) != round(total/30*100)*10:
            raise ValueError('Saved GIF duration differs from the authored 30 fps cycle')
        motion_evidence.append({'candidate': candidate, 'sourceLastFrame': total, 'sourceFps': 30,
            'decodedFrames': len(durations), 'durationMilliseconds': sum(durations),
            'file': f'{candidate}/drive-motion.gif', 'speed': 'Actual authored duration, 10 ms GIF precision'})
    contacts = json.loads((stage/CANDIDATES[1]/'cam-interpolation.json').read_text())
    for kind, values in contacts['contacts'].items():
        if max(values.values()) > contacts['contactAllowanceUnits'][kind]:
            raise ValueError('Cam interpolation exceeds its disclosed local relief')
    (stage/'motion-evidence.json').write_bytes(json_bytes(motion_evidence))
    write_targets(stage)
    manifest = json.loads((stage/'.gearwright-review.json').read_text())
    manifest['sourceSha256'] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    (stage/'.gearwright-review.json').write_bytes(json_bytes(manifest))
    catalog = ReviewCatalog(root, stage)
    if {c['id'] for c in catalog.candidates} != set(CANDIDATES):
        raise ValueError('Reviewer did not discover both candidates')
    if backup.exists(): shutil.rmtree(backup)
    if current.exists(): current.replace(backup)
    stage.replace(current)
    if backup.exists(): shutil.rmtree(backup)
    return current


def main():
    import argparse
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--build', action='store_true'); p.add_argument('--audit', action='store_true')
    p.add_argument('--render', action='store_true'); p.add_argument('--motion', action='store_true')
    p.add_argument('--publish', action='store_true'); p.add_argument('--candidate', choices=CANDIDATES)
    p.add_argument('--step', type=float, default=30); p.add_argument('--vintage-story', type=Path)
    p.add_argument('--contacts', action='store_true')
    p.add_argument('--work-stills', action='store_true')
    p.add_argument('--refresh-identical-shapes', action='store_true')
    args = p.parse_args(); root = Path.cwd(); stage = root/REVIEW_ROOT/'.current-build'
    if args.build: build_staging(root)
    if args.refresh_identical_shapes: refresh_identical_shapes(root, stage)
    if args.contacts:
        report = selector_sampling_report()
        (stage/CANDIDATES[1]/'cam-interpolation.json').write_bytes(json_bytes(report))
        print(json.dumps(report), flush=True)
    if args.audit:
        for candidate in (args.candidate,) if args.candidate else CANDIDATES:
            evidence = audit(candidate, args.step)
            (stage/candidate/'clearance.json').write_bytes(json_bytes(evidence))
            print(json.dumps({'candidate': candidate, 'collisions': len(evidence['collisions']),
                'parked': evidence['parkedPaperObstructions'], 'samples': evidence['sampleCount']}), flush=True)
    if args.render: render(root, args.vintage_story, stage, motion=args.motion)
    if args.work_stills: render_work_poses(root, args.vintage_story, stage)
    if args.publish: print(publish(root).relative_to(root))


if __name__ == '__main__': main()
