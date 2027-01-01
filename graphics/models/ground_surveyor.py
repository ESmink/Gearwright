"""Worldspike at the existing bottom-centre surveyor anchor."""
from copy import copy
from dataclasses import replace

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Vec3
from graphics.models.parts.worldspike import temporal_shape
from graphics.models.parts.worldspike_instrument import build_shape


def anchored(shape, code):
    offset = Vec3(-16, 0, -16)
    shape.id = code
    shape.elements = [
        replace(e, from_=e.from_+offset, to=e.to+offset,
                rotation_origin=e.rotation_origin+offset if e.rotation_origin is not None else None)
        if e.parent is None else e for e in shape.elements
    ]
    return shape


def rig_parts():
    source = temporal_shape()
    roots = {}
    for element in source.elements:
        roots[element.name] = roots.get(element.parent, element.name)
    animation = source.animations[0]
    # Keep the original band assets available at their existing codes.
    for suffix in ('left-band-link', 'right-band-link'):
        def includes(name):
            root = roots[name]
            return root.startswith(suffix + '-')

        shape = copy(source)
        shape.elements = [e for e in source.elements if includes(e.name)]
        shape.animations = [replace(animation, keyframes=tuple(
            replace(k, elements=type(k.elements)((name, pose) for name, pose in k.elements.items() if includes(name)))
            for k in animation.keyframes
        ))]
        yield anchored(shape, 'worldspike-' + suffix)


def build():
    package = ModelPackage('ground_surveyor')
    shape = anchored(build_shape(fitted=False), 'ground-surveyor')
    package.shape(shape, 'assets/gearwright/shapes/block/ground-surveyor.json')
    drive = anchored(build_shape(), 'worldspike-drive')
    package.shape(drive, 'assets/gearwright/shapes/block/worldspike-drive.json')
    for part in rig_parts():
        package.shape(part, f'assets/gearwright/shapes/block/{part.id}.json')
    return finish_workshop(package)
