"""Entrant A: the surveyor's drafting engine. Review-only source."""
from __future__ import annotations

from dataclasses import replace
from math import atan2, degrees, hypot
from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.model import Shape, Vec3, animate


METADATA = {
    'name': 'A | Surveyor drafting engine',
    'concept': 'An open oak drafting desk whose inclined map is worked by a captive two-axis plotting carriage. The temporal wheel feeds a compact enclosed reversing transmission, with a visible input axle and inclined output into the side lead screw. The drawer stores marker records for sharing.',
    'dimensions': '31.4 wide × 31.4 high × 16 deep model units; within 2 × 2 × 1 blocks.',
    'boundsUnits': [[0.55, 0, 0.41853], [31.4, 31.36698, 16]],
    'load/material rationale': 'Oak legs and stretchers carry the board. Brass straps stop joints loosening; bronze guide shoes, journals and screw nuts take sliding wear that wood would not tolerate at this scale. The modest moving load needs no iron frame. A compact brass transmission encloses the reduction and reversing cam rather than claiming a false exposed gear mesh.',
    'animation explanation': 'survey is 1440 frames, 48 seconds at 30 fps. The bridge finds three survey bands; the captive pen carriage moves, settles, touches the parchment surface and lifts. The temporal input makes one whole turn while the enclosed cam drives the reversing lead screw. Long holds keep the map readable. Frame 1439 closes all named target poses to frame 0, with one whole turn on the temporal input.',
    'intended comparison': 'Tests a familiar drafting-table silhouette with very open legs, a large inclined parchment map and precise purposeful linear movement, against more cabinet-like or instrument-like alternatives.',
    'intentionalContacts': [
        ['temporal-hub', 'temporal-spindle'],
    ],
    'contact rationale': 'The temporal hub is bored onto its stationary spindle. Spokes clear the spindle swept radius; lead-screw journals are split open housings with geometric clearance.',
    'animation targets': ['plotting-bridge', 'pen-shuttle', 'pen-lift', 'lead-screw', 'temporal'],
}


def _tilted_pivot(shape, name, origin, rotation, parent=None):
    ref = shape.pivot(name, origin, parent=parent)
    shape.elements[-1] = replace(shape.elements[-1], rotation=Vec3.of(rotation))
    return ref


def _wheel(shape, name, origin, radius, texture, teeth, parent=None):
    """Open octagonal wheel, with each cuboid authored locally to its axle."""
    pivot = shape.pivot(name, origin, parent=parent)
    # Open rim gives the temporal gear an unmistakable actual gear silhouette.
    for index in range(8):
        angle = index * 45
        shape.box(f'{name}-rim-{index}', (-radius * .405, radius * .76, -.43),
                  (radius * .405, radius * .98, .43), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, angle), parent=pivot)
    for index in range(teeth):
        angle = index * 360 / teeth
        shape.box(f'{name}-tooth-{index}', (-.38, radius * .89, -.4),
                  (.38, radius * 1.09, .4), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, angle), parent=pivot)
    for index, angle in enumerate((0, 90, 180, 270)):
        shape.box(f'{name}-spoke-{index}', (-.27, .72, -.29),
                  (.27, radius * .79, .29), texture=texture,
                  rotation_origin=(0, 0, 0), rotation=(0, 0, angle), parent=pivot)
    shape.box(f'{name}-hub', (-.65, -.65, -.53), (.65, .65, .53),
              texture=texture, parent=pivot)
    return pivot


def candidate_shape() -> Shape:
    shape = Shape('cartography-drafting')
    oak = shape.texture('oak', 'game:block/wood/planks/oak1', size=(32, 32))
    brass = shape.texture('brass', 'game:block/metal/plate/brass', size=(32, 32))
    bronze = shape.texture('bronze', 'game:block/metal/sheet/tinbronze1', size=(32, 32))
    turquoise = shape.texture('temporal', 'game:item/resource/temporalgear', size=(32, 32))
    chart = shape.texture('chart', 'game:item/lore/map1', size=(32, 32))

    # Broad low feet, four legs, side stretchers and rear diagonal: empty legroom.
    for side, x in (('left', 2.0), ('right', 27.6)):
        shape.box(f'{side}-foot', (x - 1.4, 0, .8), (x + 3.8, 1.2, 15.2), texture=oak)
        for end, z, height in (('front', 1.8, 16.5), ('rear', 11.6, 23.2)):
            shape.box(f'{side}-{end}-leg', (x, 1.2, z), (x + 2.4, height, z + 2.2), texture=oak)
            shape.box(f'{side}-{end}-strap', (x - .1, 13.3 if end == 'front' else 20, z - .1),
                      (x + 2.5, 14 if end == 'front' else 20.7, z + 2.3), texture=brass)
        shape.box(f'{side}-stretcher', (x + .2, 6, 3.8), (x + 2.2, 7.5, 11.6), texture=oak)
    shape.box('rear-lower-stretcher', (4.4, 6, 11.8), (27.6, 7.5, 13.4), texture=oak)
    shape.box('front-apron', (4.4, 14.5, 1.9), (27.6, 16.3, 3.5), texture=oak)
    shape.box('rear-apron', (4.4, 21.8, 11.6), (27.6, 23.2, 13.8), texture=oak)
    # Both centreline ends are buried in the rear legs, not merely near them.
    brace_length = hypot(24, 15.8)
    shape.box('rear-diagonal', (3.4, 6.7, 12.1), (4.6, 6.7 + brace_length, 13.1),
              texture=oak, rotation_origin=(4, 6.7, 12.6),
              rotation=(0, 0, -degrees(atan2(24, 15.8))))

    # The whole desk plane uses one hierarchy. Local XY is the chart plane;
    # local -Z points toward the reader, and is where the pen lives.
    desk = _tilted_pivot(shape, 'drafting-plane', (16, 16.4, 1.5), (55, 0, 0))
    shape.box('drafting-board', (-15.1, -.3, -.1), (15.1, 14.1, 1.0), texture=oak, parent=desk)
    for side, x in (('left', -14), ('right', 11.8)):
        shape.box(f'{side}-front-board-saddle', (x, .3, .9), (x + 2.2, 3, 1.8), texture=oak, parent=desk)
    # The drawer hangs from rails fastened continuously to the board underside.
    for side, x in (('left', -5.6), ('right', 4.8)):
        shape.box(f'drawer-{side}-underside-rail', (x, 2, .9), (x + .8, 12, 1.7), texture=oak, parent=desk)
    for side, x in (('left', 10.4), ('right', 20.8)):
        shape.box(f'drawer-{side}-runner', (x, 13.8, 5.1), (x + .8, 14.4, 11.2), texture=oak)
        for end, z, top in (('front', 5.7, 18), ('rear', 10.4, 21.5)):
            shape.box(f'drawer-{side}-{end}-hanger', (x, 14.1, z), (x + .8, top, z + .6), texture=oak)
    shape.box('chart-parchment', (-11.9, .55, -.23), (11.9, 13.35, -.11),
              texture=chart, uv=(0, 0, 32, 32), parent=desk)
    for side, x in (('left', -14.4), ('right', 13.5)):
        shape.box(f'{side}-guide-bed', (x, .25, -.75), (x + .9, 13.6, -.11), texture=oak, parent=desk)
        shape.box(f'{side}-guide', (x + .31, .3, -1.01), (x + .59, 13.55, -.76), texture=bronze, parent=desk)
    shape.box('pencil-ledge', (-12.8, -.55, -1.1), (12.8, .15, -.1), texture=oak, parent=desk)
    for side, x in (('left', -11.9), ('right', 10.9)):
        shape.box(f'{side}-paper-clip', (x, 12.85, -.35), (x + 1, 13.55, -.24), texture=brass, parent=desk)
    # Tick marks are scale engravings, distinct from the chart's printed terrain.
    for index in range(12):
        x = -11 + index * 2
        shape.box(f'ruler-tick-{index}', (x, -.32, -1.16), (x + .12, -.05, -1.11), texture=bronze, parent=desk)

    # A captive brass lead screw at the left outside edge. Square-collar
    # flights make its slow rotation readable without a helical mesh.
    screw = shape.pivot('lead-screw', (-14.9, 6.7, -1.45), parent=desk)
    shape.box('lead-screw-shaft', (-.14, -6.7, -.14), (.14, 7.8, .14), texture=bronze, parent=screw)
    for index in range(13):
        y = -6 + index
        shape.box(f'lead-flight-{index}', (-.24, y, -.24), (.24, y + .2, .24),
                  texture=brass, rotation_origin=(0, y, 0), rotation=(0, index * 45, 0), parent=screw)
    for label, y in (('lower', .05), ('upper', 13.4)):
        for edge, start, end in (
            ('outer', (-15.3, y, -1.85), (-15.13, y + .38, -.13)),
            ('inner', (-14.67, y, -1.85), (-14.5, y + .38, -.13)),
            ('front', (-15.13, y, -1.85), (-14.67, y + .38, -1.68)),
            ('back', (-15.13, y, -1.22), (-14.67, y + .38, -.13)),
        ):
            shape.box(f'screw-{label}-journal-{edge}', start, end, texture=bronze, parent=desk)

    # The bridge clears the chart by over one unit. Each shoe is a U-channel
    # around its guide, so the animated structure never passes through a rail.
    bridge = shape.pivot('plotting-bridge', (0, 7, -1.7), parent=desk)
    shape.box('plotting-crossbeam', (-14.3, -.23, -.5), (14.3, .23, -.05), texture=brass, parent=bridge)
    # Open screw-nut housing surrounds the thread envelope without hiding it.
    # It joins the left guide shoe; the internal threaded face is not modelled.
    for label, start, end in (
        ('front', (-15.45, -.55, -.3), (-14.35, .55, -.11)),
        ('back', (-15.45, -.55, .61), (-14.35, .55, .8)),
        ('outer', (-15.45, -.55, -.11), (-15.26, .55, .61)),
        ('inner', (-14.54, -.55, -.11), (-14.35, .55, .61)),
    ):
        shape.box('screw-nut-' + label, start, end, texture=bronze, parent=bridge)
    for side, x in (('left', -13.95), ('right', 13.95)):
        shape.box(f'{side}-shoe-cap', (x - .55, -.65, -.08), (x + .55, .65, .24), texture=bronze, parent=bridge)
        for edge, dx in (('outer', -.55), ('inner', .35)):
            shape.box(f'{side}-shoe-{edge}', (x + dx, -.65, .24), (x + dx + .2, .65, .85), texture=bronze, parent=bridge)
    pen = shape.pivot('pen-shuttle', (-6, 0, -.6), parent=bridge)
    shape.box('pen-shuttle-top', (-.7, -.6, -.3), (.7, .6, -.04), texture=bronze, parent=pen)
    for edge, lo, hi in (('lower', -.65, -.3), ('upper', .3, .65)):
        shape.box(f'pen-carriage-{edge}-cheek', (-.7, lo, -.04), (.7, hi, .65), texture=bronze, parent=pen)
    shape.box('pen-carriage-back', (-.7, -.65, .6), (.7, .65, .8), texture=bronze, parent=pen)
    shape.box('pen-offset-arm', (-.5, -.8, -.2), (.5, -.45, .12), texture=brass, parent=pen)
    for side, lo, hi in (('left', -.5, -.3), ('right', .3, .5)):
        shape.box(f'pen-guide-{side}', (lo, -1.5, -.2), (hi, -.75, .9), texture=bronze, parent=pen)
    # The stem traverses a clearance opening ahead of the crossbeam.
    nib = shape.pivot('pen-lift', (0, -1.15, 0), parent=pen)
    shape.box('pen-holder', (-.24, -.14, -.2), (.24, .14, 1.3), texture=brass, parent=nib)
    shape.box('pen-nib', (-.1, -.12, 1.3), (.1, .12, 1.65), texture=bronze, parent=nib)

    # Power source at the crest, supported from the board and rear apron.
    shape.box('clockwork-pedestal', (2.5, 23, 13.5), (9.4, 23.8, 16), texture=oak)
    for label, x in (('left', 3), ('right', 8)):
        shape.box(f'clockwork-{label}-cheek', (x, 23.8, 15.55), (x + 1, 28.4, 16), texture=oak)
    shape.box('temporal-spindle', (5.1, 27.35, 14.05), (5.9, 28.15, 15.85), texture=bronze)
    temporal = _wheel(shape, 'temporal', (5.5, 27.75, 14.9), 3.3, turquoise, 12)
    # Rear case takes the input spindle; its return leg joins the inclined output.
    shape.box('transmission-rear-case', (.55, 26, 15.55), (6.3, 28.4, 16), texture=brass)
    shape.box('transmission-return-case', (.55, 26, 13.6), (1.65, 28.4, 16), texture=brass)
    shape.box('transmission-output-case', (-15.45, 14.5, -2), (-14.35, 16, -.9), texture=brass, parent=desk)
    shape.box('register-drawer', (11, 11.9, 5.1), (21, 14.1, 11.2), texture=oak)
    shape.box('register-drawer-pull', (15, 12.5, 4.7), (17, 13.1, 5.1), texture=brass)

    # 48-second cycle, with deliberate survey holds and eased starts/stops.
    # Plotting y and x are local to the inclined board.
    cycle = animate(shape, 'Survey', 'survey', 1440, version=1,
                    on_activity_stopped='EaseOut', on_animation_end='Repeat')
    poses = [
        (0, 0, 0, 0), (90, 0, 0, 0),
        (150, .4, 1, 0), (270, 2.6, 8, 0), (300, 2.8, 8.2, 0),
        (330, 2.8, 8.2, .42), (375, 2.8, 8.2, .42), (405, 2.8, 8.2, 0),
        (480, 2.8, 8.2, 0), (540, 2.3, 7.8, 0), (690, -2.8, 14, 0),
        (720, -3, 14.2, 0), (750, -3, 14.2, .42), (795, -3, 14.2, .42),
        (825, -3, 14.2, 0), (900, -3, 14.2, 0),
        (960, -2.5, 13.5, 0), (1080, .9, 4.3, 0), (1110, 1, 4, 0),
        (1140, 1, 4, .42), (1185, 1, 4, .42), (1215, 1, 4, 0),
        (1260, 1, 4, 0), (1290, .9, 3.5, 0), (1380, 0, 0, 0), (1439, 0, 0, 0),
    ]
    for frame, band, marker, down in poses:
        cycle.keyframe(frame, bridge, offsetY=band)
        cycle.keyframe(frame, pen, offsetX=marker)
        cycle.keyframe(frame, nib, offsetZ=down)
        cycle.keyframe(frame, screw, rotationY=band * 180, rotShortestDistanceY=False)
        cycle.keyframe(frame, temporal, rotationZ=360 * frame / 1439, rotShortestDistanceZ=False)
    shape.add_animation(cycle.build())
    return shape


def main():
    shape = candidate_shape()
    compile_shape(shape)
    print(f'Compiled {len(shape.elements)} elements; survey 1440 frames / 48 seconds.')


if __name__ == '__main__':
    main()
