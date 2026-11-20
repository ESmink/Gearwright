"""Approved D arm, three temporal drives and braced frame: runtime partitions."""
from __future__ import annotations

from collections import OrderedDict
from copy import deepcopy
from dataclasses import replace
from math import floor, hypot

from gearwright_graphics.model import Animation, ElementRef, Keyframe, Vec3
from graphics.models.parts.cartography_surface import SURFACE
from graphics.models.parts import cartography_arm as arm
from graphics.models.parts import cartography_direct as direct

METADATA = {
    'approvalBasis': 'Maintainer approved reinforced D, with three direct temporal drives and the fast helical stamp, for runtime integration.',
    'reviewReference': 'generated/cartography-direct-review/current/d-direct-pulse/assembly.shape.json',
    'reviewedAssemblySha256': '4cf31102b6142a22b97336df9493fbe79c1524f9083ae594fce1b429cc7093ca',
    'reviewedSourceSha256': 'c403e24c5dc2fd2f1570149aded669592424f0dfb7db2cf2929b98a1379f8ef9',
    'materialRationale': 'Oak carries the braced frame; bronze carries supported shafts, journals and cam wear faces. Three temporal gears drive the retained rods directly. Leather forms belts and brake lining.',
}
OPERATIONS = ('register', 'copy', 'release')
FPS = 30


def candidate_shape(state='assembly'):
    return direct.design(state).shape


def work_pose(frame, u=.5, v=.5):
    """Integer authored pose; runtime interpolates consecutive frames identically."""
    state = direct.state_at(frame, u, v)
    old = state['old']; first = floor(old)
    a, b = (arm.drive_state(f, u, v, normal=False) for f in (first, first+1))
    mix = lambda x, y: x+(y-x)*(old-first)
    angles = {axis: mix(a[axis], b[axis]) for axis in ('a', 'b')}
    angles['z'] = state['z']
    belt_a = arm.belt_pose(arm.UPPER_LENGTH, .55, a['b']-a['a'])
    belt_b = arm.belt_pose(arm.UPPER_LENGTH, .55, b['b']-b['a'])
    pose = OrderedDict((
        ('lift-platform', {'offsetZ': state['lift']}),
        ('arm-a', {'rotationZ': angles['a']}),
        ('arm-b-input', {'rotationZ': angles['b']}),
        ('forearm-relative', {'rotationZ': angles['b']-angles['a']}),
        ('forearm-drive-belt-seam', {k: mix(value, belt_b[k]) for k, value in belt_a.items()}),
    ))
    for axis, x in direct.CENTRES.items():
        output = angles[axis] - (180 if axis == 'b' else 0)
        clutch = mix(a['clutch'][axis], b['clutch'][axis])
        brake = mix(a['brake'][axis], b['brake'][axis])
        pose.update({
            f'{axis}-fixed-output': {'rotationZ': angles[axis]},
            f'{axis}-clutch-collar': {'offsetZ': .1 * clutch},
            f'{axis}-selector-fork': {'offsetZ': .1 * clutch},
            f'{axis}-brake-shoe': {'offsetZ': -.06 * (1 - brake)},
            f'm-{axis}-output': {'rotationZ': output},
            f'{axis}-input-pulley': {'rotationZ': output},
            f'{axis}-power-belt-seam': arm.belt_pose(hypot(x, arm.SHOULDER[1] - direct.ROW_Y), .744, output * .704 / .744),
        })
    return pose


def sampled_pose(frame, u=.5, v=.5):
    first = floor(frame)
    a, b = work_pose(first, u, v), work_pose(first + 1, u, v)
    return {name: {key: value + (b[name][key] - value) * (frame - first)
                   for key, value in props.items()} for name, props in a.items()}


def runtime_shapes():
    assembly = candidate_shape()
    # Derive ownership from the approved animation, including every belt seam and selector.
    rest = dict(assembly.animations[0].keyframes[0].elements)
    moving = set()
    for element in assembly.elements:
        if element.name in rest or element.parent in moving:
            moving.add(element.name)
    by_name = {e.name: e for e in assembly.elements}
    ancestors = set()
    for name in moving:
        parent = by_name[name].parent
        while parent:
            ancestors.add(parent)
            parent = by_name[parent].parent
    result = {}
    # Retain the compact profile interface while storing D's linear helical rise.
    # Native playback is frozen; the runtime plan supplies the fast five-frame stroke.
    profile = []
    for frame in range(73):
        t = frame / 72
        angle = 90 * t ** 3 * (10 + t * (-15 + 6 * t))
        pose = OrderedDict((name, OrderedDict(props)) for name, props in rest.items())
        pose['lift-platform'] = OrderedDict(offsetZ=.6*angle/90)
        profile.append(Keyframe(frame, pose))
    profile = tuple(profile)
    for kind in ('frame', 'mechanism', 'inventory'):
        shape = deepcopy(assembly)
        shape.id = f'cartography-table-{kind}'
        if kind == 'frame':
            shape.elements = [e for e in shape.elements if e.name not in moving]
            shape.animations = []
        elif kind == 'mechanism':
            shape.elements = [e for e in shape.elements if e.name in moving | ancestors]
            shape.animations = [Animation(code.title(), code, 73, profile, 1, 'Stop', 'Hold') for code in OPERATIONS]
        else:
            # Inventory rendering has no animator: bake the reviewed parked pose.
            for index, element in enumerate(shape.elements):
                pose = rest.get(element.name, {})
                offset = Vec3(*(pose.get('offset' + axis, 0) for axis in 'XYZ'))
                rotation = Vec3(*(getattr(element.rotation, axis.lower()) + pose.get('rotation' + axis, 0)
                                  for axis in 'XYZ'))
                shape.elements[index] = replace(element,
                    from_=element.from_ + offset,
                    to=element.to + offset,
                    rotation_origin=(element.rotation_origin or element.from_) + offset,
                    rotation=rotation)
            shape.animations = []
        shape._refs = {e.name: ElementRef(shape.id, e.name) for e in shape.elements}
        result[kind] = shape
    return result
