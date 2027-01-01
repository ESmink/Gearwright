"""Approved A forged draw links, forked shoes and separated mounting surfaces.

Only Gearwright attachment geometry is emitted. The body stays a game asset.
"""
from dataclasses import replace
from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Vec3
from graphics.review.large_bellows import candidate_shape
from graphics.models.parts.large_bellows_motion import TOP_ROCKER, TOP_OUTPUT, LOWER_OUTPUT
from graphics.models.parts.large_bellows_fittings import repair_joints, draw_links
from graphics.models.parts.large_bellows_frame import upper_frame

DYNAMIC = {'gw-bellows-rod', 'gw-bellows-rocker', 'gw-bellows-plate-pin',
           'gw-bellows-lift-front', 'gw-bellows-lift-back'}


def mechanism(top=False):
    source = {'textureWidth': 16, 'textureHeight': 16, 'elements': [],
              'textures': {'plainoak': 'game:block/wood/plainoak'}}
    shape = candidate_shape(source, 'a-reinforced-wood', 'through-shaft')
    shape.id = 'large-bellows-' + ('top' if top else 'bottom')
    shape.elements = [e for e in shape.elements if e.name.startswith('gw-bellows-')]
    shape.animations = []
    shape._refs = {n: ref for n, ref in shape._refs.items() if n.startswith('gw-bellows-')}
    for i, element in enumerate(shape.elements):
        if (element.name.startswith('gw-bellows-rocker-pin-output') or
                    element.name.startswith('gw-bellows-rocker-strap-') and element.name.endswith('-output')):
            output = TOP_OUTPUT if top else LOWER_OUTPUT
            element = replace(element, from_=replace(element.from_, x=element.from_.x + output - 4.32),
                              to=replace(element.to, x=element.to.x + output - 4.32))
            shape.elements[i] = element
        if element.name in DYNAMIC:
            position = (*((TOP_ROCKER if top else (16.8, -2)) if element.name == 'gw-bellows-rocker' else (0, 0)),
                        element.from_.z)
            if element.name != 'gw-bellows-rocker': position = (0, 0, element.from_.z)
            if top and element.name.startswith('gw-bellows-lift-'):
                position = (0, 0, 3.2 if element.name.endswith('front') else 12.8)
            shape.elements[i] = replace(element, from_=Vec3.of(position), to=Vec3.of(position),
                rotation_origin=Vec3.of(position), rotation=Vec3(0, 0, 0))
        elif top and element.name.startswith('gw-bellows-rocker-pin-output'):
            shape.elements[i] = replace(element, from_=replace(element.from_, z=-5.5), to=replace(element.to, z=5.5))
        elif top and element.name.startswith('gw-bellows-rocker-pin-fulcrum'):
            shape.elements[i] = replace(element, from_=replace(element.from_, z=-7.5), to=replace(element.to, z=7.5))
    if top:
        shape.elements = [e for e in shape.elements if not e.name.startswith('gw-bellows-fulcrum-hanger-')]
        upper_frame(shape)
    repair_joints(shape)
    draw_links(shape, top=top)
    return shape


def build():
    package = ModelPackage('large_bellows')
    for top in (False, True):
        package.shape(mechanism(top), f'assets/gearwright/shapes/block/large-bellows-{("top" if top else "bottom")}.json')
    return finish_workshop(package)
