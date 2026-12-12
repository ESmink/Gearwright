"""A1 standing ring and steam-driven reaction fork."""
import math

from gearwright_graphics.model import ModelPackage, Shape, animate
from graphics.models.parts.steam_workshop import Part, end_cover


TEXTURES = {
    "stone": "block/stone/polishedrock/basalt", "iron": "block/metal/sheet-plain/iron2",
    "copper": "block/metal/sheet/copper1", "bronze": "block/metal/sheet/tinbronze1",
    "clay": "block/clay/flintporcelain/fired", "oak": "block/wood/debarked/oak",
    "dark": "block/coal/charcoal", "temporal": "item/resource/temporalgear",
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
    half_width = .22*math.tau*radius/count
    for i in range(count):
        if broken and 6 <= i <= 9:
            continue
        part.box(f"tooth-{i}",(-half_width,radius-.39,-.52),(half_width,radius+.39,.52),material,
                 rotation_origin=(0,0,0), rotation=(0,0,phase+360*i/count))


def dial(part, x, y, z, angle):
    plate = part.joint("dial",(x,y,z))
    plate.sleeve("bezel",(0,0,0),"z",1.77,.68,"bronze",thickness=.32)
    end_cover(plate,"enamel",(0,0,-.10),"z",1.46,"clay")
    for i in range(7):
        plate.box(f"mark-{i}",(-.09,1,-.46),(.09,1.30,-.43),"iron",
                  rotation_origin=(0,0,0),rotation=(0,0,-64+21*i))
    plate.box("pointer",(-.11,-.33,-.55),(.11,1.05,-.48),"dark",
              rotation_origin=(0,0,0),rotation=(0,0,angle))


def spin(shape, parts):
    motion = animate(shape,"Running","run",65,version=1,on_activity_stopped="Stop",on_animation_end="Repeat")
    for frame in range(0,65,2):
        for part, axis, turns in parts:
            motion.keyframe(frame,part.parent,**{"rotation"+axis:turns*360*frame/64,
                                                "rotShortestDistance"+axis:True})
    shape.add_animation(motion.build())


def generator(root, state="stable", animated=False):
    broken = state == "breached"
    root.box("bedplate",(.45,0,1.05),(31.55,1.15,15.2),"stone")
    for x in (2,28):
        root.box(f"shoe-{x}",(x,1.15,2),(x+2.2,1.81,14),"iron")
    for z in (2.55,11.65):
        root.box(f"sill-{z}",(1.05,1.78,z),(30.95,2.88,z+1.54),"iron")
    axle = root.joint("input-pinion",(8,8,6.35))
    axle.box("input-shaft",(-.90,-.90,-1.34),(.90,.90,9.65),"iron")
    axle.box("wood-key",(-1.16,-1.16,7.45),(1.16,1.16,9.65),"oak")
    axle.sleeve("gear-web",(0,0,0),"z",PINION-.22,1.18,"bronze",thickness=1.89)
    teeth(axle,8,PINION,22.5,"bronze")
    for z in (4.38,11.30):
        root.box(f"shaft-pedestal-{z}",(6.6,1.16,z-.65),(9.4,6.78,z+.65),"iron")
        root.sleeve(f"shaft-bearing-{z}",(8,8,z),"z",1.64,1.34,"bronze",thickness=.65)
    roller_parts = []
    for side in (-1,1):
        angle = math.radians(37)
        track, roller = PITCH-.46, (PITCH-.46)/8
        x = CENTRE + side*math.sin(angle)*(track+roller)
        y = CENTRE - math.cos(angle)*(track+roller)
        for z in (7.80,10.37):
            root.beam(f"trestle-{side}-{z}",(x+side*2.7,2.6,z),(x,y,z),1.25,1.08,"iron")
            root.sleeve(f"bush-{side}-{z}",(x,y,z),"z",.88,.84,"bronze",thickness=.32)
        spindle = root.joint(f"support-roller-{side}",(x,y,9.1))
        spindle.box("journal",(-.43,-.43,-1.77),(.43,.43,1.77),"iron")
        band(spindle,"roller",roller,.97,-.78,.78,"bronze",segments=16)
        roller_parts.append((spindle,"Z",-8))
    cx, cy = (CENTRE+1.35,CENTRE-2.60) if broken else (CENTRE,CENTRE)
    ring = root.joint("copper-rotor",(cx,cy,6.35))
    band(ring,"cog-rim",PITCH-.22,1.15,-.54,.54,"iron",broken=broken)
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
    root.box("instrument-foot",(1.96,1.16,3.32),(5.15,4.0,6.38),"iron")
    dial(root,3.55,4.63,3.05,{"idle":64,"forming":24,"decaying":39,"unstable":-64}.get(state,-12))
    if broken:
        root.box("fallen-rim-section",(4.85,3.02,2.35),(10.1,4.35,3.85),"copper",
                 rotation_origin=(7.1,3.6,3),rotation=(0,-16,11))
    if animated:
        spin(root.shape,[(ring,"Z",1),(axle,"Z",-4),*roller_parts])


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
    return package
