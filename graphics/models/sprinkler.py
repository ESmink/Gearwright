"""Installed late-game steel sprinkler shapes (legacy asset code retained)."""

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape


def _body(shape: Shape, item: bool = False) -> None:
    # The inventory combines the two mounted parts at the same pivot.
    from graphics.models.parts.steam_workshop import Part
    root = Part(shape)
    shape.texture("steel", "game:block/metal/sheet/steel1")
    shape.texture("journal", "game:block/metal/sheet/tinbronze1")
    if item:
        root.box("threaded-inlet", (6,6.25,6), (10,10.25,10), "steel")
    root.box("inlet-collar",(5.5,5.25,5.5),(10.5,6.25,10.5),"steel")
    root.box("spindle",(7.5,1.9,7.5),(8.5,5.25,8.5),"steel")
    root.box("distributor",(5.75,1.2,5.75),(10.25,1.9,10.25),"steel")
    root.box("rotor-pin",(7.4,.65,7.4),(8.6,1.2,8.6),"journal")
    root.sleeve("bush",(8,2.25,8),"y",.99,.70,"journal",thickness=.5)
    for side, label in ((-1,"left"),(1,"right")):
        x = 8+side*1.78
        root.box(label+"-yoke",(x-.39,1.79,7.15),(x+.39,5.38,8.85),"steel",
                 rotation_origin=(x,3.55,8),rotation=(0,0,side*-8),uv=(4,1,5,5))
        for index,(y,z) in enumerate(((1.56,5.75),(5.68,5.5))):
            root.box(f"pivot-{label}-{index}",(x-.25,y-.23,z-.14),(x+.25,y+.23,z),"journal")

def _rotor(shape: Shape) -> None:
    shape.texture("journal", "game:block/metal/sheet/tinbronze1")
    shape.texture("bore", "gearwright:block/inspection-shadow")
    shape.texture("steel", "game:block/metal/sheet/steel1")
    for name, from_, to in (
        ("rotor-hub", (7.2, .08, 7.2), (8.8, .65, 8.8)), ("arm-north", (7.65, .16, 3.65), (8.35, .57, 7.2)), ("arm-south", (7.65, .16, 8.8), (8.35, .57, 12.35)), ("arm-west", (3.65, .16, 7.65), (7.2, .57, 8.35)), ("arm-east", (8.8, .16, 7.65), (12.35, .57, 8.35)),
    ):
        shape.box(name, from_, to, texture="#steel", group="rotor")
    for name, from_, to, origin in (
        ("nozzle-north", (6.9, .03, 2.6), (9.1, .75, 3.65), (8, .39, 3.15)), ("nozzle-south", (6.9, .03, 12.35), (9.1, .75, 13.4), (8, .39, 12.85)), ("nozzle-west", (2.6, .03, 6.9), (3.65, .75, 9.1), (3.15, .39, 8)), ("nozzle-east", (12.35, .03, 6.9), (13.4, .75, 9.1), (12.85, .39, 8)),
    ):
        shape.box(name, from_, to, texture="#journal", rotation_origin=origin, rotation=(0, -12, 0), group="rotor")
        x,_,z = origin
        a,b = (.36,.18) if x==8 else (.18,.36)
        shape.box(name+"-orifice",(x-a,.015,z-b),(x+a,.03,z+b),texture="#bore",
                  faces=("down",),rotation_origin=origin,rotation=(0,-12,0),group="rotor")


def build() -> ModelPackage:
    package = ModelPackage("sprinkler")
    body = Shape("sprinkler-body")
    _body(body)
    package.shape(body, "assets/gearwright/shapes/block/sprinkler-body.json")
    rotor = Shape("sprinkler-rotor")
    _rotor(rotor)
    package.shape(rotor, "assets/gearwright/shapes/block/sprinkler-rotor.json")
    item = Shape("sprinkler-brass")
    _body(item, item=True)
    _rotor(item)
    from dataclasses import replace
    from gearwright_graphics.model import Vec3
    shift = Vec3(0,2.75,0)
    item.elements = [e if e.parent else replace(e,from_=e.from_+shift,to=e.to+shift,
                     rotation_origin=e.rotation_origin+shift if e.rotation_origin else None)
                     for e in item.elements]
    package.shape(item, "assets/gearwright/shapes/item/sprinkler-brass.json")
    return finish_workshop(package)
