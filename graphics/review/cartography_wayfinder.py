"""Entrant D: a wayfinder chart bureau, for the approval tournament only."""
from __future__ import annotations

from dataclasses import replace

from gearwright_graphics.model import Shape, Vec3, animate


METADATA = {
    'name': 'D | Wayfinder chart bureau',
    'concept': 'A broad printed map rises above an open oak bureau. A corner-mounted open locator inspects three marked chart sites; an exposed turquoise temporal gear occupies the opposite shoulder. Small map-card slots and a shallow exchange tray explain the archive and sharing role.',
    'dimensions': '31.6 wide × 30.66 high × 15.8 deep model units; approximately 2 × 2 × 1 blocks.',
    'boundsUnits': [[0, 0, 0], [31.6, 30.65736, 15.8]],
    'load/material rationale': 'Two oak trestles, a rear stretcher and thick chart rails carry the board without a metal frame. Brass is limited to the light locator arm, clips and joint straps. Bronze takes the rotating journal and temporal spindle wear, where wood would loosen; the slow instrument needs neither iron nor steel. A compact oak input case rises from the temporal axle to the timber head drive rail; a supported output case and bronze quill connect the rail to the locator hinge behind the chart. The quill passes through the board as a fixed bearing sleeve.',
    'animation': 'survey: 1560 frames / 52 seconds at 30 fps. The locator holds over three small cross markers at -20, -66 and -40 degrees, easing into each traverse and settling by less than one third of a degree before inspection. The open temporal gear makes one uninterrupted slow revolution. A small index tab on the arm shows its orientation. All moving geometry remains anchored to two fixed bronze journals.',
    'animation explanation': 'The locator remains parallel to the map, with an open sight ring instead of opaque glass. The cross markers remain visible through its aperture during the inspection holds. The enclosed intermittent drive occupies the connected rear cases and head rail; its visible input spindle and output quill are supported at both ends. Rotation only: no telescoping, drifting children, or unconnected moving rods. Every named cuboid returns to its first world-space pose.',
    'temporal reference': 'Consulted installed game shape survival:shapes/item/gear-temporal.json and its game:item/resource/temporalgear texture. Retained the distinctive toothed turquoise source and three broad spokes rather than adding a hand-wheel handle.',
    'intentionalContacts': [
        ['temporal-hub', 'temporal-spindle'],
        ['locator-bearing-pin', 'locator-fixed-journal'],
    ],
}


def _tilt(shape, name, origin, degrees, parent=None):
    pivot = shape.pivot(name, origin, parent=parent)
    shape.elements[-1] = replace(shape.elements[-1], rotation=Vec3(degrees, 0, 0))
    return pivot


def _open_ring(shape, name, center, radius, width, depth, texture, parent):
    """Eight tangent cuboids, retaining an actual open central aperture."""
    ring = shape.pivot(name, center, parent=parent)
    for index in range(8):
        shape.box(f'{name}-edge-{index}',
                  (-radius * .4143, radius - width, -depth / 2),
                  (radius * .4143, radius, depth / 2),
                  texture=texture, rotation_origin=(0, 0, 0),
                  rotation=(0, 0, index * 45), parent=ring)
    return ring


def candidate_shape() -> Shape:
    shape = Shape('cartography-wayfinder')
    oak = shape.texture('oak', 'game:block/wood/planks/oak1', size=(32, 32))
    brass = shape.texture('brass', 'game:block/metal/plate/brass', size=(32, 32))
    bronze = shape.texture('bronze', 'game:block/metal/sheet/tinbronze1', size=(32, 32))
    turquoise = shape.texture('temporal', 'game:item/resource/temporalgear', size=(32, 32))
    chart = shape.texture('chart', 'game:item/lore/map1', size=(32, 32))

    # The full-width sill is a working writing surface; the broad opening below
    # distinguishes a bureau from a closed storage cabinet.
    for side, x in (('left', 1.4), ('right', 27.8)):
        shape.box(f'{side}-foot', (x - 1.4, 0, .5), (x + 3.4, 1.1, 15.8), texture=oak)
        shape.box(f'{side}-front-leg', (x, 1.1, 2), (x + 2, 14.4, 4.2), texture=oak)
        shape.box(f'{side}-rear-leg', (x, 1.1, 11.7), (x + 2, 28.8, 14), texture=oak)
        shape.box(f'{side}-side-stretcher', (x + .2, 5.7, 4.2), (x + 1.8, 7.1, 11.7), texture=oak)
        shape.box(f'{side}-front-band', (x - .08, 12.3, 1.92), (x + 2.08, 12.85, 4.28), texture=brass)
    shape.box('rear-low-stretcher', (3.4, 5.7, 12), (27.8, 7.1, 13.5), texture=oak)
    shape.box('writing-sill', (.4, 14.4, 0), (31.6, 15.6, 9.5), texture=oak)
    shape.box('front-apron', (3.4, 12.6, 3), (27.8, 14.4, 4.1), texture=oak)
    shape.box('head-drive-rail', (2.2, 28.8, 10.6), (29.8, 30.1, 12.5), texture=oak)
    shape.box('head-left-strap', (2.1, 28.7, 10.5), (2.65, 30.2, 12.6), texture=brass)
    shape.box('head-right-strap', (29.25, 28.7, 10.5), (29.85, 30.2, 12.6), texture=brass)

    # A modest backward inclination, not a horizontal plotting bed. All chart
    # children are relative to this pivot's from coordinate.
    board = _tilt(shape, 'chart-plane', (16, 15.8, 5.2), 14)
    shape.box('chart-board', (-9.5, 0, 0), (15, 14.8, .75), texture=oak, parent=board)
    shape.box('printed-map', (-8.25, 1.0, -.13), (13.75, 13.6, -.01),
              texture=chart, uv=(0, 0, 32, 32), parent=board)
    shape.box('chart-left-stile', (-9.8, -.2, -.45), (-8.3, 15.2, 0), texture=oak, parent=board)
    shape.box('chart-right-stile', (13.8, -.2, -.45), (15.3, 15.2, 0), texture=oak, parent=board)
    shape.box('chart-upper-rail', (-8.3, 13.65, -.45), (13.8, 15.2, 0), texture=oak, parent=board)
    shape.box('chart-lower-rail', (-8.3, -.2, -.45), (13.8, .95, 0), texture=oak, parent=board)
    shape.box('lower-pencil-stop', (-8.2, -.45, -1.0), (13.7, -.05, -.45), texture=oak, parent=board)
    for name, x in (('left', -7.7), ('right', 12.5)):
        shape.box(f'{name}-map-clip', (x, 12.95, -.25), (x + .8, 13.8, -.14), texture=brass, parent=board)
    for i in range(10):
        x = -6.8 + i * 2
        shape.box(f'scale-engraving-{i}', (x, .1, -.485), (x + .1, .45, -.46), texture=bronze, parent=board)

    # Rear output case stands on the right rear post and joins the head rail.
    # Its quill shares the chart normal, rather than a floating vertical rod.
    shape.box('locator-output-case', (27.15, 25.8, 10.2), (29.3, 29.3, 12.3), texture=oak)
    shape.box('locator-output-quill', (11.66, 11.66, -.3), (12.34, 12.34, 3.8), texture=bronze, parent=board)
    shape.box('locator-bearing-foot', (11.1, 11.1, -.3), (12.9, 12.9, .15), texture=brass, parent=board)

    # Three registration crosses give each hold a specific chart location.
    # These are flat on the paper and remain visible inside the open sight.
    for index, (x, y) in enumerate(((8.18648, 1.52243), (1.81397, 7.46489), (4.83392, 3.4586))):
        shape.box(f'chart-site-{index}-horizontal', (x - .36, y - .055, -.17), (x + .36, y + .055, -.135), texture=brass, parent=board)
        shape.box(f'chart-site-{index}-vertical', (x - .055, y - .36, -.17), (x + .055, y + .36, -.135), texture=brass, parent=board)

    # A small rotating open locator, hinged at the map's upper-right corner.
    # The shaft penetrates its journal; all other pieces clear the fixed board.
    shape.box('locator-fixed-journal', (11.35, 11.35, -.8), (12.65, 12.65, -.3), texture=bronze, parent=board)
    locator = shape.pivot('locator-sweep', (12, 12, -1.5), parent=board)
    shape.box('locator-bearing-pin', (-.27, -.27, .2), (.27, .27, 1.2), texture=bronze, parent=locator)
    shape.box('locator-hub-face', (-.65, -.65, -.25), (.65, .65, .2), texture=brass, parent=locator)
    shape.box('locator-arm', (-.2, -9.8, -.15), (.2, -.65, .15), texture=brass, parent=locator)
    _open_ring(shape, 'locator-sight', (0, -11.15, 0), 1.45, .25, .35, brass, locator)
    shape.box('locator-index-tab', (.3, -1.3, -.15), (1.05, -.95, .15), texture=bronze, parent=locator)
    # Tiny opposed reticle tabs preserve the middle of the map as open print.
    shape.box('locator-reticle-left', (-1.2, -11.24, -.22), (-.75, -11.06, -.16), texture=bronze, parent=locator)
    shape.box('locator-reticle-right', (.75, -11.24, -.22), (1.2, -11.06, -.16), texture=bronze, parent=locator)

    # Separate exposed source on the left shoulder: turquoise open rim, teeth,
    # three broad spokes, and an axle held by the tall timber rear leg.
    # The enclosed input case rises continuously to the head transmission rail.
    # Its lower end is carried directly by the left rear post.
    shape.box('temporal-bearing-block', (2.5, 25.25, 9.8), (5.8, 29.3, 12.3), texture=oak)
    shape.box('temporal-input-bearing', (3.4, 25.59, 9.4), (4.8, 26.99, 9.8), texture=bronze)
    shape.box('temporal-spindle', (3.81, 26.0, 4.3), (4.39, 26.58, 11.5), texture=bronze)
    temporal = shape.pivot('temporal-turn', (4.1, 26.29, 4.7))
    _open_ring(shape, 'temporal-rim', (0, 0, 0), 2.75, .54, .75, turquoise, temporal)
    for i in range(12):
        shape.box(f'temporal-tooth-{i}', (-.38, 2.54, -.37), (.38, 3.25, .37),
                  texture=turquoise, rotation_origin=(0, 0, 0), rotation=(0, 0, i * 30), parent=temporal)
    for i in range(3):
        shape.box(f'temporal-spoke-{i}', (-.3, .45, -.29), (.3, 2.35, .29),
                  texture=turquoise, rotation_origin=(0, 0, 0), rotation=(0, 0, i * 120), parent=temporal)
    shape.box('temporal-hub', (-.6, -.6, -.44), (.6, .6, .44), texture=turquoise, parent=temporal)
    shape.box('temporal-axle-cap', (-.39, -.39, -.66), (.39, .39, -.44), texture=bronze, parent=temporal)

    # Four explicit card slots, rather than a wall of drawers. The open sides
    # show the sheets are removable. The exchange tray lies at hand height.
    shape.box('archive-bottom', (.9, 15.6, 4.0), (6.0, 16.2, 9.4), texture=oak)
    shape.box('archive-back', (.9, 16.2, 8.8), (6.0, 21.2, 9.4), texture=oak)
    for i in range(5):
        x = .9 + i * 1.2
        shape.box(f'archive-divider-{i}', (x, 16.2, 4.0), (x + .28, 19.8, 8.8), texture=oak)
    for i in range(4):
        x = 1.38 + i * 1.2
        shape.box(f'marker-card-{i}', (x, 16.2, 4.9), (x + .18, 20.5 - i * .38, 8.4),
                  texture=chart, uv=(0, 0, 10, 20))
        shape.box(f'marker-card-tab-{i}', (x - .1, 19.5 - i * .38, 5.5), (x + .28, 20.2 - i * .38, 6.2), texture=brass)
    shape.box('exchange-tray-base', (14.2, 15.6, .8), (21.1, 15.95, 4.5), texture=oak)
    for label, x in (('left', 14.2), ('right', 20.7)):
        shape.box(f'exchange-{label}-lip', (x, 15.95, .8), (x + .4, 16.5, 4.5), texture=oak)
    shape.box('exchange-back-lip', (14.6, 15.95, 4.1), (20.7, 16.5, 4.5), texture=oak)
    shape.box('exchange-map-card', (15, 15.96, .9), (20.2, 16.08, 3.8), texture=chart, uv=(0, 0, 32, 32))

    cycle = animate(shape, 'Survey', 'survey', 1560, version=1,
                    on_activity_stopped='EaseOut', on_animation_end='Repeat')
    # Three precise inspection holds, with shallow shoulders and tiny settling.
    survey = [(0, -20), (180, -20), (210, -20.7), (480, -65.2),
              (510, -66.25), (528, -66), (690, -66), (720, -65.5),
              (870, -40.7), (900, -39.8), (918, -40), (1110, -40),
              (1140, -39.6), (1480, -20.6), (1510, -19.85),
              (1528, -20), (1559, -20)]
    for frame, angle in survey:
        cycle.keyframe(frame, locator, rotationZ=angle)
        cycle.keyframe(frame, temporal, rotationZ=360 * frame / 1559,
                       rotShortestDistanceZ=False)
    shape.add_animation(cycle.build())
    return shape
