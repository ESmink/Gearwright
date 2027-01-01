"""Approved A2 process vat with its rear headstock and top-entry paddle spindle."""

import math

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape, animate
from graphics.models.parts.steam_workshop import Part, end_cover


MATERIALS = {
    "copper": "metal/sheet/copper1", "bronze": "metal/sheet/tinbronze1",
    "iron": "metal/sheet-plain/iron2", "oak": "wood/debarked/oak",
    "mash": "soil/fertcompost",
}


def vessel(root, cutaway, filled):
    for z in (4.0, 12.0):
        root.box(f"oak-sleeper-{z}", (1.3, 0, z-1.05), (14.7, 1.15, z+1.05), "oak")
        for x in (3.4, 12.6):
            root.box(f"seat-{x}-{z}", (x-1, 1.15, z-.78), (x+1, 3.65, z+.78), "oak")
    # Twelve tangent plates close the two concentric shells. Their lower edges
    # step in over the saddle; the cutaway removes the near quadrant from both.
    vessel = root.joint("vessel", (8, 0, 8))
    for i in range(12):
        if cutaway and i in (0, 1, 2, 11):
            continue
        panel = vessel.joint(f"panel-{i:02}", (0, 0, 0), (0, i*30, 0))
        for label, radius, depth, lo, hi, material in (
            ("heel", 5.57, .51, 3.1, 4.65, "copper"),
            ("jacket", 6.26, .30, 4.65, 16.8, "copper"),
            ("inner-kettle", 5.57, .25, 4.0, 18.45, "copper"),
            ("foot-hoop", 6.40, .49, 4.7, 5.45, "bronze"),
            ("jacket-flange", 6.42, 1.15, 16.80, 17.50, "bronze"),
            ("rolled-rim", 5.81, .61, 18.45, 19.14, "copper"),
        ):
            width = radius * math.tan(math.pi/12)
            panel.box(label, (-width, lo, -radius), (width, hi, -radius+depth), material)
        for y in (5.0, 17.12):
            panel.box(f"rivet-{y}", (-.15, y-.16, -6.55), (.15, y+.16, -6.39), "iron")
    end_cover(root, "dished-bottom", (8, 3.72, 8), "y", 5.53, "copper")
    if filled:
        end_cover(root, "batch-surface", (8, 13.95, 8), "y", 5.26, "mash")

    # The steam pipe meets the west face at the lower cell's center. The
    # stepped plug cock and downturned spout draw from the inner kettle.
    root.sleeve("steam-union", (.52, 8, 8), "x", 2.45, 1.04, "bronze", thickness=.64)
    root.sleeve("steam-neck", (1.47, 8, 8), "x", 1.65, 1.08, "copper", thickness=.52)
    root.sleeve("draw-off-boss", (8, 6.4, 1.83), "z", 1.30, .65, "bronze", thickness=.55)
    root.box("draw-off-body", (7.38, 5.85, .58), (8.62, 6.96, 2.15), "bronze")
    root.sleeve("downspout", (8, 5.13, .72), "y", .71, 1.52, "copper", thickness=.23)
    root.box("valve-stem", (7.76, 6.93, .54), (8.24, 8.29, 1.02), "bronze")
    root.box("cock-lever", (7.75, 8.29, .45), (9.98, 8.68, 1.10), "iron")
    root.box("oak-grip", (9.75, 8.19, .37), (11.24, 8.78, 1.18), "oak")


def gear(parent, name, center, axis, radius, material):
    wheel = parent.joint(name, center, (-90, 0, 0) if axis == "y" else (0, 0, 0))
    wheel.sleeve("rim", (0, 0, 0), "z", radius, .7, material, thickness=.65)
    for i in range(8):
        sector = wheel.joint(f"sector-{i}", (0, 0, 0), (0, 0, 45*i))
        sector.box("tooth", (-.24, radius-.15, -.22), (.24, radius+.36, .55), material)
        if i % 2 == 0:
            sector.box("spoke", (-.32, .10, -.25), (.32, radius-.46, .25), material)


def vat(cutaway=False, filled=False):
    shape = Shape("a2-headstock")
    for key, path in MATERIALS.items():
        shape.texture(key, "game:block/"+path)
    root = Part(shape)
    vessel(root, cutaway, filled)
    rotor = root.joint("paddle-spindle", (8, 0, 8))
    top = 23.45
    rotor.box("shaft", (-.49, 5.15, -.49), (.49, top, .49), "iron")
    for i, (height, angle) in enumerate(((6.7, 0), (11.5, 90), (15.25, 35))):
        arm = rotor.joint(f"arm-{i}", (0, height, 0), (0, angle, 0))
        arm.box("crossbar", (-4.65, -.28, -.34), (4.65, .28, .34), "oak")
        arm.box("iron-key", (-.72, -.50, -.53), (.72, .50, .53), "iron")
        for side in (-1, 1):
            x = side*3.12
            arm.box(f"blade-{side}", (x-1.19, -1.03, -.26), (x+1.19, -.28, .26), "oak",
                    rotation_origin=(x, -.28, 0), rotation=(18*side, 0, 0))
    for x in (4.62, 11.38):
        root.box(f"headstock-{x}", (x-.68, 1.08, 12.9), (x+.68, 25.95, 14.29), "oak")
        root.beam(f"bearing-horn-{x}", (x, 19.4, 13.56), (8+(x-8)*.31, 22.83, 8), .69, .74, "iron")
    root.box("headstock-cap", (4.01, 25.3, 12.87), (11.99, 26.35, 14.32), "oak")
    root.sleeve("spindle-bearing", (8, 21.95, 8), "y", 1.04, 1.10, "bronze", thickness=.48)
    root.box("journal-saddle", (6.85, 24.9, 12.95), (9.15, 25.41, 14.30), "iron")
    root.sleeve("input-bearing", (8, 24, 13.55), "z", 1.13, 1.36, "bronze", thickness=.55)
    input_shaft = root.joint("line-shaft", (8, 24, 8))
    input_shaft.box("stub", (-.51, -.51, 1.65), (.51, .51, 8), "iron")
    gear(input_shaft, "pinion", (0, 0, 2.06), "z", 1.62, "bronze")
    gear(rotor, "crown", (0, 22.30, 0), "y", 2.03, "oak")
    motion = animate(shape, "Stir batch", "stir", 33, version=1,
                     on_activity_stopped="Stop", on_animation_end="Repeat")
    for frame in (0, 8, 16, 24, 32):
        motion.keyframe(frame, rotor.parent, rotationY=frame*360/32, rotShortestDistanceY=True)
        motion.keyframe(frame, input_shaft.parent, rotationZ=frame*360/32, rotShortestDistanceZ=True)
    shape.add_animation(motion.build())
    return shape


def build():
    package = ModelPackage("process_vat")
    package.shape(vat(), "assets/gearwright/shapes/block/process-vat.json")
    for key, texture in (("mash", MATERIALS["mash"]), ("grain", "food/grain/spelt"),
                         ("fruit", "food/pie/fill-blueberry"), ("pulp", "liquid/slakedlime")):
        shape = Shape("vat-surface-" + key)
        shape.texture(key, "game:block/" + texture)
        end_cover(Part(shape), "batch-surface", (8, 13.95, 8), "y", 5.26, key)
        package.shape(shape, f"assets/gearwright/shapes/block/process-vat-surface-{key}.json")
    return finish_workshop(package)
