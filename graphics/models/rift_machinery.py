"""Inlaid standing ring with a raised transfer drive and steam-driven reaction fork."""
import math

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape, animate
from graphics.models.parts.steam_workshop import Part, end_cover


TEXTURES = {
    "stone": "block/stone/polishedrock/basalt", "iron": "block/metal/sheet-plain/iron2",
    "copper": "block/metal/sheet/copper1", "bronze": "block/metal/sheet/tinbronze1",
    "clay": "block/clay/flintporcelain/fired", "oak": "block/wood/debarked/oak",
    "dark": "block/coal/charcoal", "temporal": "item/resource/temporalgear",
    "patina": "block/metal/tarnished/copper", "plate": "block/metal/plate/copper",
}
CENTRE = 18.25
PINION = (CENTRE-8)*math.sqrt(2)/5
PITCH = 4*PINION


def new_model(name):
    shape = Shape(name)
    for key, path in TEXTURES.items():
        shape.texture(key, "game:"+path)
    return Part(shape)


def band(part, name, radius, thickness, front, back, material, *, broken=False, segments=32):
    width = (radius-thickness/2)*math.tan(math.pi/segments)
    for i in range(segments):
        if broken and segments//4-2 <= i <= segments//4+1:
            continue
        part.box(f"{name}-{i}",(-width,radius-thickness,front),(width,radius,back),material,
                 rotation_origin=(0,0,0), rotation=(0,0,360*i/segments))


def teeth(part, count, radius, phase, material, broken=False):
    half_width = .185*math.tau*radius/count
    for i in range(count):
        if broken and 6 <= i <= 9:
            continue
        part.box(f"tooth-{i}",(-half_width,radius-.54,-.52),(half_width,radius+.34,.52),material,
                 rotation_origin=(0,0,0), rotation=(0,0,phase+360*i/count))


def dial(part, x, y, z, angle, *, tachometer=False):
    plate = part.joint("dial",(x,y,z))
    plate.sleeve("bezel",(0,0,0),"z",1.77,.68,"bronze",thickness=.32)
    end_cover(plate,"enamel",(0,0,-.10),"z",1.46,"clay")
    for i in range(7):
        danger = tachometer and i == 6
        width = .15 if danger else .09
        plate.box(f"mark-{i}",(-width,.89 if danger else 1,-.46),(width,1.30,-.43),
                  "copper" if danger else "iron", rotation_origin=(0,0,0),rotation=(0,0,-64+21*i))
    if tachometer:
        plate.box("stud",(-.19,-.19,-.64),(.19,.19,-.56),"bronze")
        needle = plate.joint("spindle",(0,0,0))
        needle.box("hand",(-.09,-.31,-.55),(.09,1.11,-.48),"dark",
                   rotation_origin=(0,0,0),rotation=(0,0,angle))
        return needle
    plate.box("pointer",(-.11,-.33,-.55),(.11,1.05,-.48),"dark",
              rotation_origin=(0,0,0),rotation=(0,0,angle))


def spin(shape, parts):
    motion = animate(shape,"Running","run",65,version=1,on_activity_stopped="Stop",on_animation_end="Repeat")
    for frame in range(0,65,2):
        for part, axis, turns in parts:
            motion.keyframe(frame,part.parent,**{"rotation"+axis:turns*360*frame/64,
                                                "rotShortestDistance"+axis:True})
    shape.add_animation(motion.build())


def inlaid_face(root, ring, broken):
    """Design B. Each insert belongs to its rotor sector, including the missing arc on the wreck."""
    for i in range(32):
        if broken and 6 <= i <= 9:
            continue
        piece = ring.joint(f"facing-{i}", (0,0,0), (0,0,i*11.25))
        if i%4==0:
            piece.box("pin",(-.16,PITCH-1.42,-2.53),(.16,PITCH-1.11,-2.47),"clay")
            continue
        start = (i*3)%11
        piece.box("recess",(-.87,PITCH-1.92,-2.18),(.87,PITCH-.67,-2.11),
                  "patina",uv=(start,5,start+4,8))
        piece.box("field",(-.79,PITCH-1.82,-2.22),(.79,PITCH-.8,-2.17),
                  "plate",uv=(start,6,start+2,7))
        if i%4==2:
            piece.box("index",(-.17,PITCH-1.85,-2.29),(.17,PITCH-.65,-2.21),"clay")
    for x in (2,28):
        root.box(f"foot-{x}",(x-.24,1.15,1.76),(x+2.44,1.48,2.62),"bronze")
        root.box(f"stud-{x}",(x+.68,1.46,1.78),(x+1.52,1.96,2.35),"iron")


def pinion(part, phase, web="bronze"):
    part.sleeve("gear-web", (0,0,0), "z", PINION-.53, 1.06, web, thickness=1.41)
    teeth(part, 8, PINION, phase, web)
    part.sleeve("boss", (0,0,0), "z", 1.16, 1.42, "iron", thickness=.64)


def pedestal(root, name, x, y, z, *, brace=0):
    root.box(name+"-sole", (x-1.42,2.88,z-.65), (x+1.42,3.35,z+.65), "iron")
    root.box(name+"-post", (x-.78,3.35,z-.55), (x+.78,y-.99,z+.55), "iron")
    if brace:
        root.beam(name+"-brace", (x+brace,2.74,z), (x,y-1.35,z), .88,.88,"iron")
    root.sleeve(name+"-seat", (x,y,z), "z", 1.39, 1.14, "iron", thickness=.42)
    root.sleeve(name+"-bush", (x,y,z), "z", .97, 1.32, "bronze", thickness=.32)


def drive_train(root):
    # The transfer shaft lies at the intersection of two pitch circles.
    # Both rear gears have 8 teeth. The front gear drives the 32-tooth rim.
    theta = 135 - math.degrees(2*math.asin(PINION/(PITCH+PINION)))
    x = CENTRE - math.sin(math.radians(theta)) * (PITCH+PINION)
    y = CENTRE + math.cos(math.radians(theta)) * (PITCH+PINION)
    rear = root.joint("rear-axle", (8,8,12.3))
    rear.box("input-shaft", (-.43,-.43,-2.16), (.43,.43,3.70), "iron")
    rear.box("wood-key", (-1.12,-1.12,2.68), (1.12,1.12,3.70), "oak")
    pinion(rear, 0, "iron")
    pedestal(root,"axle-rear",8,8,13.87)
    pedestal(root,"axle-front",8,8,10.80)
    gear = root.joint("input-pinion", (x,y,6.35))
    gear.box("journal", (-.43,-.43,-3.84), (.43,.43,8.38), "iron")
    pinion(gear, (5*theta-22.5)%45)
    join = math.degrees(math.atan2(8-x, y-8))
    pinion(gear.joint("transfer",(0,0,5.95)), (2*join-22.5)%45)
    pedestal(root, "pinion-front", x,y,3.38, brace=3.1)
    pedestal(root, "pinion-rear", x,y,13.87, brace=-2.2)
    # Opposite the input, a loose wheel rolls with the toothed rim.
    lx = 2*CENTRE-8
    loose = root.joint("left-idler",(lx,8,6.35))
    pinion(loose, 22.5)
    loose.box("journal", (-.43,-.43,-3.84), (.43,.43,8.38), "iron")
    pedestal(root, "idler-front", lx,8,3.38, brace=-2.6)
    pedestal(root, "idler-rear", lx,8,13.87, brace=-2.6)
    return [(rear,"Z",4), (gear,"Z",-4), (loose,"Z",-4)]


def guides(root):
    # A bronze thrust shoe on each face limits axial motion. The rollers carry weight.
    for side in (-1,1):
        x = CENTRE + side*7.5
        for label, z, pad in (("face",3.09,3.61),("back",13.65,10.16)):
            bracket = root.joint(f"guide-{side}-{label}",(x,10.75,z))
            bracket.box("upright",(-.54,-7.87,-.46),(.54,.18,.46),"iron")
            bracket.box("foot",(-.88,-7.87,-.58),(.88,-7.29,.58),"bronze")
            bracket.box("bolt",(-.29,-.29,-.71),(.29,.29,-.44),"bronze")
            if label == "back":
                bracket.box("return",(-.32,-.32,pad-z+.12),(.32,.32,-.46),"iron")
            bracket.box("shoe",(-1.28,-.48,pad-z-.13),(1.28,.48,pad-z+.13),"bronze",
                        rotation_origin=(0,0,0),rotation=(0,0,side*45))


def generator(root, state="stable", animated=False):
    broken = state == "breached"
    root.box("bedplate",(.45,0,1.05),(31.55,1.15,15.2),"stone")
    for x in (2,28):
        root.box(f"shoe-{x}",(x,1.15,2),(x+2.2,1.81,14.61),"iron")
    for z in (2.55,10.05,13.07):
        root.box(f"sill-{z}",(1.05,1.78,z),(30.95,2.88,z+1.54),"iron")
    train = drive_train(root)
    guides(root)
    roller_parts = []
    for side in (-1,1):
        angle = math.radians(37)
        track, roller = PITCH-.46, (PITCH-.46)/8
        x = CENTRE + side*math.sin(angle)*(track+roller)
        y = CENTRE - math.cos(angle)*(track+roller)
        root.box(f"roller-bed-{side}",(x-.84,1.17,6.98),(x+.84,2.88,10.05),"iron")
        for z in (7.80,10.37):
            root.box(f"trestle-{side}-{z}",(x-.55,2.88,z-.40),(x+.55,y-.74,z+.40),"iron")
            root.sleeve(f"bush-{side}-{z}",(x,y,z),"z",.88,.84,"bronze",thickness=.32)
        spindle = root.joint(f"support-roller-{side}",(x,y,9.1))
        spindle.box("journal",(-.43,-.43,-1.77),(.43,.43,1.77),"iron")
        band(spindle,"roller",roller,.97,-.78,.78,"bronze",segments=16)
        roller_parts.append((spindle,"Z",-8))
    cx, cy = (CENTRE+1.35,CENTRE-2.60) if broken else (CENTRE,CENTRE)
    ring = root.joint("copper-rotor",(cx,cy,6.35))
    band(ring,"cog-rim",PITCH-.44,1.15,-.54,.54,"iron",broken=broken)
    teeth(ring,32,PITCH,0,"iron",broken)
    band(ring,"bearing-track",PITCH-.46,1.20,.55,3.54,"iron",broken=broken)
    band(ring,"copper-face",PITCH-.27,2.03,-2.12,-.55,"copper",broken=broken)
    band(ring,"inner-fillet",PITCH-2.15,.38,-2.26,-.90,"bronze",broken=broken)
    for i in range(8):
        if broken and i == 2:
            continue
        lug = ring.joint(f"splice-{i}",(0,0,0),(0,0,45*i))
        lug.box("strap",(-.55,PITCH-2.18,-2.34),(.55,PITCH-.38,-2.11),"bronze")
        lug.box("key",(-.27,PITCH-1.54,-2.48),(.27,PITCH-.99,-2.33),"iron")
    inlaid_face(root, ring, broken)
    root.box("instrument-foot",(2.69,1.15,1.46),(4.46,2.85,2.54),"iron")
    root.box("instrument-saddle",(2.94,2.85,2.4),(4.16,4.93,2.83),"iron")
    # The independent spindle adds 0..126 degrees to the zero-speed left stop.
    speed = 0 if animated else {"forming":24, "stable":60, "unstable":112}.get(state,0)
    needle = dial(root,3.55,4.63,2.15,-64+126*speed/120,tachometer=True)
    if broken:
        root.box("fallen-rim-section",(4.85,3.02,2.35),(10.1,4.35,3.85),"copper",
                 rotation_origin=(7.1,3.6,3),rotation=(0,-16,11))
    if animated:
        spin(root.shape, [(ring,"Z",1), *train, *roller_parts, (needle,"Z",0)])


def stabilizer(root, *, cutaway=False, animated=False, running=True):
    root.box("sole",(1.30,0,1.30),(14.70,.96,14.70),"stone")
    root.box("flange",(2.25,.96,2.25),(13.75,1.54,13.75),"iron")
    for x in (2.70,12.58):
        for z in (2.70,12.58):
            root.box(f"holdfast-{x}-{z}",(x,1.53,z),(x+.74,1.94,z+.74),"bronze")
    # The supply meets the standard steam pipe on the horizontal block centre.
    root.sleeve("pipe-flange",(8,8,15.40),"z",2.70,1.20,"copper",thickness=1.13)
    root.sleeve("inlet",(8,8,12.70),"z",1.69,4.24,"copper",thickness=.52)
    outer = 3.38
    panels = range(1,6) if cutaway else range(8)
    for i,(y,r,h,wall,mat) in enumerate(((2.02,outer+.43,.97,1.20,"iron"),(5.58,outer,6.15,.59,"copper"),
                                         (8.81,outer+.20,.64,1.12,"bronze"),(9.43,outer-.33,.66,1.22,"iron"))):
        root.sleeve(f"casing-{i}",(8,y,8),"y",r,h,mat,thickness=wall,panels=panels)
    for side in (-1,1):
        x=8+side*(outer+.10)
        root.box(f"tie-{side}",(x-.23,2.42,7.72),(x+.23,9.11,8.28),"iron")
    root.sleeve("stationary-neck",(8,10.15,8),"y",1.72,2.28,"bronze",thickness=.55)
    # Copper rain skirt over the stationary steam casing. Leave the gauge
    # saddle and pipe joint clear and keep the fork's swept space intact.
    root.sleeve("skirt",(8,2.95,8),"y",3.56,.74,"patina",thickness=.23,panels=panels)
    root.sleeve("neck-band",(8,10.94,8),"y",1.82,.38,"plate",thickness=.14,panels=panels)
    for side in (-1,1):
        x = 8+side*3.48
        for i,y in enumerate((3.45,7.92)):
            root.box(f"retainer-{side}-{i}",(x-.33,y,7.58),(x+.33,y+.5,8.42),"bronze")
    rotor = root.joint("rotating-fork",(8,0,8))
    rotor.sleeve("lower-journal",(0,6.26,0),"y",1.07,2.52,"copper",thickness=.36,panels=panels)
    rotor.sleeve("hollow-spindle",(0,10.96,0),"y",1.07,5.40,"copper",thickness=.36,panels=panels)
    rotor.box("port-web",(-.27,7.51,-.85),(.27,8.27,-.55),"bronze")
    root.sleeve("steam-gallery",(8,7.92,8),"y",1.81,2.1,"bronze",thickness=.43,
                panels=[n for n in panels if n!=4])
    root.sleeve("inlet-extension",(8,8,10.31),"z",1.12,1.52,"copper",thickness=.31)
    if not cutaway:
        root.box("gauge-saddle",(6.44,3.57,8-outer-.47),(9.56,6.91,8-outer+.28),"iron")
        dial(root,8,5.91,8-outer-.60,-23 if running else 58)
    rotor.box("yoke",(-4.33,12.14,-1.02),(4.33,13.68,1.02),"iron")
    for side in (-1,1):
        x=side*3.59
        rotor.box(f"tine-{side}",(x-.73,13.67,-.73),(x+.73,21.09,.73),"iron")
        rotor.box(f"insulator-{side}",(x-.92,19.73,-.91),(x+.92,21.40,.91),"clay")
        rotor.box(f"tip-{side}",(x-.77,21.40,-.77),(x+.77,22.75,.77),"temporal",glow=70 if running else 0)
        rotor.box(f"riser-{side}",(x+side*.88-.29,13,-.39),(x+side*.88+.29,20.15,.39),"copper")
        rotor.box(f"feed-arm-{side}",(min(0,x)-.93,12.12,-.65),(max(0,x)+.93,12.61,.71),"copper")
        rotor.sleeve(f"tangential-jet-{side}",(x+side*.88,19.95,side*1.04),"z",.69,2.24,"bronze",thickness=.30)
    if animated:
        spin(root.shape,[(rotor,"Y",1)])


def build():
    package = ModelPackage("rift_machinery")
    for name in ("generator", "wreck", "stabilizer", "running"):
        root = new_model("rift-" + name)
        if name in ("generator", "wreck"):
            generator(root, "breached" if name == "wreck" else "idle", animated=name == "generator")
        else:
            stabilizer(root, animated=name == "running", running=name == "running")
        package.shape(root.shape, f"assets/gearwright/shapes/block/rift/{name}.json")
    return finish_workshop(package)
