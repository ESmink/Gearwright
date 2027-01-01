"""Guided roller clutch and parallel-shaft leather belt drive."""
import math

from gearwright_graphics.model import ModelPackage, animate
from graphics.models.large_flywheel import blank, flat_beam, hoop
from graphics.models.parts.workshop_finish import finish


DISTANCE = 16
PULLEY = DISTANCE/math.pi
CIRCUIT = 2*DISTANCE + math.tau*PULLEY


def timber(name,wide):
    p = blank(name)
    p.shape.texture("hide","game:block/leather/plain")
    for x in ((2,14,18,30) if wide else (2,14)):
        p.box(f"rail-{x}",(x-1.42,0,.32),(x+1.42,1.35,15.68 if wide else 31.68),"oak")
    for x in ((8,24) if wide else (8,)):
        beds = (1.72,13.50,18.50,30.28) if name=="guided-roller" else (1.72,16,30.28)
        for z in ((1.85,14.15) if wide else beds):
            stand = p.joint(f"stand-{x}-{z}",(x,8,z))
            stand.box("foot",(-7.52,-6.8,-1.23),(7.52,-5.51,1.23),"boards")
            for s in (-1,1):
                flat_beam(stand,f"leg-{s}",(s*4.68,-5.68,0),(s*1.52,-1.37,0),1.69,1.84,"oak")
                stand.box(f"strap-{s}",(s*5.61-.49,-6.93,-1.37),(s*5.61+.49,-5.32,1.37),"iron")
            stand.sleeve("boss",(0,0,0),"z",2.35,1.85,"oak",thickness=.85)
            stand.sleeve("bush",(0,0,0),"z",1.56,2.13,"bronze",thickness=.40)
    return p


def drums(root):
    mains = []
    for z,label in ((8,"front"),(24,"rear")):
        main = root.joint(label,(8,8,z))
        mains.append(main)
        main.box("axle",(-.80,-.80,-6.86 if z==24 else -8),
                 (.80,.80,6.86 if z==8 else 8),"oak")
        count = 16
        hoop(main,"barrel",.96,2.84,-4.06,4.06,"boards",count)
        hoop(main,"hide",2.78,3.10,-3.66,3.66,"hide",count)
        for side in (-1,1):
            hoop(main,f"band-{side}",1.01,1.62,4.56*side-.42,4.56*side+.42,"bronze",8)
            hoop(main,f"rim-{side}",2.73,3.07,3.87*side-.26,3.87*side+.26,"iron")
        for i in range(6):
            join = main.joint(f"seam-{i}",(0,0,0),(0,0,i*60))
            join.box("lace",(-.18,3.01,-3.54),(.18,3.12,3.54),"boards" if i else "white")
            for s in (-1,1):
                join.box(f"peg-{s}",(-.33,1.53,4.04*s-.15),(.33,2.73,4.04*s+.15),"bronze")
    return mains


JOURNAL = 13.72
SLOPE = .46
SWING = 11.6


def rolled_band(part, name, inner, outer, front, back, key, n=12):
    # Carry every flat right to the outer corner. Stagger the end faces
    # by a hair so overlapping facets cannot fight at the inner bore.
    half = outer*math.tan(math.pi/n)
    for i in range(n):
        inset = .012*(i%2)
        part.box(f"{name}-{i}",(-half,inner,front+inset),(half,outer,back-inset),key,
                 rotation_origin=(0,0,0), rotation=(0,0,i*360/n))


def guided():
    root = timber("guided-roller",False)
    first,second = drums(root)
    carrier = root.joint("carrier",(8,12.65,16))
    roll = carrier.joint("roll",(0,0,0))
    # Keep the exposed spindle on one continuous texture, with its ends
    # buried in the wooden rollers. Each piece fits one 16-unit atlas tile.
    roll.box("rod",(-.44,-.44,-7.94),(.44,.44,7.94),"iron")
    for s in (-1,1):
        roll.box(f"journal-{s}",(-.42,-.42,11.86*s-4),(.42,.42,11.86*s+4),"iron")
        for d in (-1,1):
            z = 16+s*JOURNAL
            frame = root.joint(f"bracket-{s}-{d}",(8,12.65,z))
            x = d*5.40
            frame.box("post",(x-.73,-10.51,-.75),(x+.73,2.1,.75),"oak")
            frame.box("shoe",(x-.81,.58,-.81),(x+.81,1.35,.81),"iron")
            flat_beam(frame,"brace",(x,-3.28,0),(d*3.48,.21,0),.91,1.08,"boards")
            # Upper face is exactly tangent to the circular journal in the V.
            base = -(.87+.53)*math.hypot(1,SLOPE)
            flat_beam(frame,"rail",(0,base,0),(d*5.33,base+SLOPE*5.33,0),.88,1.25,"boards")
            wear = -(.87+.10)*math.hypot(1,SLOPE)
            flat_beam(frame,"wear",(0,wear,0),(d*5.33,wear+SLOPE*5.33,0),.20,1.3,"iron")
            frame.box("cap",(x-.84,1.71,-.86),(x+.84,2.25,.86),"boards")
            frame.box("bolt",(x-.24,.71,-.93),(x+.24,1.16,.93),"bronze")
        bearing = carrier.joint(f"guide-{s}",(0,0,s*JOURNAL))
        rolled_band(bearing,"bush",.42,.87,-.79,.79,"bronze")
        ballast = roll.joint(f"weight-{s}",(0,0,s*15.09))
        rolled_band(ballast,"stone",.52,1.24,-.56,.56,"stone")
        rolled_band(ballast,"band",1.20,1.36,-.48,.48,"iron")
        rolled_band(ballast,"nut",.38,.69,-.74,.74,"brass",8)
        ballast.box("mark",(-.16,.64,-.63),(.16,1.27,.63),"white")
        spool = roll.joint(f"spool-{s}",(0,0,s*8))
        rolled_band(spool,"tyre",.40,1.55,-3.10,3.10,"boards",16)
        for i in range(4):
            rib = spool.joint(f"strip-{i}",(0,0,0),(0,0,90*i))
            rib.box("seam",(-.20,1.5,-3.10),(.20,1.57,3.10),"oak" if i else "white")
        for d in (-1,1):
            rolled_band(spool,f"ring-{d}",.40,1.53,d*3.24-.17,d*3.24+.17,"bronze")
    clip = animate(root.shape,"Climb and settle","run",65,version=1,
                   on_activity_stopped="Stop",on_animation_end="Repeat")
    for f in range(65):
        # A low-speed cutoff releases the branch. Ordinary stalls use the
        # seated skid instead. Runtime joint angles follow the live shafts.
        # Its weight brings the two journals back down into the V together.
        lift = max(0,1-((f-32)/16)**2)
        yaw = SWING*lift
        height = JOURNAL*math.tan(math.radians(yaw))*SLOPE
        a = f*11.25
        b = (min(f,16)+max(0,f-48))*11.25
        coast = min(1,max(0,(f-16)/32))
        c = -2*b - 360*(2*coast-coast**2)
        for part,angle in ((first,a),(second,b),(roll,c)):
            clip.keyframe(f,part.parent,rotationZ=angle,rotShortestDistanceZ=True)
        clip.keyframe(f,carrier.parent,rotationY=yaw,offsetY=height)
    root.shape.add_animation(clip.build())
    return root.shape


def guided_skid(input_step, steps):
    """Pose the approved seated roller from measured or simulated shaft travel.

    TimberDrive sets the same four joints per frame in game. The sample
    clip is for inspecting motion without a running mechanical network.
    """
    shape = guided()
    shape.animations.clear()
    clip = animate(shape, "Slip in place", "retry", len(steps)+1, version=1,
                   on_activity_stopped="Stop", on_animation_end="Repeat")
    output = roll = 0.
    for frame, (step, speed) in enumerate([*steps, (0., 0.)]):
        clip.keyframe(frame, shape.ref("carrier"), rotationY=0., offsetY=0.)
        for pivot, angle in (("front", 15 + frame*input_step), ("rear", 20 + output),
                             ("carrier-roll", 55 + roll)):
            clip.keyframe(frame, shape.ref(pivot), rotationZ=angle, rotShortestDistanceZ=True)
        output += step
        roll += speed
    shape.add_animation(clip.build())
    return shape


def track(travel):
    """Two straight tangents joined by half circles, in the local belt plane."""
    s = travel%CIRCUIT
    if s < DISTANCE:
        return s,PULLEY,0
    s -= DISTANCE
    if s < math.pi*PULLEY:
        a = s/PULLEY
        return DISTANCE+PULLEY*math.sin(a),PULLEY*math.cos(a),-math.degrees(a)
    s -= math.pi*PULLEY
    if s < DISTANCE:
        return DISTANCE-s,-PULLEY,-180
    a = (s-DISTANCE)/PULLEY
    return -PULLEY*math.sin(a),-PULLEY*math.cos(a),-180-math.degrees(a)


def belt():
    root = timber("leather-belts",True)
    pulleys = []
    for z in (1.84,14.16):
        root.box(f"tie-{z}",(12,1.29,z-.96),(20,2.52,z+.96),"oak")
    for x,name in ((8,"front"),(24,"rear")):
        drive = root.joint(name,(x,8,8))
        pulleys.append(drive)
        drive.box("shaft",(-.80,-.80,-8),(.80,.80,8),"oak")
        hoop(drive,"hub",.96,1.79,-4.31,4.31,"oak",8)
        hoop(drive,"felloe",4.08,PULLEY,-3.39,3.39,"boards",20)
        for side in (-1,1):
            hoop(drive,f"boss-{side}",1.41,1.97,side*4.3-.49,side*4.3+.49,"bronze",8)
            hoop(drive,f"edge-{side}",4.21,PULLEY+.26,side*3.11-.39,side*3.11+.39,"iron",20)
        for i in range(6):
            arm = drive.joint(f"spoke-{i}",(0,0,0),(0,0,i*60))
            arm.box("wood",(-.57,1.39,-2.4),(.57,4.39,2.4),"boards")
            arm.box("peg",(-.30,4.46,-3.63),(.30,5.08,-3.30),"bronze" if i else "white")
    loop = root.joint("belt",(8,8,8))
    for y in (-PULLEY,PULLEY):
        loop.box(f"strap-{y}",(0,y-(.31 if y<0 else .03),-2.50),(DISTANCE,y+(.31 if y>0 else .03),2.50),"hide")
    for x,start in ((0,0),(DISTANCE,180)):
        for i in range(10):
            loop.box(f"wrap-{x}-{i}",(x-.85,PULLEY-.03,-2.5),(x+.85,PULLEY+.31,2.5),"hide",
                     rotation_origin=(x,0,0),rotation=(0,0,start+9+i*18))
    laces = []
    for i in range(2):
        lace = loop.joint(f"lace-{i}",(0,0,0))
        lace.box("patch",(-.57,-.01,-2.54),(.57,.40,2.54),"oak")
        for j in range(5):
            lace.box(f"stitch-{j}",(-.39,.38,j-.2-2),(.39,.51,j+.2-2),"bronze")
        laces.append(lace)
    clip = animate(root.shape,"Trade speed","run",65,version=1,on_activity_stopped="Stop",on_animation_end="Repeat")
    for f in range(65):
        t = f/64
        lead = math.sin(math.tau*t)/10
        for part,turns in ((pulleys[0],t+lead),(pulleys[1],t-lead)):
            clip.keyframe(f,part.parent,rotationZ=turns*720,rotShortestDistanceZ=True)
        for i,lace in enumerate(laces):
            progress = .12+i*.50-t
            x,y,a = track(CIRCUIT*progress)
            # Unwrap through the start of the straight run for linear pose sampling.
            a -= 360*math.floor(progress)
            clip.keyframe(f,lace.parent,offsetX=x,offsetY=y,rotationZ=a,rotShortestDistanceZ=True)
    root.shape.add_animation(clip.build())
    return root.shape


def build():
    pkg = ModelPackage("timber_drives")
    for shape in (guided(),belt()):
        pkg.shape(shape,"assets/gearwright/shapes/block/"+shape.id+".json")
    return finish(pkg)
