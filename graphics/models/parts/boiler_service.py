"""Serviceable rectangular hearth, flush vessel and square pipe union."""
from graphics.models.parts.boiler_vessel import shell
from graphics.models.parts.steam_workshop import boiler_port
from graphics.models.parts.steam_consumers import panel, hole


def fitting(part, mode):
    boiler_port(part, mode)
    if mode == "steam":
        old_pointer = part.name("gauge-needle")
        part.shape.elements[:] = [e for e in part.shape.elements if not e.name.startswith(old_pointer)]
        for angle in (-120, -60, 0, 60, 120):
            tick = part.joint("tick-"+str(angle), (8,13,-.16), (0,0,angle))
            tick.box("mark",(-.08,.96,-.07),(.08,1.25,0),"iron")


def pointer(part, angle=None):
    pose = {} if angle is None else {"rotation_origin":(8,13,0), "rotation":(0,0,angle)}
    part.box("needle",(7.87,12.82,-.36),(8.13,14.04,-.24),"iron",**pose)


def hearth(part, fuel):
    part.box("floor",(0,0,0),(16,1.5,16),"brick")
    for x in (0,14.8):
        for z in (0,14.8):
            part.box(f"corner-{x}-{z}",(x,1.5,z),(x+1.2,14.9,z+1.2),"brick")
    part.rim("seat",8,8,14.9,16,8,1.0,"iron")
    for i in range(7):
        x=1.35+2*i
        part.box(f"heating-grate-{i}",(x,15.05,1),(x+1.30,16,15),"iron")
        part.box(f"firebar-{i}",(x,3.0,1.20),(x+1.1,4.0,14.8),"iron")
    if fuel == "empty":
        return
    part.box("coal-bed",(1.2,4,1.2),(14.8,5.20,14.8),"coal")
    for i,(x,z,w,d,h) in enumerate(((1.7,2,3.5,3,1.6),(6,2.6,3.8,3.1,1.1),(10.4,1.7,3.4,4.0,1.8),
                                     (2,6,4.2,3.8,1.4),(7.3,6.4,3.2,3.4,1.9),(11.1,7,2.8,3.1,1.1),
                                     (2,10.5,3.8,3.2,1.2),(6.5,10.8,4.2,3.3,1.7),(11.5,11.1,2.4,2.6,1.5))):
        part.box(f"black-coal-{i}",(x,5.20,z),(x+w,5.2+h,z+d),"coal")
    if fuel == "lit":
        for i,(x,z) in enumerate(((5.5,3),(8,5.8),(4,10),(10.6,8),(11,12))):
            part.box(f"ember-{i}",(x,5.20,z),(x+.46,5.45,z+1.1),"ember",glow=80)


def wall(part, mode, opened=False):
    cut = (3.4,3.1,12.6,12.65) if mode=="door" else (4.7,4.7,11.3,11.3)
    panel(part,"masonry",(1.2,1.5,0),(14.8,14.9,1.2),2,[cut] if mode!="wall" else [],"brick")
    if mode=="wall":
        return
    x,y,u,v=cut
    panel(part,"reveal",(x-.55,y-.55,-.13),(u+.55,v+.55,0),2,[cut],"iron")
    if mode=="feed":
        return
    pivot = part.joint("hinge",(x,y,-.16),(0,80 if opened else 0,0))
    pivot.box("door",(.04,.04,-.46),(u-x-.04,v-y-.04,0),"iron")
    pivot.box("handle",(6.9,6.1,-.89),(8.45,6.7,-.46),"bronze")
    for n in (1.3,6.5):
        pivot.box(f"strap-{n}",(-.22,n,-.69),(2.6,n+.48,-.46),"iron")


def union(part,z=32):
    # The broad end matches the square copper pipe. The stepped tail seats the admission tube.
    for name,width,bore,near,far,metal in (("face",3.2,2.0,-.50,0,"iron"),
            ("socket",2.38,1.4,-1.02,-.50,"copper"),("reducer",1.65,.65,-1.45,-1.02,"bronze"),
            ("tail",.92,.44,-1.85,-1.45,"copper")):
        panel(part,"union-"+name,(8-width,8-width,z+near),(8+width,8+width,z+far),2,[hole(8,8,bore)],metal)
    for x in (5.5,10.5):
        for y in (5.5,10.5):
            part.box(f"flange-bolt-{x}-{y}",(x-.24,y-.24,z-.70),(x+.24,y+.24,z-.50),"bronze")
