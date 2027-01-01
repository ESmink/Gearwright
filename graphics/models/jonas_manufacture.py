"""Approved comparator, powered from the side with a pendulum brake beneath the bed."""
import math
from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape, animate
from graphics.models.parts.steam_workshop import Part, end_cover


COMPARATOR = "a-clockmakers-comparator"
CYCLE_END = 96
DISC_RADIUS = 1.68
DISC_RATIO = .9 / DISC_RADIUS
TYRE_WIDTH = .25
TEXTURES = {
    "oak": "block/wood/debarked/oak", "walnut": "block/wood/planks/walnut1",
    "iron": "block/metal/sheet-plain/iron2", "brass": "block/metal/sheet/brass1",
    "bronze": "block/metal/sheet/tinbronze1", "copper": "block/metal/sheet/copper1",
    "patina": "block/metal/tarnished/copper", "enamel": "block/clay/flintporcelain/fired",
    "slate": "block/stone/polishedrock/slate", "jewel": "block/stone/gem/olivine",
}


def brace(root, name, start, end, width, depth, material):
    # Separate the axes so the photoshoot and the engine rotate the stay identically.
    dx, dy, dz = (b-a for a, b in zip(start, end))
    yaw = math.degrees(math.atan2(dx, dz))
    pitch = -math.degrees(math.atan2(dy, math.hypot(dx, dz)))
    mount = root.joint(name, start, (0, yaw, 0))
    slope = mount.joint("slope", (0, 0, 0), (pitch, 0, 0))
    slope.box("bar", (-width/2, -depth/2, 0), (width/2, depth/2, math.dist(start, end)), material)


def wheel(hub, radius, count, material, phase):
    """Local Z is the spindle. Hardwood or bronze teeth run against iron."""
    hub.sleeve("rim", (0, 0, 0), "z", radius-.30, .85, material, thickness=.55)
    for i in range(3):
        hub.box(f"spoke-{i}", (-.27, -radius+.47, -.29), (.27, radius-.47, .29), material,
                rotation_origin=(0, 0, 0), rotation=(0, 0, i*60))
    for i in range(count):
        hub.box(f"tooth-{i}", (-.32, radius-.34, -.44), (.32, radius+.28, .44), material,
                rotation_origin=(0, 0, 0), rotation=(0, 0, phase+i*360/count))
    hub.sleeve("boss", (0, 0, 0), "z", .84, 1.08, material, thickness=.42)


def pattern(root, center, gearbox, *, holder=True, inserted=True):
    # A reusable punched template sits between two guides, with an exposed thumb tab.
    plate = root.joint("pattern-holder", center, (-17, 0, 0))
    if holder:
        plate.box("bed", (-3.15, -.22, -.2), (3.15, .12, 3.75), "iron")
    if inserted:
        plate.box("blank", (-2.67, .12, -.46), (2.67, .32, 3.55), "brass")
    if holder:
        for x in (-2.9, 2.64):
            plate.box(f"lip-{x}", (x, .10, .05), (x+.26, .48, 3.7), "bronze")
    if not inserted:
        return
    plate.box("tab", (-.85, .13, -1.02), (.85, .35, -.4), "brass")
    for i in range(5):
        z = (1.0, 2.0, 1.0, 2.0, 1.0)[i] if gearbox else 1.6+math.sin(i*1.35)*.6
        x = -1.95+i*.88
        plate.box(f"register-{i}", (x, .321, z), (x+.4, .35, z+.44), "iron")


def pickup(root, center):
    core = root.joint("rift-pickup", center)
    core.box("heel", (-1.24, -.7, -1.02), (1.24, .12, 1.02), "iron")
    core.box("porcelain-core", (-.55, .1, -.55), (.55, 3.31, .55), "enamel")
    for i in range(5):
        core.sleeve(f"winding-{i}", (0, .51+.48*i, 0), "y", .99, .27, "copper", thickness=.44)
    core.box("contact", (-.72, 3.30, -.72), (.72, 3.63, .72), "brass")
    core.box("phase-jewel", (-.45, 3.63, -.45), (.45, 4.12, .45), "jewel", glow=18)


def scale_face(root, center, radius, hands):
    face = root.joint("phase-scale", center)
    # The arc is graduated in two directions about a single zero line.
    for i in range(-8, 9):
        angle = i*7.5
        # Adjacent wedge-shaped sectors overlap at the inner edge. Stagger the
        # faces and seat the porcelain in the brass, leaving a solid brass back.
        relief = .03 * (i % 2)
        for label, lo, hi, front, back, mat in (
            ("brass-rim", .70, 1.05, -.40, .35, "brass"),
            ("porcelain-tile", .74, .99, -.46, -.34, "enamel")):
            w = hi*radius*math.tan(math.radians(3.75))
            face.box(f"{label}-{i}", (-w, lo*radius, front+relief), (w, hi*radius, back+relief), mat,
                     rotation_origin=(0, 0, 0), rotation=(0, 0, angle))
        face.box(f"tick-{i}", (-.065, radius*(.78 if i%2==0 else .86), -.49),
                 (.065, radius*.96, -.41), "iron",
                 rotation_origin=(0, 0, 0), rotation=(0, 0, angle))
    for sign in (-1, 1):
        brace(face, f"scale-brace-{sign}", (0, 0, .12), (sign*radius*.75, radius*.47, .12), .38, .36, "brass")
    for name, material, depth, fraction in (("reference", "brass", -.63, .98),
                                             ("work", "iron", -.91, .86)):
        hand = face.joint(name, (0, 0, depth))
        hand.box("blade", (-.13, -.67, -.085), (.13, fraction*radius, .085), material)
        hand.box("flag", (-.25, fraction*radius-.71, -.12), (.25, fraction*radius-.19, .10),
                 "jewel" if name=="reference" else material, glow=18 if name=="reference" else 0)
        hands.append(hand)
    face.sleeve("bearing", (0, 0, -.26), "z", .73, 1.65, "bronze", thickness=.45)
    face.box("pin", (-.23, -.23, -1.13), (.23, .23, .95), "iron")


def pendulum_brake(root, exposed):
    # This loose brake carrier can turn about the drum axis. Bearing friction
    # raises its bob until gravity balances the reaction torque.
    brake = root.joint("reaction-frame", (27.55, 15.20, 8))
    for label, radius, wall, mat in (("lining", 1.99, .17, "oak"), ("band", 2.19, .20, "bronze")):
        brake.sleeve(label, (0, 0, 0), "x", radius, 1.36, mat, thickness=wall)
    brake.box("clamp-screw", (-.41, 1.98, -.58), (.41, 2.72, .59), "iron")
    brake.box("adjuster", (-.75, 2.63, -.18), (.75, 2.93, .18), "brass")
    brake.box("lug", (.15, -2.35, -.53), (1.36, -1.84, .53), "bronze")
    brake.box("link", (.86, -7.37, -.28), (1.27, -2.19, .28), "iron")
    brake.box("offset-yoke", (-4.65, -7.37, -.37), (1.30, -6.94, .37), "iron")
    brake.box("hanger", (-4.60, -12.64, -.32), (-4.04, -7.17, .32), "bronze")
    for i, (y, r, mat) in enumerate(((-9.45, 1.75, "bronze"), (-10.37, 2.26, "iron"),
                                     (-11.29, 2.26, "iron"), (-12.21, 1.91, "bronze"))):
        brake.sleeve(f"weight-{i}", (-4.32, y, 0), "y", r, .88, mat, thickness=r-.31)
    brake.box("keeper", (-4.87, -12.91, -.56), (-3.76, -12.55, .56), "iron")
    if not exposed:
        # A low stop keeps a released bob from hitting the back stretcher.
        root.box("stop-foot", (19.92, 1.60, 10.39), (25.96, 2.84, 11.46), "walnut")
        root.box("stop-pad", (20.36, 2.84, 10.40), (25.52, 4.12, 11.18), "oak")
    return brake


def gear(part, name, x, teeth, pitch, phase):
    ring=part.joint(name,(0,0,x))
    r=teeth*pitch
    metal="bronze" if teeth==16 else "iron"
    root=r-(1.42 if teeth==8 else 1.08)*pitch
    for i in range(teeth):
        angle=i*360/teeth+phase
        w=root*math.tan(math.pi/teeth)
        for label, half, lo, hi, depth in (
            ("rim",w,root-.35,root,.39),
            ("tooth",pitch*1.12,root-.03,r+.65*pitch,.42)):
            ring.box(f"{label}-{i}",(-half,lo,-depth),(half,hi,depth),metal,
                     rotation_origin=(0,0,0),rotation=(0,0,angle))
    for j in range(3):
        ring.box(f"spoke-{j}",(-.19,-root+.17,-.26),(.19,root-.17,.26),metal,
                 rotation_origin=(0,0,0),rotation=(0,0,phase+60*j))
    ring.sleeve("boss",(0,0,0),"z",.74,1.04,"brass",thickness=.39)
    ring.box("index",(-.17,.54,-.54),(.17,root-.08,-.24),"enamel",
             rotation_origin=(0,0,0),rotation=(0,0,phase))


def input_rig(root, gearbox):
    def shaft(name,y,z,a,b):
        axis=root.joint(name,(0,y,z),(0,90,0)).joint("rotor",(0,0,0))
        axis.box("shaft",(-.31,-.31,a),(.31,.31,b),"iron")
        for i,x in enumerate((2.08,7.26)):
            axis.sleeve(f"lock-{i}",(0,0,x),"z",.60,.30,"bronze",thickness=.27)
        return axis
    for x in (2.65,7.82):
        for z,tip in ((4.86,7.26),(11.25,8.74)):
            root.box(f"cheek-{x}-{z}",(x-.36,7.31,z-.32),(x+.36,14.61,z+.32),"iron")
            brace(root,f"stay-{x}-{z}",(x,14.34,z),(x,15.2,tip),.54,.56,"bronze")
    lower=shaft("gear-axis-0",8,8,1,8.18)
    upper=shaft("gear-axis-1",15.2,8,1.85,9.14)
    lower.box("socket",(-.92,-.92,.01),(.92,.92,1.69),"oak")
    lower.sleeve("hoop",(0,0,.83),"z",1.33,.44,"iron",thickness=.44)
    lower.box("witness",(-.17,.92,.01),(.17,.99,1.64),"enamel")
    mid=shaft("compound",11.6,9.5,1.88,8.62)
    theta=math.degrees(math.atan2(1.5,3.6))
    gear(lower,"pinion",4.35,8,.1625,theta)
    gear(mid,"wheel",4.35,16,.1625,theta+11.25)
    gear(mid,"pinion",6.06,8,.1625,-theta)
    gear(upper,"wheel",6.06,16,.1625,-theta+11.25)
    for x in (2.65,7.82):
        root.sleeve(f"middle-bush-{x}",(x,11.6,9.5),"x",.84,.72,"bronze",thickness=.37)
        root.box(f"bearing-tab-{x}",(x-.29,11.37,10.25),(x+.29,11.87,11.15),"bronze")
    for z,end in ((.75,8.56),(10.44,15.15)):
        root.box(f"top-infill-{z}",(7.3,10.36,z),(8.84,11.6,end),"walnut")
    for index,y in enumerate((8,15.2)):
        for x in (2.65,7.82):
            root.sleeve(f"bush-{index}-{x}",(x,y,8),"x",.94,.72,"bronze",thickness=.45)
    for x in (2.65,7.82):
        root.box(f"bearing-seat-{x}",(x-.66,6.62,3.54),(x+.66,7.33,12.66),"oak")
    upper.sleeve("live-plate",(0,0,9.08),"z",1.75,.65,"bronze",thickness=1.29)
    upper.sleeve("pilot",(0,0,9.29),"z",.51,.59,"bronze",thickness=.09)
    upper.sleeve("lining",(0,0,9.535),"z",1.58,.26,"oak",thickness=.95)
    upper.box("line",(-.14,1.75,8.82),(.14,1.82,9.39),"enamel")
    # Axially sliding driven plate. Positive local Z points along the bench.
    output=root.joint("output",(0,15.2,8),(0,90,0))
    clutch=output.joint("clutch",(0,0,0))
    clutch.sleeve("plate",(0,0,11.0),"z",1.72,.60,"iron",thickness=1.28)
    clutch.sleeve("sleeve",(0,0,11.83),"z",.77,1.06,"bronze",thickness=.35)
    clutch.sleeve("shoulder",(0,0,12.3),"z",1.0,.22,"iron",thickness=.56)
    clutch.box("line",(-.14,1.72,10.72),(.14,1.79,11.26),"enamel")
    quill=output.joint("quill",(0,0,0))
    key_end = 15.05-DISC_RADIUS-TYRE_WIDTH/2 if gearbox else 13.24
    quill.box("key",(-.29,-.29,9.24),(.29,.29,key_end),"iron")
    quill.sleeve("coupler",(0,0,12.88),"z",.63,.69,"bronze",thickness=.34)
    root.sleeve("steady",(12.87,15.2,8),"x",1.03,.62,"bronze",thickness=.32)
    root.box("steady-seat",(12.59,13.2,7.42),(13.16,14.23,8.58),"iron")
    root.box("guide",(9.38,12.4,5.97),(12.47,12.80,6.64),"iron")
    fork=root.joint("selector",(0,0,0))
    fork.box("foot",(11.36,12.80,5.88),(12.11,13.22,6.70),"brass")
    fork.box("upright",(11.48,13.19,6.06),(11.98,15.41,6.54),"bronze")
    fork.box("crossbar",(11.48,13.45,6.46),(11.98,13.83,9.14),"bronze")
    for z in (6.84,8.87):
        fork.box(f"fork-{z}",(11.30,13.79,z),(12.19,15.54,z+.29),"bronze")
    fork.box("flag",(11.42,15.34,6.02),(12.06,16.91,6.57),"brass")
    return quill


def comparator(root, gearbox, exposed, empty=False):
    # Split the tabletop around the left gear well and leave the trestles open.
    for x in (2, 27.8):
        root.box(f"sole-{x}", (x-.72, 0, .95), (x+2.55, .9, 15.05), "walnut")
        for z in (2.15, 11.9):
            root.box(f"leg-{x}-{z}", (x, .83, z), (x+1.85, 10.36, z+1.95), "oak")
            root.box(f"shoe-{x}-{z}", (x-.11, .83, z-.12), (x+1.96, 1.64, z+2.07), "iron")
    for z in (2.36, 12.02):
        root.box(f"apron-{z}", (1.0, 8.53, z), (30.98, 10.45, z+1.53), "walnut")
    root.box("stretcher", (2.55, 2.3, 10.94), (30, 3.45, 12.1), "oak")
    # Shallow drawers keep the punched masters below the vise and clear of the gear well.
    root.box("pattern-chest", (8.20, 4.80, 2.56), (18.88, 9.40, 11.84), "walnut")
    root.box("chest-bottom", (7.98, 4.48, 2.28), (19.09, 4.96, 12.13), "oak")
    for y in (5.03, 7.07):
        root.box(f"drawer-{y}", (8.48, y, 2.28), (18.60, y+1.79, 2.60), "walnut")
        for x in (12.36, 14.56):
            root.box(f"pull-post-{x}-{y}", (x, y+.60, 1.84), (x+.26, y+.91, 2.29), "brass")
        root.box(f"pull-{y}", (12.35, y+.59, 1.60), (14.84, y+.91, 1.94), "brass")
    # The brake link swings through a slot in the top, with a clear path past the ways.
    for tag, x0, x1, z0, z1 in (("bed", 8.84, 28.09, .75, 15.15), ("end", 29.14, 31.6, .75, 15.15),
                                ("slot-front", 28.09, 29.14, .75, 4.64), ("slot-back", 28.09, 29.14, 8.70, 15.15),
                                ("nose", .4, 7.3, .75, 3.7),
                                ("back", .4, 7.3, 12.3, 15.15)):
        root.box("top-"+tag, (x0, 10.36, z0), (x1, 11.6, z1), "walnut")
    for x in (10.45, 26.1):
        root.box(f"standard-{x}", (x-.72, 11.6, 12.2), (x+.72, 18.0, 14.55), "walnut")
        brace(root, f"dial-stay-{x}", (x, 17.6, 13.40), (18.2, 19.1, 13.40), .83, 1.12, "oak")
    hands, drives = [], []
    scale_face(root, (18.2, 17.45, 13.10), 8.05, hands)
    root.box("movement-case", (16.88, 16.9, 13.28), (19.55, 20.60, 14.65), "brass")
    brace(root, "reference-conduit", (26.1, 14.9, 13.4), (19.4, 18.65, 14.14), .33, .35, "copper")
    pickup(root, (26.22, 12.3, 13.30))
    pattern(root, (21, 12.22, 1.85), gearbox, inserted=not empty)
    quill = input_rig(root, gearbox)
    for z in (5.83, 9.18):
        root.box(f"way-{z}", (9.17, 11.6, z), (27.70, 12.40, z+1.00), "iron")
    root.box("fixture-foot", (12.52, 12.39, 5.57), (22.65, 13.2, 10.52), "bronze")
    # Sliding jaws grip the long sides of each pattern fixture. The input and
    # output couplings remain accessible at the ends. One shaft has opposite threads.
    jaw_z = (1.07 if gearbox else 1.51) + (1.05 if empty else 0)
    for name, side in (("front", -1), ("back", 1)):
        jaw = root.joint(name+"-jaw", (17.55, 13.17, 8+side*(jaw_z+.26)))
        jaw.box("slide", (-2.05, 0, -.26), (2.05, 1.71, .26), "bronze")
        jaw.box("pad", (-1.71, 1.44, -.28), (1.71, 1.98, .28), "iron")
    screw = root.joint("vise-screw", (17.55, 13.52, 8))
    screw.box("stem", (-.18, -.18, -4.21), (.18, .18, 3.17), "iron")
    screw.box("lever", (-1.27, -.14, -4.31), (1.27, .14, -3.97), "brass")
    root.sleeve("screw-nut", (17.55, 13.52, 5.57), "z", .50, .59, "iron", thickness=.28)
    if gearbox:
        root.box("fixture-sole", (16.71, 13.18, 6.5), (18.33, 14.30, 9.5), "iron")
        # Two friction discs turn the drive through a right angle to the native gear pins.
        for station, x in (("input", 15.05), ("output", 20.25)):
            disc = root.joint(station+"-disc", (x, 14.13, 8))
            end_cover(disc, "plate", (0, -.15, 0), "y", 1.82, "bronze")
            disc.box("pin", (-.17, 0, -.17), (.17, .95, .17), "iron")
            drives.append((disc, "Y", DISC_RATIO))
        # Both tyres roll outside the mounted part. The
        # octagonal tread measures .83 to the flat and .90 to the corner.
        quill.sleeve("tyre", (0, 0, 15.05-DISC_RADIUS), "z", .83, TYRE_WIDTH, "iron", thickness=.58)
    else:
        root.box("fixture-sole", (13.45, 13.18, 6.44), (21.63, 14.16, 9.41), "iron")
    # The rotating drum and its independently suspended brake share a spindle.
    root.box("tailstock", (24.91, 12.38, 6.77), (26.87, 14.68, 9.23), "walnut")
    root.sleeve("tailstock-bearing", (25.89, 15.20, 8), "x", 1.10, 2.0, "bronze", thickness=.55)
    tail = root.joint("brake-shaft", (26.25, 15.20, 8), (0, 90, 0)).joint("rotor", (0, 0, 0))
    if gearbox:
        tail.sleeve("tyre", (0, 0, 20.25+DISC_RADIUS-26.25), "z", .83, TYRE_WIDTH, "iron", thickness=.58)
    start = 20.25+DISC_RADIUS+TYRE_WIDTH/2 if gearbox else 21.29
    tail.sleeve("driving-dog", (0, 0, (start+24)/2-26.25), "z", .65, 24-start, "bronze", thickness=.60)
    tail.box("spindle", (-.4, -.4, -3.48), (.4, .4, 3.35), "iron")
    wheel(tail, 2.13, 0, "iron", 0)
    tail.sleeve("drum", (0, 0, 1.14), "z", 1.82, 1.78, "iron", thickness=.6)
    drives.append((tail, "Z", 1 if gearbox else -1))
    pendulum_brake(root, exposed)
    return drives, hands, (17.55, 14.30 if gearbox else 14.16, 8), (0, 90, 0)




def ramp(frame, start, end):
    t = max(0, min(1, (frame-start)/(end-start)))
    return t*t*(3-2*t)


def spindle_turns(frame, gearbox=False):
    """The working plate is coupled only while the jaws are closed."""
    return (18 if gearbox else 12)*max(0,min(74,frame-12))/(96*4)


def reaction_angle(frame, gearbox):
    torque = ramp(frame, 19, 40)*(1-ramp(frame, 72, 86))
    overshoot = ramp(frame, 29, 38)*(1-ramp(frame, 38, 51))
    return (23 if gearbox else 14)*torque+3.0*overshoot


def model(state):
    shape = Shape(COMPARATOR+"-"+state)
    for key, path in TEXTURES.items():
        shape.texture(key, "game:"+path)
    root = Part(shape)
    gearbox = state=="gearbox"
    drives, hands, center, rotate = comparator(root, gearbox, state=="uncovered", empty=state=="empty")
    motion = animate(shape, "Clamp, run up, prove, release", "prove", CYCLE_END+1, version=1,
                     on_animation_end="Hold", on_activity_stopped="Stop")
    for frame in range(CYCLE_END+1):
        cycle = 0 if state=="empty" else frame
        closed = ramp(cycle, 1, 12)*(1-ramp(cycle, 86, 95))
        turns = spindle_turns(cycle, gearbox)
        angle = (18 if gearbox else 12)*360*frame/96
        travel = -1.035*ramp(cycle,6,12)*(1-ramp(cycle,86,92))
        motion.keyframe(frame,shape.ref("gear-axis-0-rotor"),rotationZ=angle)
        motion.keyframe(frame,shape.ref("compound-rotor"),rotationZ=-angle/2)
        motion.keyframe(frame,shape.ref("gear-axis-1-rotor"),rotationZ=angle/4)
        motion.keyframe(frame,shape.ref("output-clutch"),rotationZ=360*turns,offsetZ=travel)
        motion.keyframe(frame,shape.ref("output-quill"),rotationZ=360*turns)
        motion.keyframe(frame,shape.ref("selector"),offsetX=travel)
        torque = reaction_angle(cycle, gearbox)
        swinging = ramp(cycle, 13, 27)*(1-ramp(cycle, 74, 86))
        ref = swinging*33*math.sin(math.tau*turns)
        work = ref + swinging*(1-ramp(frame, 31, 57))*33*math.cos(math.tau*turns)
        motion.keyframe(frame, hands[0].parent, rotationZ=ref)
        motion.keyframe(frame, hands[1].parent, rotationZ=work)
        motion.keyframe(frame, shape.ref("reaction-frame"), rotationX=torque)
        opening = 0 if state=="empty" else 1.05*(1-closed)
        motion.keyframe(frame, shape.ref("front-jaw"), offsetZ=-opening)
        motion.keyframe(frame, shape.ref("back-jaw"), offsetZ=opening)
        motion.keyframe(frame, shape.ref("vise-screw"), rotationZ=360*closed)
        for drive, axis, ratio in drives:
            motion.keyframe(frame, drive.parent, **{"rotation"+axis: -360*turns*ratio,
                                                   "rotShortestDistance"+axis: True})
    shape.add_animation(motion.build())
    return shape, center, rotate


def build():
    package = ModelPackage("jonas_manufacture")
    for state in ("empty", "oscillator", "gearbox"):
        shape, _, _ = model(state)
        package.shape(shape, f"assets/gearwright/shapes/block/jonas/comparator-{state}.json")
    for state in ("oscillator", "gearbox"):
        shape = Shape("pattern-"+state)
        for key in ("brass","iron","bronze"):
            shape.texture(key, "game:"+TEXTURES[key])
        pattern(Part(shape), (8,7.5,6.6), state=="gearbox", holder=False)
        package.shape(shape, f"assets/gearwright/shapes/item/jonas-pattern-{state}.json")
    return finish_workshop(package)
