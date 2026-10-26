"""Approved forged draw straps and forked board shoes for both connections."""
from dataclasses import replace
from graphics.review.large_bellows import _bearing, _z_pin
from graphics.review.lateral_motion_system import _pivot
from graphics.models.parts.large_bellows_motion import lift_length, lower_link_length


def repair_joints(shape):
    for index, element in enumerate(shape.elements):
        if '-bearing-seat-' in element.name:
            # Proud seat faces cannot share a plane with the post or pin ends.
            shape.elements[index] = replace(element,
                from_=replace(element.from_, x=element.from_.x - .08, z=element.from_.z - .06),
                to=replace(element.to, z=element.to.z + .06))
        elif element.name.startswith('gw-bellows-fulcrum-hanger-'):
            shape.elements[index] = replace(element,
                from_=replace(element.from_, z=element.from_.z - .06),
                to=replace(element.to, y=1.92, z=element.to.z + .06))


def draw_links(shape, *, top):
    obsolete = {e.name for e in shape.elements if e.name.startswith((
        'gw-bellows-lift-', 'gw-bellows-clevis-', 'gw-bellows-pin'))}
    shape.elements = [e for e in shape.elements if e.name not in obsolete]
    shape._refs = {n: r for n, r in shape._refs.items() if n not in obsolete}
    pin = shape._refs['gw-bellows-plate-pin']
    _z_pin(shape, 'gw-bellows-pin', pin, 0, 5.5 if top else 3.8)
    half = (lift_length() if top else lower_link_length()) / 2
    offset = 4.8 if top else 2.8
    for side, z in (('front', -offset), ('back', offset)):
        root = _pivot(shape, 'gw-bellows-lift-' + side, (0, 0, 8 + z))
        radius, width, depth = (.68, .5, .27) if top else (.52, .3, .2)
        for end, y in (('low', -half), ('high', half)):
            _bearing(shape, f'gw-bellows-lift-eye-{side}-{end}', root,
                     y, .32, radius, depth=depth + .04)
        shape.box('gw-bellows-lift-bar-' + side,
                  (-width, -half + radius, -depth), (width, half - radius, depth),
                  texture='#gw-iron', parent=root)
        # Fork cheeks leave a positive running gap beside each bronze eye.
        for cheek, cz in (('outer', z - .65), ('inner', z + .65)):
            lug = _pivot(shape, f'gw-bellows-shoe-{side}-{cheek}', (0, 0, cz), parent=pin)
            _bearing(shape, f'gw-bellows-shoe-eye-{side}-{cheek}', lug, 0, .32, .72 if top else .6, depth=.18)
            shape.box(f'gw-bellows-shoe-neck-{side}-{cheek}',
                (-.45, -1.32 if top else .6, -.18), (.45, -.72 if top else 1.07, .18),
                texture='#gw-iron', parent=lug)
        shape.box('gw-bellows-shoe-foot-' + side,
                  (-1.15, -1.56 if top else 1.05, z - .9), (1.15, -1.3 if top else 1.32, z + .9),
                  texture='#gw-iron', parent=pin)
