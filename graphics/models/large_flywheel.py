"""Approved floor truss and ceiling hanger with a sliding alarm weight."""
import math

from gearwright_graphics.model import ModelPackage, Shape, animate
from graphics.models.parts.steam_workshop import Part
from graphics.models.parts.workshop_finish import BOARD, BRASS, COPPER, FRAME, IRON, finish


TEXTURES = {"oak": FRAME, "boards": BOARD, "iron": IRON, "brass": BRASS, "copper": COPPER,
            "stone": "game:block/stone/polishedrock/basalt", "bronze": "game:block/metal/sheet/tinbronze1",
            "steel": "game:block/metal/sheet/steel1", "white": "game:block/clay/flintporcelain/fired"}


def blank(name):
    shape = Shape(name)
    for key, path in TEXTURES.items():
        shape.texture(key, path)
    return Part(shape)


def hoop(part, name, inner, outer, front, back, key, n=16, cut=False):
    """Split rim, centered on the shaft. Radius measures to the flats."""
    w = (outer+inner)/2 * math.tan(math.pi/n)
    for i in range(n):
        if cut and (i == 0 or i >= n*3//4):
            continue
        part.box(f"{name}-{i}",(-w,inner,front),(w,outer,back),key,
                 rotation_origin=(0,0,0), rotation=(0,0,i*360/n))


def flat_beam(part, label, start, end, width, depth, material):
    x,y,z = start
    assert end[2] == z
    angle = -math.degrees(math.atan2(end[0]-x,end[1]-y))
    part.box(label,(x-width/2,y,z-depth/2),(x+width/2,y+math.dist(start,end),z+depth/2),
             material,rotation_origin=start,rotation=(0,0,angle))


def truss(frame, hanging):
    foot = frame.joint("bed",(8,8,8),(0,0,180 if hanging else 0))
    for i in range(5):
        x = i*15-37.5
        foot.box(f"plinth-{i}",(x,-40,-7.72),(x+14.96,-37.4,7.72),"oak" if hanging else "stone")
    for side in (-1,1):
        yoke = foot.joint(f"yoke-{side}",(0,0,side*6.23),(0,180 if side==1 else 0,0))
        yoke.box("sole",(-36.5,-37.4,-1.46),(36.5,-34.2,1.46),"oak")
        for s in (-1,1):
            x = 26*s
            yoke.box(f"shoe-{s}",(x-4,-37.5,-1.67),(x+4,-33,1.65),"iron")
            yoke.box(f"pin-{s}",(x-.77,-36.2,-1.77),(x+.77,-34.8,-1.64),"bronze")
            if hanging:
                flat_beam(yoke,f"hanger-{s}",(s*4,-35,0),(s*4,-1.6,0),2.65,2.4,"iron")
                flat_beam(yoke,f"tie-{s}",(x,-34,0),(s*4,-6,0),2.15,2.25,"oak")
            else:
                flat_beam(yoke,f"brace-{s}",(x,-34.5,0),(s*3,-2.4,0),3.16,2.65,"oak")
                flat_beam(yoke,f"rib-{s}",(s*23,-32,-1.36),(s*4,-5.5,-1.36),1.04,.38,"iron")
                flat_beam(yoke,f"leg-{s}",(s*5.6,-35,0),(s*2.7,-3.3,0),2.5,2.42,"oak")
                yoke.box(f"girt-{s}",(min(s*6,s*17),-22.1,-.95),(max(s*6,s*17),-20,.95),"oak")
        yoke.box("seat",(-6.3,-4.7,-1.42),(6.3,-2.8,1.42),"iron")
        yoke.sleeve("pillow",(0,0,0),"z",4.07,2.65,"iron",thickness=1.54)
        yoke.sleeve("bush",(0,0,0),"z",2.55,3.10,"bronze",thickness=.86)
        for s in (-1,1):
            yoke.box(f"bolt-{s}",(4.92*s-.48,-4.2,-1.57),(4.92*s+.48,-3.25,-1.41),"brass")


def rotor(wheel, swept):
    wheel.box("shaft",(-1.11,-1.11,-8),(1.11,1.11,8),"iron")
    hoop(wheel,"hub",1.33,6.36,-3.49,3.49,"oak",12)
    for s in (-1,1):
        hoop(wheel,f"flange-{s}",2.15,6.71,3.65*s-.67,3.65*s+.67,"iron",12)
        hoop(wheel,f"key-{s}",1.41,2.72,4.22*s-.24,4.22*s+.24,"bronze",8)
    # Split, strapped iron rim. Two rows of bosses retain the felloe segments.
    hoop(wheel,"tyre",32.1,36.1,-4,4,"iron",36)
    hoop(wheel,"felloes",29.92,32.4,-3.34,3.34,"oak",36)
    for s in (-1,1):
        hoop(wheel,f"lip-{s}",34.9,35.63,4*s-.20,4*s+.20,"steel",36)
        hoop(wheel,f"fillet-{s}",31.19,32.54,3.36*s-.27,3.36*s+.27,"bronze",36)
    for i in range(12):
        shoe = wheel.joint(f"splice-{i}",(0,0,0),(0,0,30*i))
        for side in (-1,1):
            shoe.box(f"clamp-{side}",(-1.26,29.52,side*3.93-.38),(1.26,34.87,side*3.93+.38),"iron")
            for h in (30.82,33.60):
                shoe.box(f"nut-{h}-{side}",(-.48,h-.48,side*4.29-.22),(.48,h+.48,side*4.29+.22),"brass")
        if i in (0,6):
            shoe.box("index",(-.73,34.94,-4.35),(.73,36.23,4.35),"white")
    for i in range(6):
        spoke = wheel.joint(f"spoke-{i}",(0,0,0),(0,0,60*i+(0 if swept else 15)))
        if swept:
            points = [(0,4),(3.8,11),(4.51,20),(0,31)]
            for j, ((x,y),(xx,yy)) in enumerate(zip(points, points[1:])):
                flat_beam(spoke,f"web-{j}",(x,y-.35,0),(xx,yy+.35,0),3.95,4,"iron")
                flat_beam(spoke,f"inset-{j}",(x,y-.24,-2.08),(xx,yy+.24,-2.08),1.38,.42,"bronze")
        else:
            spoke.box("trunk",(-1.93,4.9,-2.5),(1.93,16.75,2.5),"boards")
            for s in (-1,1):
                flat_beam(spoke,f"fork-{s}",(s*.69,15.10,0),(s*8.15,29.94,0),2.30,3.85,"boards")
                spoke.box(f"plate-{s}",(-2.20,13.4,s*2.13-.63),(2.20,17.42,s*2.13+.63),"iron")
                spoke.box(f"pin-{s}",(-.56,14.96,s*2.78-.24),(.56,16.08,s*2.78+.24),"bronze")
        spoke.box("root",(-2.09,5.63,-2.75),(2.09,8.48,2.75),"iron")


def warning(frame, wheel, hanging):
    # A spring-returned radial dog on the hub meets the feeler only at low speed.
    dog = wheel.joint("dog",(0,0,0))
    wheel.box("slide",(-1.20,4.64,-4.45),(1.20,6.58,-3.58),"bronze")
    dog.box("toe",(-.60,3.98,-3.87),(.60,8.06,-3.36),"steel")
    dog.box("weight",(-1.04,7.37,-4.54),(1.04,8.8,-3.84),"brass")
    base = frame.joint("alarm",(8,8,8))
    flat_beam(base,"stay",(2.69,1.84,-6.14),(10,7.64,-6.14),1.4,1.68,"iron")
    base.box("bridge",(9,6.96,-7.12),(23,8.27,-5.24),"oak")
    # Pin the outer end to the front trestle. On the inverted yoke the
    # diagonal is above the gong, so suspend its crown instead.
    x,y = (13.43,18) if hanging else (11.31,-14)
    seat = (21.88,16.33) if hanging else (21.88,7.61)
    flat_beam(base,"support",(x,y,-6.22),(*seat,-6.22),1.54,1.68,"iron")
    for label,(px,py) in (("foot",(x,y)),("heel",seat)):
        base.box(label+"-strap",(px-1.18,py-1.13,-7.64),(px+1.18,py+1.13,-5.32),"iron")
        base.box(label+"-pin",(px-.51,py-.51,-7.91),(px+.51,py+.51,-7.53),"bronze")
    base.box("pivot",(9.38,6.97,-7.69),(10.62,8.24,-5.11),"bronze")
    # A shallow spun bell with a rolled skirt. The hammer reaches it from below.
    base.box("standard",(21.64,7.42,-6.84),(22.91,16.77,-5.51),"iron")
    base.box("crown",(16.67,15.66,-6.97),(22.42,16.95,-5.42),"oak")
    base.box("stud",(16.98,13.74,-6.57),(17.96,15.94,-5.67),"bronze")
    for i,(w,lo,hi) in enumerate(((1.48,13.52,14.41),(2.16,11.44,13.52),(2.74,10.48,11.44),(3.17,9.78,10.48))):
        base.box(f"bell-{i}",(17.5-w,lo,-6.05-.49*w),(17.5+w,hi,-6.05+.49*w),
                 "bronze" if i==2 else "brass")
    arm = base.joint("rocker",(10,7.56,-7.35))
    arm.box("lever",(-11.56,-.39,-.29),(7.81,.39,.29),"iron")
    arm.box("feeler",(-11.41,-.37,.14),(-8.63,.37,3.39),"bronze")
    arm.box("head",(6.62,.22,-.28),(8.42,2.22,1.63),"bronze")
    base.box("backplate",(11.92,4.18,-5.98),(16.69,7.42,-5.14),"iron")
    base.box("scale",(11.36,3.31,-7.08),(17.2,5.48,-5.58),"brass")
    for i in range(5):
        base.box(f"mark-{i}",(11.9+i*1.14,4.29,-7.34),(12.15+i*1.14,5.17,-7.06),"iron")
    slider = base.joint("selector",(14.27,3.14,-7.76))
    slider.box("adjuster",(-.51,0,0),(.51,1.29,.74),"copper")
    base.box("spring",(14.01,5.37,-6.96),(14.56,7.38,-6.48),"steel")
    return dog, arm, slider


def flywheel(hanging=False):
    frame = blank("large-flywheel-hanging" if hanging else "large-flywheel-floor")
    truss(frame,hanging)
    wheel = frame.joint("rotor",(8,8,8))
    rotor(wheel,hanging)
    dog,arm,slider = warning(frame,wheel,hanging)
    clip = animate(frame.shape,"Slow turn and bell strike","run",65,version=1,
                   on_activity_stopped="Stop",on_animation_end="Repeat")
    for f in range(65):
        phase = f*360/64
        clip.keyframe(f,wheel.parent,rotationZ=phase,rotShortestDistanceZ=True)
        clip.keyframe(f,dog.parent,offsetY=0)
        clip.keyframe(f,arm.parent,rotationZ=hammer(phase))
        clip.keyframe(f,slider.parent,offsetX=0)
    frame.shape.add_animation(clip.build())
    coast = animate(frame.shape,"Governor weight clears the bell","clear",65,version=1,
                    on_activity_stopped="Stop",on_animation_end="Repeat")
    for f in range(0,65,2):
        coast.keyframe(f,wheel.parent,rotationZ=f*360/64,rotShortestDistanceZ=True)
        coast.keyframe(f,dog.parent,offsetY=2.06)
        coast.keyframe(f,arm.parent,rotationZ=0)
        coast.keyframe(f,slider.parent,offsetX=0)
    frame.shape.add_animation(coast.build())
    return frame.shape


def hammer(degrees):
    phase = abs((degrees+180)%360-180)
    # The third sample on either side of the high point is contact.
    return -9.1*max(0,1-(phase/(3*360/64))**2)


def build():
    package = ModelPackage("large_flywheel")
    for support in ("floor","hanging"):
        model = flywheel(support=="hanging")
        package.shape(model, "assets/gearwright/shapes/block/"+model.id+".json")
    return finish(package)
