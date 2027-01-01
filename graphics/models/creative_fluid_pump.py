"""Creative test pump."""

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape


def build() -> ModelPackage:
    package = ModelPackage("creative_fluid_pump")
    shape = Shape("creative-fluid-pump")
    shape.texture("copper", "game:block/metal/sheet/copper1")
    shape.texture("brass", "game:block/metal/ingot/brass")
    shape.texture("plate", "game:block/metal/plate/copper")
    shape.texture("collar", "game:block/metal/tarnished/copper")
    shape.texture("enamel", "game:block/clay/flintporcelain/fired")
    shape.texture("graphite", "gearwright:block/forged-iron")
    shape.texture("glass", "gearwright:block/inspection-glass")
    from graphics.models.parts.steam_workshop import Part, end_cover
    root = Part(shape)
    for name, from_, to, texture, kwargs in (
        ("base", (1, 0, 1), (15, 2, 15), "#copper", {}), ("body", (2, 2.69, 2), (14, 12.72, 14), "#copper", {}),
        ("port-left", (.65, 6, 6), (2, 10, 10), "#brass", {}),
        ("port-right", (14, 6, 6), (15.35, 10, 10), "#brass", {}),
    ):
        shape.box(name, from_, to, texture=texture, group="pump", **kwargs)
    # Match the hollow square coupling on the adjoining copper pipe.
    for side, lo, hi in (("left", 0, .65), ("right", 15.35, 16)):
        for i, (y0, z0, y1, z1) in enumerate(((5.5, 5.5, 6.5, 10.5), (9.5, 5.5, 10.5, 10.5),
                                               (6.5, 5.5, 9.5, 6.5), (6.5, 9.5, 9.5, 10.5))):
            root.box(f"port-{side}-half-coupling-{i}", (lo, y0, z0), (hi, y1, z1), "collar")
    root.box("skirt",(1.69,2,1.69),(14.31,2.69,14.31),"collar",uv=(0,3,13,4))
    root.box("lip",(1.36,12.72,1.36),(14.64,13.64,14.64),"brass")
    root.box("top",(1.8,13.64,1.8),(14.2,14.24,14.2),"plate",uv=(1,1,14,14))
    for x in (2.61,13.39):
        for z in (2.61,13.39):
            root.box(f"plug-{x}-{z}",(x-.44,14.24,z-.44),(x+.44,14.56,z+.44),"brass")
    dial = root.joint("dial",(8,8,1.4))
    dial.sleeve("rim",(0,0,0),"z",3.42,1.21,"brass",thickness=.57)
    end_cover(dial,"enamel",(0,0,0),"z",2.95,"enamel")
    for n in range(9):
        dial.box(f"tick-{n}",(-.12,1.79 if n%2==0 else 2.1,-.38),(.12,2.52,-.32),"graphite",
                 rotation_origin=(0,0,0),rotation=(0,0,-100+n*25))
    dial.box("needle",(-.13,-.63,-.52),(.13,2.13,-.44),"graphite",
             rotation_origin=(0,0,0),rotation=(0,0,28))
    dial.box("pin",(-.36,-.36,-.55),(.36,.36,-.32),"plate")
    # One translucent layer between the pointer and the front lip of the bezel.
    for i, (low, high, half) in enumerate(((-2.87,-2.3,1.76), (-2.3,-1.75,2.32), (-1.75,1.75,2.87),
                                           (1.75,2.3,2.32), (2.3,2.87,1.76))):
        # Preserve dial-face on the central transparent pane.
        dial.box("face" if i == 2 else f"glass-{i}", (-half,low,-.58), (half,high,-.56), "glass",
                 faces=("north",), render_pass=1)
    package.shape(shape, "assets/gearwright/shapes/block/creative-fluid-pump.json")
    return finish_workshop(package)
