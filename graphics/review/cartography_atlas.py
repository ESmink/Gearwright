"""Review-only atlas registrar: broad scroll, checking cursor, temporal clockwork.

All coordinates are Vintage Story model units.  The coordinator owns packaging;
this module intentionally has no runtime output or build side effects.
"""
from __future__ import annotations

import math

from gearwright_graphics.model import Shape, animate


METADATA = {
    "name": "Atlas registrar",
    "concept": "A broad inclined atlas scroll held in an open oak trestle. A light registering cursor checks the map, pauses while the scroll indexes, then returns raised. Two stored scrolls and a paired-copy dispatch cradle suggest persistent shared records without a screen or a printer cabinet.",
    "dimensions": "32 x 31 x 16 model units; two blocks wide, almost two high, one deep. The inclined working map stays at chest-to-eye height and the open underframe keeps the footprint legible.",
    "boundsUnits": [[0, 0, 0], [32, 31, 16]],
    "load/material rationale": "Broad oak legs, beams and board carry the light scroll load; replaceable brass bushings, guide shoes and registering parts resist repeated sliding wear that bare wood would develop. The temporal gear is captive clockwork, with no external shaft or fuel supply. There is no brass-on-brass tooth pair.",
    "animation": "survey: 1500 frames at 30 fps, 50 seconds. Cursor dwells, checks three positions across a 17-unit traverse, lifts, waits during a two-stage roller index, returns clear of the paper, and gently seats. Captive temporal rotor makes one uninterrupted revolution. First and last cursor poses agree; rotational endpoints are whole revolutions.",
    "intentionalContacts": [],
    "textures": ["survival:block/wood/plainoak", "survival:block/metal/sheet/brass1", "survival:item/lore/map1", "survival:item/resource/temporalgear", "survival:item/lore/item-paper-blank"],
    "textureInspection": "Every listed installed source was found with Find-GameAsset.ps1 and visually inspected before use. Map1 supplies the existing cartographic drawing; no new recipe or game atlas copy is required.",
}


def _smooth(frame: int, points: tuple[tuple[int, float], ...]) -> float:
    for (a, va), (b, vb) in zip(points, points[1:]):
        if frame <= b:
            t = max(0.0, min(1.0, (frame - a) / (b - a)))
            return va + (vb - va) * t * t * (3.0 - 2.0 * t)
    return points[-1][1]


def candidate_shape() -> Shape:
    s = Shape("cartography-atlas", 32, 32)
    for key, asset in (
        ("oak", "survival:block/wood/plainoak"),
        ("brass", "survival:block/metal/sheet/brass1"),
        ("map", "survival:item/lore/map1"),
        ("temporal", "survival:item/resource/temporalgear"),
        ("paper", "survival:item/lore/item-paper-blank"),
    ):
        s.texture(key, asset)

    def box(name, a, b, material="oak", **kwargs):
        return s.box(name, a, b, texture="#" + material, **kwargs)

    # Two generous timber trestles, deliberately open beneath the atlas.
    for side, x in (("left", 1.2), ("right", 28.4)):
        box(side + "-foot", (x - 1.2, 0, 0), (x + 2.4, 1.3, 16))
        box(side + "-front-upright", (x, 1.3, 2), (x + 1.6, 17.8, 3.6))
        box(side + "-rear-upright", (x, 1.3, 11.5), (x + 1.6, 25.8, 13.1))
        box(side + "-cross-tie", (x - .25, 7, 2), (x + 1.85, 8.2, 13.1))
        for z in (1.85, 11.35):
            box(side + "-foot-strap-" + str(z), (x - .10, 1.1, z), (x + 1.7, 2.0, z + 1.9), "brass")
    box("lower-stretcher", (2.8, 5, 11.5), (28.4, 6.4, 13.1))
    box("archive-shelf", (3, 8.2, 8), (28.4, 8.9, 13))
    box("front-apron", (2.8, 15.9, 2.2), (28.4, 17.4, 3.5))

    # The inclined assembly's children are local to this exact lower edge.
    incline = s._element("atlas-incline", (3.5, 18, 2.1), (3.5, 18, 2.1),
                         pivot=True, rotation_origin=(3.5, 18, 2.1), rotation=(-40, 0, 0))
    box("atlas-backing", (0, -.75, -.2), (24.5, -.10, 12.1), parent=incline)
    for side, x in (("left", -.3), ("right", 23.7)):
        box(side + "-atlas-cheek", (x, -.15, -.95), (x + 1.1, .9, 12.95), parent=incline)
        box(side + "-cheek-wear-edge", (x + .15, .90, 1), (x + .95, 1.04, 11), "brass", parent=incline)
    # A single large native map face, kept clear except for the narrow cursor.
    box("readable-atlas-sheet", (1, .36, 0), (23.2, .43, 12), "paper", parent=incline)
    box("cartographic-map-face", (1.45, .431, .4), (22.75, .447, 11.6), "map",
        faces=("up",), uv=(0, 0, 32, 32), parent=incline)
    for end, z in (("near", 0), ("far", 12)):
        paper = s.pivot(end + "-paper-body", (0, -.46, z), parent=incline)
        rotor = s.pivot(end + "-index-roller", (0, -.46, z), parent=incline)
        # Fixed faceted paper body retains a stable tangent to the flat web.
        for i in range(4):
            half = .9 * math.tan(math.pi / 8)
            box(end + "-paper-lobe-" + str(i), (1.0, -half, -.9), (23.2, half, .9), "paper",
                parent=paper, rotation_origin=(0, 0, 0), rotation=(45 * i, 0, 0))
        for side, x in (("left", .82), ("right", 23.25)):
            for i in range(4):
                box(end + "-" + side + "-flange-" + str(i), (x, -.43, -1.02), (x + .18, .43, 1.02),
                    "brass", parent=rotor, rotation_origin=(0, 0, 0), rotation=(45 * i, 0, 0))
            box(end + "-" + side + "-witness", (x, .64, -.09), (x + .18, .91, .09),
                "oak", parent=rotor)

    # Open checking carriage: one fine transverse rail and a split guide shoe.
    # The rail passes through the shoe's open channel rather than through solids.
    box("cursor-guide-rail", (.9, 2.30, 5.65), (23.3, 2.52, 5.91), "brass", parent=incline)
    for side, x in (("left", .90), ("right", 23.05)):
        box(side + "-cursor-stanchion", (x, .95, 5.60), (x + .25, 2.30, 5.96), "brass", parent=incline)
    cursor = s.pivot("survey-cursor", (3, 2.4, 5.78), parent=incline)
    box("cursor-upper-shoe", (-.65, .17, -.42), (.65, .40, .42), "brass", parent=cursor)
    box("cursor-lower-shoe", (-.65, -.40, -.42), (.65, -.17, .42), "brass", parent=cursor)
    for side, z in (("near", -.42), ("far", .27)):
        box("cursor-shoe-" + side, (-.65, -.17, z), (.65, .17, z + .15), "brass", parent=cursor)
    # Registering head projects toward the reader, leaving cartography visible.
    box("cursor-arm", (-.15, -.30, -.90), (.15, -.05, -.44), "brass", parent=cursor)
    head = s.pivot("survey-register-head", (0, -.30, -.90), parent=cursor)
    box("register-stem", (-.10, -1.30, -.08), (.10, .12, .08), "brass", parent=head)
    box("register-point", (-.18, -1.64, -.15), (.18, -1.30, .15), "brass", parent=head)
    for name, a, b in (
        ("left", (-.73, -.10, -.66), (-.54, .10, .15)),
        ("right", (.54, -.10, -.66), (.73, .10, .15)),
        ("front", (-.54, -.10, -.66), (.54, .10, -.49)),
        ("rear", (-.54, -.10, -.02), (.54, .10, .15)),
    ):
        box("register-open-sight-" + name, a, b, "brass", parent=head)

    # Permanent scroll archive, plus a distinct pair of removable copy spindles.
    for i, x in enumerate((7.5, 14.5, 23.0)):
        z = 10.4
        for side, dz in (("front", -1.6), ("rear", 1.3)):
            box(f"archive-{i}-{side}-saddle", (x - 2.1, 8.9, z + dz), (x + 2.1, 9.45, z + dz + .3))
        for k in range(4):
            box(f"archive-{i}-scroll-{k}", (x - 1.8, 9.1, z - .5), (x + 1.8, 10.1, z + .5), "paper",
                rotation_origin=(x, 9.6, z), rotation=(k * 45, 0, 0))
        box(f"archive-{i}-spindle", (x - 2.1, 9.48, z - .12), (x + 2.1, 9.72, z + .12), "brass")
    # A short receiving ledge, with two upright marker dossiers rather than drawers.
    box("shared-copy-ledge", (20.2, 13.8, 12.7), (27.8, 14.4, 15.3))
    box("shared-copy-backstop", (20.2, 14.4, 14.95), (27.8, 16.5, 15.3))
    for i, x in enumerate((21.3, 24.6)):
        box("shared-copy-" + str(i), (x, 14.4, 13.15), (x + 2.4, 15.9, 14.35), "paper")
        box("shared-copy-band-" + str(i), (x + .9, 14.39, 13.1), (x + 1.2, 15.95, 14.4), "brass")

    # Captive temporal gear, held high on a small clockmaker's open bridge.
    box("clockwork-bridge", (22.3, 25.65, 11.6), (31.2, 26.4, 13.1))
    for side, x in (("left", 22.45), ("right", 30.45)):
        box(side + "-clockwork-pillar", (x, 26.4, 12), (x + .55, 30.7, 12.7))
    box("clockwork-top-tie", (22.45, 30.7, 12), (31, 31, 12.7))
    box("clockwork-center-bearing-stalk", (27.2, 26.4, 12), (27.8, 28.8, 12.6))
    temporal = s.pivot("temporal-heart", (27.5, 28.4, 11.15))
    for i in range(12):
        box("temporal-tooth-" + str(i), (-.28, 1.65, -.18), (.28, 2.25, .18), "temporal",
            uv=(10, 10, 18, 18), parent=temporal, rotation_origin=(0, 0, 0), rotation=(0, 0, i * 30))
    for i in range(4):
        box("temporal-spoke-" + str(i), (-.18, -1.85, -.15), (.18, 1.85, .15), "temporal",
            uv=(10, 10, 18, 18), parent=temporal, rotation_origin=(0, 0, 0), rotation=(0, 0, i * 45))
    box("temporal-center-boss", (-.40, -.40, -.30), (.40, .40, .30), "brass", parent=temporal)
    # A visibly eccentric timing lug gives the tiny mechanism a readable purpose.
    box("temporal-timing-lug", (-.16, .9, -.39), (.16, 1.24, -.19), "brass", parent=temporal)
    box("temporal-fixed-axle", (27.39, 28.29, 11.45), (27.61, 28.51, 12.30), "brass")

    animation = animate(s, "Slow atlas survey and shared-record index", "survey", 1501,
                        on_animation_end="Repeat", on_activity_stopped="EaseOut", version=1)
    for frame in range(0, 1501, 10):
        travel = _smooth(frame, ((0, 0), (120, 0), (350, 6), (430, 6), (680, 12),
                                 (750, 12), (940, 17), (1110, 17), (1400, 0), (1500, 0)))
        lift = _smooth(frame, ((0, 0), (940, 0), (990, .85), (1400, .85), (1470, 0), (1500, 0)))
        # Exactly one full turn: dwell, index first half, settle, finish index.
        index = _smooth(frame, ((0, 0), (990, 0), (1040, 180), (1070, 180),
                                (1120, 360), (1500, 360)))
        animation.keyframe(frame, cursor, offsetX=travel)
        animation.keyframe(frame, head, offsetY=lift)
        for name in ("near-index-roller", "far-index-roller"):
            animation.keyframe(frame, s.ref(name), rotationX=index, rotShortestDistanceX=False)
        animation.keyframe(frame, temporal, rotationZ=frame * 360 / 1500, rotShortestDistanceZ=False)
    s.add_animation(animation.build())
    return s


if __name__ == "__main__":
    from gearwright_graphics.compiler import compile_shape
    compiled = compile_shape(candidate_shape())
    print(f"Atlas registrar validated: {len(compiled['elements'])} roots; survey 50 seconds")
