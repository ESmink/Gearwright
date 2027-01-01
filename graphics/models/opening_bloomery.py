"""Opening bloomery C. One refractory shaft, opposing doors and an independent rake."""
import math
from dataclasses import replace

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import Shape, ModelPackage, animate
from graphics.models.parts.steam_workshop import Part

PITCH = 8 / math.tau  # eight teeth at one model unit per tooth
SPLIT = 3.78
MATERIALS = {
    "masonry": "block/clay/refractory/tier3/front1",
    "lining": "block/clay/refractory/tier3/side",
    "rim": "block/clay/refractory/tier3/top",
    "soot": "block/clay/bloomery/inside",
    "iron": "block/metal/sheet-plain/iron2",
    "black": "block/metal/anvil/iron",
    "bronze": "block/metal/sheet/tinbronze1",
    "temporal": "item/resource/temporalgear",
    "ember": "block/coal/ember",
    "coal": "block/coal/charcoal",
    "heat": "block/fire-orange",
}


def new(name):
    shape = Shape(name)
    for k, path in MATERIALS.items():
        shape.texture(k, "game:" + path)
    return Part(shape)


def pinion(wheel):
    """The actual rack driver and its smaller, coaxial temporal gear."""
    wheel.sleeve("pitch-root",(0,0,0),"z",PITCH-.17,.70,"iron",thickness=.60)
    wheel.box("shaft",(-.34,-.34,-1.56),(.34,.34,1.34),"black")
    for i in range(8):
        wheel.box(f"tooth-{i}",(-.18,PITCH-.27,-.33),(.18,PITCH+.21,.33),"bronze",
                  rotation_origin=(0,0,0),rotation=(0,0,22.5+i*45))
    wheel.sleeve("hub",(0,0,-.52),"z",.67,.36,"bronze",thickness=.34)
    wheel.sleeve("source",(0,0,-.96),"z",1.09,.49,"temporal",thickness=.60)
    for i in range(8):
        wheel.box(f"key-{i}",(-.20,.95,-1.20),(.20,1.39,-.72),"temporal",
                  rotation_origin=(0,0,0),rotation=(0,0,45*i),glow=35)
    wheel.sleeve("retainer",(0,0,-1.33),"z",.51,.22,"bronze",thickness=.21)


def gate_drive(root, x, y):
    mounting = root.joint("gate-bearing",(x,y,.55))
    mounting.box("chair",(-1.33,-1.23,.86),(1.33,1.23,2.60),"black")
    mounting.sleeve("bush",(0,0,.75),"z",.79,.65,"bronze",thickness=.43)
    wheel = mounting.joint("pinion",(0,0,0))
    pinion(wheel)
    return wheel


def door(leaf, x0, x1, y0, y1):
    leaf.box("plate",(x0,y0,1.19),(x1,y1,1.96),"iron")
    leaf.box("tile",(x0+.025,y0+.03,1.96),(x1-.025,y1-.04,2.53),"lining")
    for y in (y0+.39,y1-.92):
        leaf.box(f"strap-{y}",(x0,y,.92),(x1,y+.50,1.19),"black")
        for x in (x0+.50,x1-.50):
            leaf.box(f"stud-{x}-{y}",(x-.14,y+.10,.77),(x+.14,y+.40,.92),"bronze")
    leaf.box("vent",(x0+.49,y0+2.30,1.11),(x1-.49,y0+2.96,1.19),"coal")
    leaf.box("slit",(x0+.67,y0+2.47,1.08),(x1-.67,y0+2.79,1.11),"ember",glow=155)


def split_gate(root):
    # Keep the original iron leaves and the reversible pinion on both hearths.
    base = 15.08
    x, y = 8, base+7.05
    wheel = gate_drive(root,x,y)
    leaves = []
    for side in (-1,1):
        leaf = root.joint("left" if side<0 else "right",(0,0,0))
        leaves.append(leaf)
        door(leaf,8+min(0,side*3.77),8+max(0,side*3.77),base,base+5.34)
        level = y-side*PITCH
        start = 4.02 if side>0 else 3.98
        rail_y = level-.70 if side>0 else level+.17
        leaf.box("rack",(start,rail_y,.19),(start+8,rail_y+.53,.90),"iron")
        for i in range(9):
            leaf.box(f"cog-{i}",(start-.19+i,level-.22,.25),(start+.19+i,level+.22,.85),"iron")
        foot = 4.37 if side<0 else 10.85
        leaf.box("hanger",(foot,base+4.89,.91),(foot+.73,rail_y+.38,1.28),"black")
    for i,level in enumerate((base-.50,base+5.37,base+9.33)):
        if i==0:
            for x in (.20,11.31):
                root.box(f"sill-{x}",(x,level,1.30),(x+4.49,level+.48,2.55),"black")
        else:
            root.box(f"slide-{i}",(.20,level,1.30),(15.80,level+.48,2.67),"black")
        for x in (.51,14.75):
            root.box(f"end-{i}-{x}",(x,level-.07,.95),(x+.74,level+.55,1.34),"bronze")
    return wheel,*leaves


def course(root, name, base, top, radius, wall, material, cut):
    """Cut the near half of each course away along the centre of the charge."""
    if not cut:
        root.rim(name,8,9,base,top,radius,wall,material)
        return
    for suffix,z in (("front",9-radius),("back",9+radius-wall)):
        root.box(name+"-"+suffix,(8,base,z),(8+radius,top,z+wall),material)
    root.box(name+"-far",(8+radius-wall,base,9-radius+wall),(8+radius,top,9+radius-wall),material)


def stack(root, ceiling, top, cut):
    # Two staggered layers around the shaft, shoulder, removable charging plate
    # and a small open flue. The cap limits the outlet without choking the draught.
    course(root,"stack",ceiling,top,6.46,2.28,"masonry",cut)
    course(root,"firebrick",ceiling,top,4.18,1.08,"lining",cut)
    course(root,"girdle",ceiling+.31,ceiling+1.13,6.79,.36,"black",cut)
    course(root,"crown",top,top+1.02,6.60,3.45,"lining",cut)
    course(root,"neck",top+1.02,top+1.60,5.02,1.90,"masonry",cut)
    course(root,"seat",top+1.60,top+2.02,5.22,2.04,"black",cut)
    course(root,"charging-plate",top+2.02,top+2.35,4.77,3.28,"iron",cut)
    course(root,"flue",top+2.35,top+3.18,1.87,.41,"black",cut)
    course(root,"flue-lip",top+3.18,top+3.52,2.09,.63,"iron",cut)
    for x in ((11.04,) if cut else (4.39,11.04)):
        for z in (7.35,10.16):
            root.box(f"lug-{x}-{z}",(x,top+2.35,z),(x+.57,top+2.95,z+.49),"black")
        root.box(f"handle-{x}",(x,top+2.95,7.35),(x+.57,top+3.28,10.65),"bronze")
    # Residual charcoal and ore are above the extraction pocket.
    low = ceiling+.04
    for i, (mat,glow) in enumerate((("ember",140),("coal",0),("soot",0),("coal",0))):
        y = low+i*1.28
        root.box(f"charge-{i}",(8 if cut else 5.02,y,6.01),(10.98,y+1.28,11.99),mat,glow=glow)


def air_box(root, cut):
    # A hollow base distributes the draught to both side tuyeres. In the longer
    # model this passage continues below the rack all the way to the rear grille.
    end = 15.49
    root.box("sole",(.20,0,.44),(15.8,1.30,end+.28),"black")
    for i,x in enumerate((.57,14.28)):
        if i or not cut:
            root.box(f"duct-wall-{i}",(x,1.30,.84),(x+1.15,5.14,end),"masonry")
    root.box("duct-top",(3.42 if not cut else 8,4.53,1.48),(12.58,5.14,15.48),"lining")
    for i,x in enumerate((1.72,12.58)):
        if i or not cut:
            for j,(a,b) in enumerate(((1.48,7.22),(10.43,15.48))):
                root.box(f"duct-roof-{i}-{j}",(x,4.53,a),(x+1.70,5.14,b),"lining")
    inlet = .84
    sign = -1
    face = inlet
    depth = face-sign*.65
    for i in range(3):
        y = 1.61+i*1.05
        root.box(f"air-louvre-{i}",(4.15,y,depth-.38),(11.85,y+.30,depth+.38),"black",
                 rotation_origin=(8,y+.15,depth),rotation=(sign*33,0,0))
    for x in (1.72,11.85):
        root.box(f"jamb-{x}",(x,1.30,inlet),(x+2.43,4.53,inlet+.74),"masonry")
    root.box("inlet-head",(1.72,4.53,inlet),(14.28,5.14,inlet+.74),"black")
    for i in range(7):
        x = 4.22+1.18*i
        root.box(f"grille-{i}",(x,1.30,face-.23),(x+.43,4.53,face+.23),"iron")
    for j,y in enumerate((1.35,4.02)):
        z = face+sign*.31
        root.box(f"damper-{j}",(3.83,y,z-.14),(12.18,y+.47,z+.14),"black")
    root.box("back-sill",(1.72,1.3,14.72),(14.28,4.53,15.49),"masonry")
    # Wrap the strap over the corner posts, keeping its inner edge in place.
    root.rim("strap",8,8.07,4.83,5.57,7.70,.54,"black")


def cheek(root, side, port, ceiling, top):
    """Brick-lined air passage between the base and the charcoal on each side."""
    def piece(name,x0,x1,y0,y1,z0,z1,mat="masonry"):
        if side:
            x0,x1 = 16-x1,16-x0
        root.box(f"{name}-{side}",(x0,y0,z0),(x1,y1,z1),mat,glow=122 if mat=="ember" else 0)
    piece("outer-wall",.60,1.72,5.14,port,2.56,15.47)
    piece("outer-crown",.60,1.72,port+1.25,ceiling,2.56,15.47)
    piece("port-front",.60,1.72,port,port+1.25,2.56,7.22)
    piece("port-rear",.60,1.72,port,port+1.25,10.43,15.47)
    piece("pedestal",.60,4.28,5.14,9.50,.85,2.56)
    piece("front-jamb",1.72,4.28,5.14,ceiling,2.56,7.22,"lining")
    piece("rear-jamb",1.72,4.28,5.14,ceiling,10.43,15.47,"lining")
    piece("inner-wall",3.42,4.28,5.14,port,7.22,10.43,"lining")
    piece("arch",1.72,4.28,port+1.25,ceiling,7.22,10.43,"lining")
    for i,(a,b) in enumerate(((2.56,7.22),(10.43,13.24))):
        piece(f"tile-{i}",4.28,4.64,10,ceiling,a,b,"lining")
    piece("tuyere-sill",4.28,4.64,10,port,7.22,10.43,"rim")
    piece("tuyere-top",4.28,4.64,port+1.25,ceiling,7.22,10.43,"rim")
    for z in (2.38,14.10):
        piece(f"stile-{z}",.4,1.37,1.04,top-.03,z,z+1.34,"black")
        for y in (2.60,8.22,ceiling+1.40):
            piece(f"bolt-{z}-{y}",.30,1.47,y,y+.41,z+.25,z+.71,"bronze")
    # Small shuttered inspection port at the level of the coals.
    for i,y in enumerate((port-.51,port+1.25)):
        piece(f"frame-{i}",.24,.60,y,y+.51,6.59,11.05,"black")
    for i,z in enumerate((6.59,10.43)):
        piece(f"frame-end-{i}",.24,.60,port,port+1.25,z,z+.63,"black")
    piece("port-glow",.47,.55,port,port+1.25,7.22,10.43,"ember")
    for i,z in enumerate((7.45,8.65,9.85)):
        piece(f"port-bar-{i}",.04,.18,port-.18,port+1.42,z,z+.32,"iron")



def shell(root, cut):
    ceiling = 20.46
    top = 28.36
    port = 18.43
    air_box(root,cut)
    for side in (0,1):
        if not cut or side:
            cheek(root,side,port,ceiling,top)
    root.box("fuel-collar",(5.04,21.14,15.46),(10.96,26.86,15.86),"black")
    root.box("fuel-inlet",(5.58,21.68,15.86),(10.42,26.32,15.95),"coal")
    root.box("back-wall",(4.28,10,13.24),(11.72,ceiling,15.47),"masonry")
    root.box("rear-tile",(4.64,11.46,12.79),(11.36,ceiling,13.24),"lining")
    root.box("back-plinth",(4.28,5.14,13.24),(11.72,9.50,15.47),"masonry")
    root.box("hearth-cradle",(4.33,11.91,2.53),(11.67,13.63,13.24),"lining")
    for i in range(5):
        z = 2.74+2*i
        root.box(f"support-{i}",(4.65,13.63,z),(11.35,12.58+.46*z,z+2),"lining")
    root.box("rake-hood",(4.39,11.04,1.43),(11.61,11.91,2.53),"black")
    for x in (1.12,11.75):
        root.box(f"apron-{x}",(x,9.5,1.18),(x+3.13,14.58,2.56),"masonry")
    # The work moves between two banks of coals. Keep the rake and pusher
    # clear of the fuel, with a continuous firebrick floor over the drive.
    for i,x in enumerate((4.65,10.55)):
        if cut and not i:
            continue
        for j in range(5):
            z = 4.64+1.59*j
            bottom = 13.865+.46*z
            high = min(ceiling-.61,bottom+2.39+.29*(j%2))
            root.box(f"cinder-{i}-{j}",(x,bottom,z),(x+.80,high,z+1.58),"ember",glow=170)
            root.box(f"lump-{i}-{j}",(x+.04,high,z+.09),(x+.76,high+.48,z+1.41),"coal")
    for i in range(4):
        x = 4.94+i*1.55
        if cut and i<2:
            continue
        lo = 18.30
        root.box(f"coals-{i}",(x,lo,9.61),(x+1.53,ceiling-.48,11.56),
                 "heat" if i%2 else "ember",glow=170)
        root.box(f"charcoal-{i}",(x,ceiling-.48,9.65),(x+1.51,ceiling,11.54),"coal")
    stack(root,ceiling,top,cut)
    if not cut:
        root.box("front-guard",(4.12,5.61,.77),(11.86,9.49,1.34),"black")
        root.box("cleanout",(4.63,6.03,.53),(11.35,9.02,.77),"iron")
        root.box("handle",(6.67,7.30,.12),(9.33,7.73,.53),"bronze")
        for y in (6.23,8.22):
            root.box(f"hinge-{y}",(4.36,y,.30),(5.37,y+.55,.77),"black")


def table(root, cut):
    # The rack and anvil share one datum. On C the narrow sweep passes
    # below the inclined charging chute, with no teeth underneath the work.
    rear = 15.77
    start = -.63
    z = 2.37
    root.box("bed-front",(4.22,9.50,-4.86),(11.78,10,z-1.49),"iron")
    root.box("bed-side",(7.40,9.50,z-1.49),(11.78,10,z+1.49),"iron")
    root.box("bed-rear",(4.22,9.50,z+1.49),(11.78,10,rear),"iron")
    root.box("lower-bearing",(4.24,7.94,z-.82),(7.13,8.97,z+.82),"black")
    for x in (4.22,10.56):
        if not cut or x>8:
            root.box(f"pier-{x}",(x,5.17,2.15),(x+1.22,8.97,13.18),"soot")
        root.box(f"rest-{x}",(x,8.97,5.61),(x+1.22,9.5,7.59),"black")
    for x in (4.4,10.68):
        root.beam(f"bracket-{x}",(x,5.49,.84),(x,9.52,-4.57),.72,.68,"black")
    # Inclined floor runs through the throat to a lip just behind the anvil.
    angle = -math.degrees(math.atan(.46))
    chute = root.joint("chute",(8,11.62,-4.88),(angle,0,0))
    chute.box("floor",(-3.26,-.47,0),(3.26,0,8.08),"iron")
    chute.box("hot-floor",(-3.26,-1.16,8.08),(3.26,0,18.94),"lining")
    for s in (-1,1):
        x = s*3.03
        chute.box(f"lip-{s}",(x-.23,0,0),(x+.23,1.06,6.06),"black")
        root.beam(f"prop-{s}",(8+x,10,-3.26),(8+x,13.4,.16),.45,.49,"iron")
    # Outboard take-off. The cutaway exposes the lower gear, thrust washer and guide shoes.
    driver = root.joint("ram-bearing",(5.96,10.49,z),(-90,0,0))
    rotor = driver.joint("drive",(0,0,0))
    pinion(rotor)
    driver.sleeve("thrust",(0,0,-.47),"z",.62,.20,"bronze",thickness=.25)
    driver.sleeve("collar",(0,0,.72),"z",.54,.34,"bronze",thickness=.19)
    rack = root.joint("ram",(0,0,0))
    edge = 5.96+PITCH
    rack.box("bar",(edge+.18,10.12,start+.44),(8.65,10.87,rear),"black")
    for i in range(1, math.floor(rear-start)+1):
        rack.box(f"cog-{i}",(edge-.21,10.18,start+i-.17),(edge+.22,10.79,start+i+.17),"iron")
    rack.box("palm",(5.54,10.06,start),(10.46,10.96,start+.52),"iron")
    for i in range(3):
        rack.box(f"nose-{i}",(5.60+1.75*i,10.07,start-.24),(6.88+1.75*i,10.86,start),"black")
    # One shoe opposite the pinion takes the lateral force even at full extension.
    root.box("side-bearing",(8.70,10.01,z-.8),(9.79,11.04,z+.80),"bronze")
    for i, seat in enumerate((z+1.63,z+2.52)):
        root.box(f"right-guide-{i}",(8.70,10.01,seat),(9.79,11.04,seat+.64),"bronze")
        root.box(f"left-guide-{i}",(6.09,10.01,seat),(6.93,11.04,seat+.64),"bronze")
        root.box(f"keeper-{i}",(6.11,11.04,seat),(9.74,11.27,seat+.64),"iron")
    return rack,rotor



def model(hot=False, cut=False):
    root = new("opening-bloomery")
    shell(root,cut)
    wheel,left,right = split_gate(root)
    rake,rotor = table(root,cut)
    # The server can independently hold the doors at any point and reverse the rake.
    motion = animate(root.shape,"Doors and rake","transfer",49,version=1,
                     on_activity_stopped="Stop",on_animation_end="Hold")
    for t in range(49):
        travel = min(16,t)*SPLIT/16
        push = max(0,t-16)*10.93/32
        motion.keyframe(t,left.parent,offsetX=-travel)
        motion.keyframe(t,right.parent,offsetX=travel)
        motion.keyframe(t,wheel.parent,rotationZ=math.degrees(travel/PITCH))
        motion.keyframe(t,rake.parent,offsetZ=-push)
        motion.keyframe(t,rotor.parent,rotationZ=math.degrees(push/PITCH))
    root.shape.add_animation(motion.build())
    # Only the refractory hot face, fire bed and inspection slots reach incandescence.
    def finish(e):
        lining = e.name.startswith(("firebrick-", "tile-", "tuyere-", "rear-tile", "chute-hot-floor",
                                     "left-tile","right-tile","inner-wall","arch-"))
        def surface(f):
            if hot and lining:
                return replace(f,texture="#ember",glow=172)
            if not hot and f.texture in ("#ember","#heat"):
                return replace(f,texture="#soot",glow=0)
            return f
        return replace(e,faces=type(e.faces)((k,surface(v)) for k,v in e.faces.items()))
    root.shape.elements[:] = [finish(e) for e in root.shape.elements
                             if hot or not e.name.startswith(("charge-","coals-","cinder-","lump-","charcoal-"))]
    return root.shape


def build():
    package = ModelPackage("opening_bloomery")
    for name in ("cold","hot"):
        package.shape(model(name=="hot"),f"assets/gearwright/shapes/block/foundry/bloomery-{name}.json")
    return finish_workshop(package)
