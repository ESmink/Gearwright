"""Raised twin liquid-fuel rails tiled beneath the boiler's original upper grate."""

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage
from graphics.models.parts.boiler_service import hearth, wall
from graphics.models.parts.steam_consumers import hole, panel
from graphics.models.parts.steam_workshop import new_model, outside_faces


def casing(part, ends="single"):
    hearth(part, "empty")
    hidden = tuple(part.name(name) for name in ("firebar-", "heating-grate-", "seat-"))
    part.shape.elements[:] = [element for element in part.shape.elements
                              if not element.name.startswith(hidden)]
    front, back = ENDS[ends]
    start, stop = (1 if front else 0), (15 if back else 16)
    if front:
        part.box("front-seat", (0, 14.9, 0), (16, 16, 1), "iron")
    if back:
        part.box("rear-seat", (0, 14.9, 15), (16, 16, 16), "iron")
    for x in (0, 15):
        part.box(f"side-seat-{x}", (x, 14.9, start), (x+1, 16, stop), "iron")
    # Keep both the grate bars and their sightlines continuous between tiles.
    for i, (x, width) in enumerate(((1.35, 1.30), (3.08, .78), (6.14, .78), (7.35, 1.30),
                                     (9.10, .78), (12.14, .78), (13.35, 1.30))):
        part.box(f"top-heating-grate-{i}", (x, 15.05, start), (x+width, 16, stop), "iron")


def inlet(part):
    opening = (2.95, 2.65, 13.05, 13.10)
    panel(part, "brickwork", (1.2, 1.5, 0), (14.8, 14.9, 1.2), 2, [opening], "brick")
    panel(part, "reveal", (2.95, 2.65, .12), (13.05, 13.10, 1.2), 2, [(3.4, 3.1, 12.6, 12.65)], "iron")
    panel(part, "mount", (3.4, 3.1, .95), (12.6, 12.65, 1.65), 2, [hole(8, 8, 2.1)], "iron")
    panel(part, "bolster", (4.38, 4.9, .40), (11.62, 11.1, .95), 2, [hole(8, 8, 2.08)], "bronze")
    panel(part, "pipe-mouth", (5.83, 5.83, 0), (10.17, 10.17, 1.7), 2, [hole(8, 8, 1.52)], "copper")
    panel(part, "throat", (6.28, 6.28, 1.7), (9.72, 9.72, 3.55), 2, [hole(8, 8, 1.42)], "iron")
    part.box("throat-shadow", (6.59, 6.59, 3.54), (9.41, 9.41, 3.65), "iron")
    for x in (4.12, 11.88):
        for y in (3.95, 11.86):
            part.box(f"stud-{x}-{y}", (x-.24, y-.24, .57), (x+.24, y+.24, .95), "bronze")


ENDS = {"single": (True, True), "front": (True, False),
        "back": (False, True), "middle": (False, False)}


def rails(part, ends, lit):
    front, back = ENDS[ends]
    start, stop = (1.55 if front else 0), (14.45 if back else 16)
    # A continuous opaque deck conceals the feed. Its upper face is below
    # the rails, so only the rails and their flame slots show through the grate.
    part.box("refractory-deck", (.10, 10.85, .10), (15.90, 11.84, 15.90), "refractory")
    for x in (5, 11):
        part.box(f"rail-{x}", (x-.82, 11.84, start), (x+.82, 12.66, stop), "iron")
        for side in (-1, 1):
            center = x+side*.65
            part.box(f"rail-lip-{x}-{side}", (center-.17, 12.66, start),
                     (center+.17, 13.03, stop), "fireclay")
        for z in range(1, 16, 2):
            if z-.41 < start or z+.41 > stop:
                continue
            part.box(f"slot-{x}-{z}", (x-.36, 12.66, z-.42), (x+.36, 12.83, z+.42), "iron")
            if lit:
                height = 14.83 + ((x+z)//2 % 3)*.25
                part.box(f"flame-{x}-{z}", (x-.36, 12.83, z-.45),
                         (x+.36, height, z+.45), "flame", glow=192)
                part.box(f"tip-{x}-{z}", (x-.16, height, z-.14),
                         (x+.16, height+.46, z+.31), "flame", glow=214)


def piece(name):
    root = new_model("burner-" + name)
    root.shape.texture("flame", "game:block/fire-orange")
    if name == "base" or name.startswith("base-"):
        casing(root, "single" if name == "base" else name[5:])
    elif name == "inlet":
        inlet(root)
    elif name == "inventory":
        casing(root)
        rails(root, "single", False)
        for side, _, face in outside_faces(root, 1, 1):
            if side == "north":
                inlet(face)
            else:
                wall(face, "wall")
    else:
        ends, state = name.split("-")
        rails(root, ends, state == "lit")
    return root.shape


def build():
    package = ModelPackage("liquid_fuel_burner")
    for name in ("base", "base-front", "base-back", "base-middle", "inlet", "inventory",
                 *(f"{ends}-{state}" for ends in ENDS for state in ("cold", "lit"))):
        package.shape(piece(name), f"assets/gearwright/shapes/block/steam/burner-{name}.json")
    return finish_workshop(package)
