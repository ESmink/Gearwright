"""Review-only entrant B: a timber survey desk with two anchored index arms.

No runtime output is owned here. The tournament coordinator compiles this Shape
into its single managed decision package. All child coordinates are engine-local.
"""

from __future__ import annotations

from math import atan2, degrees, hypot

from gearwright_graphics.model import Shape, animate


METADATA = {
    "name": "B | The Triangulator",
    "concept": (
        "A sloping survey desk on two open oak trestles. An open left clock "
        "cage carries the temporal gear; two slim, independently mounted index "
        "arms check separate halves of a broad, visibly drawn map. A shallow "
        "card catalogue below the map suggests stored and shared discoveries."
    ),
    "dimensions": "32 wide x 32 high x 16 deep model-unit envelope (2 x 2 x 1 blocks).",
    "boundsUnits": [[0.5, 0, 0.5], [31.5, 32, 15.5]],
    "materials/load rationale": (
        "Oak feet, trestles, stretcher and thick drawing board carry static loads. "
        "Small bronze pins and replaceable bushings take repeated sliding wear, "
        "which bare wood would loosen. Brass is limited to the low-load instrument "
        "rails, clock plates and card pulls; copper would deform at the pins. "
        "The visible turquoise temporal gear enters a compact covered clock drive; "
        "its enclosed bronze cam train feeds the timber transmission rail beneath "
        "both instrument spindles. No iron or steel is warranted by this slow desk."
    ),
    "animation description": (
        "survey: 1500 frames, 50 seconds at 30 fps. The left sight sweeps from "
        "-21 to +24 degrees and settles before the right index checks its second "
        "site from +18 to -21 degrees. Reading holds separate the alternating "
        "checks and return strokes. Both remain on fixed bronze spindles. The "
        "temporal wheel makes one complete revolution; every named cuboid closes "
        "its actual joint pose at frame 1499."
    ),
    "animationTargets": ["left-survey-arm", "right-index-arm", "temporal-wheel"],
    "intentionalContacts": [
        ["left-spindle", "left-arm-bushing"],
        ["right-spindle", "right-arm-bushing"],
        ["temporal-spindle", "temporal-hub"],
    ],
    "contactRationale": (
        "Only the two instrument bushings and temporal hub enclose their fixed "
        "bronze axles. Gear spokes start beyond the complete shaft envelope. "
        "The clock spindle terminates at the covered drive face; no exposed "
        "unmeshed follower is animated. Static timber mortises and drawer hangers "
        "are construction joints, not independent moving mechanisms."
    ),
    "textureInspection": [
        "survival:block/wood/planks/oak1", "survival:block/wood/debarked/oak",
        "survival:block/metal/sheet/brass1", "survival:block/metal/sheet/tinbronze1",
        "survival:item/resource/temporalgear", "survival:block/cloth/paper/blank-large",
        "survival:block/coal/charcoal",
    ],
    "reviewNotes": (
        "The drawn coastline, river, contour steps, compass and connected square "
        "settlement marks are shallow cuboids, not a new texture. The arms have "
        "separate ten-unit reaches and stay outside a six-unit central corridor. "
        "An open corner cage exposes the temporal wheel from both faces. The "
        "clock drive descends behind it into a covered rail beneath the map, "
        "ending directly below the two instrument mounts. The sloping support "
        "rails follow the board underside instead of cutting its front corners."
    ),
}


def _line(shape, name, a, b, width, height, texture, *, parent=None):
    """Thin drawing stroke in its parent's X/Z plane."""
    dx, dz = b[0] - a[0], b[1] - a[1]
    length = hypot(dx, dz)
    shape.box(name, (a[0], height, a[1] - width / 2),
              (a[0] + length, height + .025, a[1] + width / 2),
              texture=texture, uv=(0, 0, 4, 4), parent=parent,
              rotation_origin=(a[0], height, a[1]),
              rotation=(0, -degrees(atan2(dz, dx)), 0))


def _gear(shape, name, centre, radius, texture, *, teeth=8):
    pivot = shape.pivot(name, centre, group="clockwork")
    for i in range(teeth):
        angle = i * 360 / teeth
        shape.box(f"{name}-rim-{i}", (-radius * .42, radius * .67, 0),
                  (radius * .42, radius * .98, .42), texture=texture,
                  uv=(4, 4, 10, 10), parent=pivot,
                  rotation_origin=(0, 0, .21), rotation=(0, 0, angle))
        shape.box(f"{name}-tooth-{i}", (-.23, radius * .94, .02),
                  (.23, radius + .27, .4), texture=texture,
                  uv=(5, 5, 9, 9), parent=pivot,
                  rotation_origin=(0, 0, .21), rotation=(0, 0, angle))
    for i in range(4):
        shape.box(f"{name}-spoke-{i}", (-.19, .60, .08),
                  (.19, radius * .8, .34), texture=texture,
                  uv=(5, 5, 9, 9), parent=pivot,
                  rotation_origin=(0, 0, .21), rotation=(0, 0, i * 90))
    hub_name = "temporal-hub" if name == "temporal-wheel" else "follower-hub"
    shape.box(hub_name, (-.45, -.45, -.05), (.45, .45, .49),
              texture="#bronze", parent=pivot, uv=(0, 0, 6, 6))
    return pivot


def candidate_shape() -> Shape:
    shape = Shape("cartography-triangulator")
    for key, path, size in (
        ("oak", "survival:block/wood/planks/oak1", (32, 32)),
        ("timber", "survival:block/wood/debarked/oak", (32, 32)),
        ("brass", "survival:block/metal/sheet/brass1", (32, 32)),
        ("bronze", "survival:block/metal/sheet/tinbronze1", (32, 32)),
        ("temporal", "survival:item/resource/temporalgear", (16, 16)),
        ("paper", "survival:block/cloth/paper/blank-large", (128, 128)),
        ("ink", "survival:block/coal/charcoal", (32, 32)),
    ):
        shape.texture(key, path, size=size)

    # Wide feet resist the inclined board's overturning moment. The unboxed
    # knee-space and broad oak stretcher are intentional silhouette features.
    for side, x in (("left", 3), ("right", 29)):
        shape.box(f"{side}-foot", (x - 2.5, 0, .5), (x + 2.5, 1.8, 15.5), texture="#timber")
        shape.box(f"{side}-trestle", (x - 1.25, 1.8, 6.4), (x + 1.25, 20.5, 9.6), texture="#timber")
        for z in (3.6, 12.4):
            # Feet converge into the trestle rather than splaying outside the
            # shallow footprint. Each upper end meets the inclined bearer.
            top = 21.1 if z < 8 else 18.6
            shape.box(f"{side}-knee-{z}", (x - .7, top - 7.1, z - .6),
                      (x + .7, top + .55, z + .6), texture="#timber",
                      rotation_origin=(x, top, z), rotation=(-32 if z < 8 else 32, 0, 0))
        shape.box(f"{side}-foot-band", (x - 1.4, 1.8, 6.25),
                  (x + 1.4, 2.45, 9.75), texture="#bronze")
    shape.box("low-stretcher", (3, 6, 7), (29, 8, 9), texture="#timber")
    for x in (3, 29):
        shape.box(f"stretcher-peg-{x}", (x - .3, 5.7, 6.8), (x + .3, 8.3, 9.2), texture="#timber")

    desk = shape._element("inclined-drawing-board", (16, 22, 8), (16, 22, 8),
                          pivot=True, rotation_origin=(16, 22, 8), rotation=(16, 0, 0))
    shape.box("drawing-board", (-15, -.8, -6.5), (15, 0, 6.5), texture="#oak", parent=desk)
    for side, x in (("left", -13), ("right", 13)):
        shape.box(f"{side}-inclined-bearer", (x - 1.3, -2.2, -5.9),
                  (x + 1.3, -.8, 5.9), texture="#timber", parent=desk)
    # A covered low-load cam transmission runs from the clock head down the
    # left bearer and across to both spindles. Its housing, not imaginary
    # independently spinning gears, explains the alternating survey strokes.
    shape.box("clock-drive-underboard", (-13.5, -1.65, -5.9),
              (-12.8, -.8, .45), texture="#oak", parent=desk)
    shape.box("cam-transmission-rail", (-13.5, -1.7, -.45),
              (13.5, -.8, .45), texture="#oak", parent=desk)
    shape.box("map-paper", (-11.8, .02, -5.4), (11.8, .14, 5.4),
              texture="#paper", uv=(10, 10, 118, 118), parent=desk)
    for name, lo, hi in (
        ("left-edge", (-15, 0, -6.5), (-12.3, .45, 6.5)),
        ("right-edge", (12.3, 0, -6.5), (15, .45, 6.5)),
        ("back-edge", (-12.3, 0, -6.5), (12.3, .4, -5.7)),
        ("front-pencil-stop", (-12.3, 0, 5.7), (12.3, .6, 6.5)),
    ):
        shape.box(name, lo, hi, texture="#timber", parent=desk)

    # Deliberately legible cartographic marks, all beneath the instrument tips.
    coast = [(-10.6, -4.1), (-8, -3.5), (-7.3, -1.9), (-4.5, -2.2),
             (-3.1, -.3), (-4.1, 1.2), (-2.1, 2.6), (-3.4, 4.6)]
    river = [(7.7, -4.6), (6.7, -2.8), (4.6, -1.8), (5.2, .2), (2.2, 1.5),
             (1, 3.1), (-.7, 4.7)]
    road = [(-8.9, 2.9), (-6.6, 1.9), (-4.2, 2.8), (-1.2, 1.3), (2.2, 1.5), (7.6, 2.8)]
    for label, points, width, tex in (("coast", coast, .18, "#ink"),
                                      ("river", river, .25, "#temporal"),
                                      ("road", road, .1, "#ink")):
        for i, (a, b) in enumerate(zip(points, points[1:])):
            _line(shape, f"map-{label}-{i}", a, b, width, .155, tex, parent=desk)
    for i, (x, z) in enumerate(((-8.9, 2.9), (-1.2, 1.3), (7.6, 2.8))):
        shape.box(f"map-settlement-{i}", (x - .4, .16, z - .4),
                  (x + .4, .2, z + .4), texture="#ink", parent=desk)
        shape.box(f"map-settlement-inset-{i}", (x - .2, .2, z - .2),
                  (x + .2, .22, z + .2), texture="#paper", parent=desk)
    for i in range(3):
        x, z = .3 + i * 1.9, -3.5 + i * .17
        _line(shape, f"map-hill-up-{i}", (x - .7, z + 1), (x, z), .11, .155, "#ink", parent=desk)
        _line(shape, f"map-hill-down-{i}", (x, z), (x + .7, z + 1), .11, .155, "#ink", parent=desk)
    for i, (a, b) in enumerate((((9.3, -4.6), (9.3, -2.1)), ((8.4, -3.35), (10.2, -3.35)),
                                ((9.3, -4.6), (8.9, -3.8)), ((9.3, -4.6), (9.7, -3.8)))):
        _line(shape, f"map-compass-{i}", a, b, .12, .155, "#ink", parent=desk)
    for x in (-10.5, 10.5):
        shape.box(f"paper-clip-{x}", (x - .45, .14, -5.6), (x + .45, .3, -4.8),
                  texture="#brass", parent=desk)

    # Each arm turns about a true fixed shaft normal to the same inclined plane.
    arms = []
    for side, x, direction, height in (("left", -13.5, 1, 1.7), ("right", 13.5, -1, 1.25)):
        shape.box(f"{side}-mounting-foot", (x - .8, .45, -.8), (x + .8, .8, .8), texture="#brass", parent=desk)
        shape.box(f"{side}-spindle", (x - .24, .8, -.24), (x + .24, height + .25, .24), texture="#bronze", parent=desk)
        arm = shape.pivot("left-survey-arm" if side == "left" else "right-index-arm",
                          (x, height, 0), parent=desk)
        arms.append(arm)
        shape.box(f"{side}-arm-bushing", (-.6, -.25, -.6), (.6, .35, .6), texture="#bronze", parent=arm)
        x0, x1 = sorted((direction * .6, direction * 10))
        shape.box(f"{side}-timber-index", (x0, -.12, -.25), (x1, .28, .25), texture="#timber", parent=arm)
        shape.box(f"{side}-brass-rule", (x0, .28, -.28), (x1, .41, .28), texture="#brass", parent=arm)
        for j in range(1, 9):
            t = direction * (j + .3)
            shape.box(f"{side}-rule-tick-{j}", (t - .04, .41, -.28), (t + .04, .44, -.04), texture="#ink", parent=arm)
        end = direction * 9.4
        shape.box(f"{side}-pointer", (end - .16, -.72, -.16), (end + .16, .1, .16), texture="#bronze", parent=arm)
        if side == "left":
            shape.box("left-sight-saddle", (4.8, .41, -.35), (5.6, 1.2, .35), texture="#bronze", parent=arm)
            shape.box("left-sight-tube", (3.6, 1.2, -.38), (7.1, 1.85, .38), texture="#brass", parent=arm)
            shape.box("left-sight-dark-aperture", (7.1, 1.32, -.25), (7.16, 1.73, .25), texture="#ink", parent=arm)

    # Open cage: no opaque plank behind the wheel. Narrow oak uprights are
    # rooted in the high board edge and leave the wheel visible from either
    # working side. The small covered drive is behind its axle only.
    for side, x in (("left", .8), ("right", 6.35)):
        shape.box(f"clock-{side}-upright", (x, 23.65, 2.4),
                  (x + .5, 31.5, 3.05), texture="#timber")
        shape.box(f"clock-{side}-shoe", (x - .1, 23.25, 2.25),
                  (x + .6, 24.05, 3.2), texture="#bronze")
    shape.box("clock-roof", (.5, 31.5, 1.15), (7.2, 32, 3.4), texture="#timber")
    shape.box("clock-lower-crossrail", (.8, 25.65, 2.4),
              (6.85, 26.15, 3.05), texture="#timber")
    shape.box("clock-drive-case", (3, 23.25, 2.5), (4.6, 29.45, 3.5), texture="#oak")
    shape.box("clock-rear-bearing", (3.2, 28.1, 2.05),
              (4.4, 29.3, 2.5), texture="#bronze")
    shape.box("temporal-spindle", (3.55, 28.45, .95), (4.05, 28.95, 2.5), texture="#bronze")
    temporal = _gear(shape, "temporal-wheel", (3.8, 28.7, 1.5), 2.2, "#temporal")

    # Small archive drawers stay below the writing edge and above open knee space.
    for x in (8.2, 23.8):
        shape.box(f"catalogue-hanger-{x}", (x, 18.3, 3.8), (x + 1, 22.8, 5.1), texture="#timber")
    shape.box("card-catalogue-case", (8, 15.9, 3), (25, 18.4, 7), texture="#timber")
    for i in range(4):
        x = 8.4 + i * 4.05
        shape.box(f"archive-drawer-{i}", (x, 16.2, 7), (x + 3.7, 18.1, 7.35), texture="#oak")
        shape.box(f"archive-label-{i}", (x + .7, 16.75, 7.35), (x + 2.9, 17.6, 7.4), texture="#paper", uv=(20, 20, 80, 45))
        shape.box(f"archive-pull-{i}", (x + 1.5, 16.35, 7.4), (x + 2.1, 16.65, 7.75), texture="#brass")

    motion = animate(shape, "survey", "survey", 1500, version=1,
                     on_activity_stopped="EaseOut", on_animation_end="Repeat")
    poses = ((0, -21, 18), (120, -21, 18),
             (300, 24, 18), (330, 22.5, 18), (450, 22.5, 18),
             (600, 22.5, -21), (630, 22.5, -19.5), (780, 22.5, -19.5),
             (960, -21, -19.5), (990, -19.8, -19.5), (1080, -19.8, -19.5),
             (1260, -19.8, 18), (1290, -19.8, 16.8),
             (1410, -21, 18), (1499, -21, 18))
    for frame, left, right in poses:
        motion.keyframe(frame, arms[0], rotationY=left)
        motion.keyframe(frame, arms[1], rotationY=right)
        motion.keyframe(frame, temporal, rotationZ=360 * frame / 1499,
                        rotShortestDistanceZ=False)
    shape.add_animation(motion.build())
    return shape


if __name__ == "__main__":
    from gearwright_graphics.compiler import compile_shape

    compiled = compile_shape(candidate_shape())
    print(f"Validated {METADATA['name']}: {len(candidate_shape().elements)} elements; survey loop 1500 frames.")
