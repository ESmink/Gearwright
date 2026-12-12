"""Steel tower furnace and interchangeable casting beds."""

from gearwright_graphics.model import ModelPackage
from graphics.models.parts.steam_consumers import panel
from graphics.models.parts.steam_workshop import new_model


def materials(root):
    root.shape.texture("steel", "game:block/metal/sheet/steel1")
    root.shape.texture("lining", "game:block/clay/hardened/fire")
    root.shape.texture("hot", "game:block/fire-orange")


def wheel(part, x, y, z):
    part.box("stem", (x-.32,y-.32,z), (x+.32,y+.32,z+2.60), "steel")
    part.sleeve("rim", (x,y,z), "z", 1.64, .48, "iron", thickness=.39)
    for angle in (0, 60, 120):
        part.box(f"spoke-{angle}", (x-.12,y-1.42,z-.13), (x+.12,y+1.42,z+.13), "steel",
                 rotation_origin=(x,y,z), rotation=(0,0,angle))
    part.box("wheel-hub", (x-.36,y-.36,z-.32), (x+.36,y+.36,z+.26), "bronze")


def mouth(part, x, top, material):
    for index,(radius,height) in enumerate(((2.20,0),(2.80,.70),(3.48,1.4),(4.20,2.1))):
        part.rim(f"course-{index}",x,8,top-2.85+height,top-2.14+height,radius,.58,material)
    part.rim("rolled-edge",x,8,top-.20,top,4.40,.80,"steel")
    part.box("throat",(x-1.80,top-3,6.20),(x+1.80,top-2.90,9.80),"coal")


def tower(part):
    width, body, charge_x = 16, 23.6, 8
    part.box("foundation",(.45,0,.5),(width-.45,2,15.5),"refractory")
    part.box("back",(.85,2,11.7),(width-.85,body,15.1),"brick")
    part.box("front-sill",(.85,2,1.30),(width-.85,3.8,11.7),"brick")
    part.box("lintel",(.85,7.48,1.30),(width-.85,body,11.7),"brick")
    for index,(left,right) in enumerate(((.85,3.85),(11.45,width-.85))):
        part.box(f"jamb-{index}",(left,3.8,1.30),(right,7.48,11.7),"brick")
    part.box("fireback",(3.85,3.8,5.25),(11.45,7.48,6),"coal")
    part.box("arch-sill",(3.60,3.50,.97),(11.70,3.95,2),"iron")
    for x in (4.38,6.01,7.64,9.27,10.90):
        part.box(f"firebar-{x}",(x-.17,3.95,1.65),(x+.17,7.49,2.15),"iron")
    for x in (1.15,width-1.85):
        for z in (1.0,13.93):
            part.box(f"upright-{x}-{z}",(x-.51,1.30,z-.44),(x+.77,body+.30,z+.98),"steel")
        for y in (2.65,body-1.22):
            part.box(f"rivet-{x}-{y}",(x-.12,y,.33),(x+.46,y+.58,.56),"iron")
    for y in (2.2,body-1.58):
        part.box(f"front-band-{y}",(.75,y,.73),(width-.76,y+.85,1.31),"steel")
        part.box(f"side-band-{y}",(width-1.30,y,1.31),(width-.70,y+.85,14.4),"steel")
    part.sleeve("collar",(8,24.25,8),"y",6.60,1.30,"steel",thickness=1.1)
    part.sleeve("upper-jacket",(8,26.35,8),"y",5.91,2.9,"refractory",thickness=2.1)
    part.sleeve("neck",(8,28.46,8),"y",5.22,1.35,"steel",thickness=1.12)
    panel(part,"charge-seat",(3.9,29.03,3.9),(12.1,29.28,12.1),1,[(6.30,6.30,9.70,9.70)],"iron")
    mouth(part.joint("charge",(0,0,0)),charge_x,32,"lining")
    panel(part,"stoker-flange",(0,4.55,4.55),(.8,11.45,11.45),0,[(5.9,5.9,10.1,10.1)],"steel")
    part.box("stoker-throat",(.8,5.90,5.90),(.92,10.1,10.1),"coal")
    part.box("panel-recess",(5.0,13.1,.64),(10.9,18.9,1.37),"iron")
    for y in (14,15.45,16.9):
        part.box(f"louver-{y}",(5.55,y,.39),(10.35,y+.50,.69),"steel")
    part.box("tap-boss",(width-3.15,5.10,5.85),(width-.62,9.63,10.15),"iron")
    part.box("tap-floor",(width-1.00,6.0,6.1),(width,6.56,9.9),"lining")
    for z in (6.1,9.25):
        part.box(f"lip-{z}",(width-1.00,6.56,z),(width,7.55,z+.65),"lining")
    part.box("tap-link",(width-3.05,7.76,1.98),(width-2.02,8.52,6.60),"steel")
    wheel(part.joint("tap",(0,0,0)),width-2.55,8.10,.01)


def body(part):
    part.box("foot",(3,0,3),(13,1.40,13),"refractory")
    for x in (4.1,10.70):
        part.box(f"saddle-{x}",(x,1.4,4.1),(x+1.2,4.65,11.90),"iron")
    part.box("well",(5.05,4.65,5.05),(10.95,5.55,10.95),"lining")


def bed(arm):
    arm.box("bed",(-2.95,4.65,-8),(2.95,5.55,-2.95),"lining")
    for x in (-2.95,2.16):
        arm.box(f"cheek-{x}",(x,5.55,-8),(x+.79,7.14,-2.20),"refractory")


def gate(arm, fork, closed):
    drop = 2 if closed else 0
    for x in (-2.72,2.23):
        arm.box(f"gate-guide-{x}",(x,6.7,-5.7),(x+.49,9.8,-4.88),"iron")
    arm.box("blade",(-2.13,7.55-drop,-5.50),(2.13,9.1-drop,-5.13),"steel")
    arm.box("stem",(-.26,9.10-drop,-5.55),(.26,10.40-drop,-5.08),"iron")
    if fork:
        arm.box("crosshead",(-3.02,9.55,-5.77),(3.02,10.05,-4.86),"steel")
    arm.box("pull",(-1.2,10.35-drop,-5.68),(1.2,10.79-drop,-4.99),"bronze")


def lip(arm, flowing):
    for i in range(4):
        tip = -8-2*i
        if flowing:
            arm.box(f"ribbon-{i}",(-.89,5.12-.43*i,tip-2),(.89,5.33-.43*i,tip),"hot",glow=180)
        else:
            arm.box(f"drop-{i}",(-1.56,4.47-.43*i,tip-2),(1.56,5.12-.43*i,tip),"lining")
    if flowing:
        arm.box("fall",(-.52,1.55,-16.16),(.52,3.99,-15.80),"hot",glow=180)


def channel(part, style, inventory=False):
    body(part)
    for side, rotation in (("north",0),("east",-90),("south",180),("west",90)):
        arm = part.joint(side,(8,0,8),(0,rotation,0))
        if style == "gutter" and side == "south":
            arm.box("wall",(-2.95,5.55,-2.95),(2.95,7.1,-2.25),"refractory")
        else:
            bed(arm)
        if inventory and (side == "north" or style == "fork" and side != "south"):
            gate(arm, style == "fork", False)


def build():
    package = ModelPackage("crucible_foundry")

    def model(name):
        root = new_model(name)
        materials(root)
        package.shape(root.shape, f"assets/gearwright/shapes/block/foundry/{name}.json")
        return root

    tower(model("tower"))
    model("fire").box("fireback",(3.85,3.8,5.18),(11.45,7.48,5.24),"hot",glow=160)
    model("open-tap").box("indicator",(12.93,8.05,-.35),(13.99,8.36,.05),"bronze")
    for style in ("gutter", "fork"):
        channel(model(style), style)
        channel(model(style + "-inventory"), style, inventory=True)
        for state in ("open","closed"):
            gate(model(f"{style}-{state}").joint("outlet",(8,0,8)),style=="fork",state=="closed")
    lip(model("mold-lip").joint("outlet",(8,0,8)),False)
    lip(model("mold-stream").joint("outlet",(8,0,8)),True)
    model("stream").joint("arm",(8,0,8)).box("stream",(-1.82,5.55,-8),(1.82,5.80,-2.27),"hot",glow=180)
    model("pool").box("pool",(5.72,5.55,5.72),(10.28,5.80,10.28),"hot",glow=180)
    rails = model("mold-seat")
    rails.shape.texture("gearwrightMoldRail", "game:block/metal/sheet-plain/iron2")
    for z in (5.5,10):
        rails.box(f"rail-{z}",(.12,15.30,z),(15.88,16,z+.64),"gearwrightMoldRail")
    return package
