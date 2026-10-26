"""Direct upper-board attachment with the approved, leather-safe linkage."""
import math
from graphics.models.parts.large_bellows_motion import (
    TOP_ROCKER, TOP_OUTPUT, rotate, upper_pin, top_drive, lift_length, top_state, lower_angle,
)
TOP_CRANK = (24, 24)


def attachment_scene(document, *, top, both=False):
    from collections import OrderedDict
    from dataclasses import replace
    from gearwright_graphics.model import Shape, ElementRef, Keyframe
    from graphics.models.large_bellows import mechanism
    from graphics.models.parts.reciprocating_drive import rebuild_crank
    from graphics.review.lateral_motion_system import _crank_state, _pivot
    from graphics.review.large_bellows import (candidate_shape, import_bellows,
        add_chamber_pose, finish_animation)
    if not top:
        shape = candidate_shape(document, 'a-reinforced-wood', 'through-shaft')
    else:
        shape = mechanism(True)
        import_bellows(document, shape, exclude=('LINKAGE-1d',))
    crank = _crank_state(through=True, throw=3)
    rebuild_crank(crank, through=True)
    for texture in crank.textures.values():
        shape.texture(texture.key, texture.location, size=texture.size)
    prefix = 'inactive-' if both else ''
    mount = _pivot(shape, prefix + 'gw-shaft-mount', (24, 24, 8), rotation=(0, 90, 0))
    for e in crank.elements:
        e = replace(e, name=prefix + e.name, parent=prefix + e.parent if e.parent else mount.name)
        shape.elements.append(e)
        shape._refs[e.name] = ElementRef(shape.id, e.name)
    if not top:
        # The unused shaft can turn independently without moving a second linkage.
        for frame in shape.animations[0].keyframes:
            frame.elements['inactive-gw-crank-phase'] = {'rotationX': -frame.frame * 2,
                                                       'rotShortestDistanceX': False}
        return shape
    frames = []
    def bar(a, b):
        return {'offsetX': (a[0] + b[0]) / 2, 'offsetY': (a[1] + b[1]) / 2,
                'rotationZ': math.degrees(math.atan2(a[0] - b[0], b[1] - a[1]))}
    for phase in range(361):
        journal, input_pin, output, pin, angle, fill = top_state(phase)
        poses = OrderedDict((
            ('gw-crank-phase', {'rotationX': phase, 'rotShortestDistanceX': False}),
            ('gw-bellows-rod', bar(journal, input_pin)),
            ('gw-bellows-rocker', {'rotationZ': angle}),
            ('gw-bellows-plate-pin', {'offsetX': pin[0], 'offsetY': pin[1], 'rotationZ': 11.5 * fill}),
        ))
        for side in ('front', 'back'): poses['gw-bellows-lift-' + side] = bar(pin, output)
        add_chamber_pose(poses, set(shape._refs), lower_angle(fill), fill,
                         fill < top_state(phase - .1)[-1])
        frames.append(Keyframe(phase, poses))
    return finish_animation(shape, frames)


if __name__ == '__main__':
    values = [top_state(p)[-1] for p in range(361)]
    print('Upper fill range:', min(values), max(values), 'link length:', lift_length())
