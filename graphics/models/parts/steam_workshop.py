"""Geometry shared by the approved steam models and their decision views."""

import math

from gearwright_graphics.model import Animation, Keyframe, Shape


FINISHES = ("copper", "ceramic-clad", "riveted-iron")
MATERIALS = {
    "brick": "clay/brick/fire3", "oak": "wood/debarked/oak",
    "iron": "metal/sheet-plain/iron2", "copper": "metal/sheet/copper1",
    "bronze": "metal/sheet/tinbronze1", "coal": "coal/charcoal", "ember": "coal/ember",
    "porcelain": "clay/flintporcelain/fired",
    "refractory": "clay/refractory/tier1/side", "fireclay": "clay/fireclay",
}


class Part:
    """Local coordinates and unique element names for repeatable machine modules."""

    def __init__(self, shape, parent=None):
        self.shape = shape
        self.parent = parent

    def name(self, label):
        return self.parent.name + "-" + label if self.parent else label

    def joint(self, label, origin, rotation=(0, 0, 0)):
        pivot = self.shape._element(self.name(label), origin, origin, pivot=True,
                                    parent=self.parent, rotation_origin=origin, rotation=rotation)
        return Part(self.shape, pivot)

    def box(self, label, start, end, material, **options):
        if material == "brick":
            options.setdefault("face_rotations", {"north": 90, "east": 90, "south": 90})
        return self.shape.box(self.name(label), start, end, parent=self.parent,
                              texture="#" + material, **options)

    def sleeve(self, label, center, axis, radius, length, material, *, thickness=.5,
               panels=range(8)):
        """Eight tangent plates around an open bore. Radius measures to a flat."""
        orient = {"x": (0, 90, 0), "y": (-90, 0, 0), "z": (0, 0, 0)}
        ring = self.joint(label, center, orient[axis])
        width = radius * math.tan(math.pi / 8)
        for i in panels:
            ring.box(str(i), (-width, radius-thickness, -length/2),
                     (width, radius, length/2), material,
                     rotation_origin=(0, 0, 0), rotation=(0, 0, i*45))

    def beam(self, label, start, end, width, depth, material):
        dx, dy, dz = (b - a for a, b in zip(start, end))
        length = math.dist(start, end)
        yaw = math.degrees(math.atan2(dx, dz))
        pitch = -math.degrees(math.atan2(dy, math.hypot(dx, dz)))
        joint = self.joint(label, start, (pitch, yaw, 0))
        joint.box("bar", (-width/2, -depth/2, 0), (width/2, depth/2, length), material)
        return joint, length

    def rim(self, label, x, z, y0, y1, radius, wall, material):
        for side, x0, x1, z0, z1 in (
            ("front", -radius, radius, -radius, -radius+wall),
            ("back", -radius, radius, radius-wall, radius),
            ("left", -radius, -radius+wall, -radius+wall, radius-wall),
            ("right", radius-wall, radius, -radius+wall, radius-wall),
        ):
            self.box(label+"-"+side, (x+x0, y0, z+z0), (x+x1, y1, z+z1), material)


def new_model(name):
    shape = Shape(name)
    for material, source in MATERIALS.items():
        shape.texture(material, "game:block/" + source)
    return Part(shape)


def end_cover(part, label, center, axis, radius, material, holes=()):
    angles = {"x": (0, 90, 0), "y": (-90, 0, 0), "z": (0, 0, 0)}
    cover = part.joint(label, center, angles[axis])
    for i, (lo, hi, width) in enumerate(((-1, -.7, .50), (-.7, -.4, .82),
                                          (-.4, .4, 1), (.4, .7, .82), (.7, 1, .50))):
        low, high = lo*radius, hi*radius
        stops = sorted({low, high, *(y+d for x,y,r in holes for d in (-r,r) if low < y+d < high)})
        for j, (bottom, top) in enumerate(zip(stops, stops[1:])):
            left, right = -width*radius, width*radius
            openings = sorted((x-r,x+r) for x,y,r in holes if abs((bottom+top)/2-y) < r)
            for k, (edge, far) in enumerate([*openings, (right, right)]):
                if left < min(edge,right):
                    cover.box(f"{i}-{j}-{k}", (left,bottom,-.32), (min(edge,right),top,.32), material)
                left = max(left, far)


def outside_faces(part, nx, nz):
    w, d = nx*16, nz*16
    for side, count, pos, yaw in (
        ("north", nx, (0,0,0), 0), ("east", nz, (w,0,0), -90),
        ("south", nx, (w,0,d), 180), ("west", nz, (0,0,d), 90),
    ):
        yield side, count, part.joint(side, pos, (0,yaw,0))


def panel(part, name, width, y0, y1, thickness, material, opening=None):
    if opening is None:
        part.box(name, (0,y0,0), (width,y1,thickness), material)
        return
    left, bottom, right, top = opening
    for suffix, x0, low, x1, high in (
        ("left",0,y0,left,y1), ("right",right,y0,width,y1),
        ("sill",left,y0,right,bottom), ("lintel",left,top,right,y1),
    ):
        if x1 > x0 and high > low:
            part.box(name+"-"+suffix, (x0,low,0), (x1,high,thickness), material)


def fire_floor(root, nx, nz, cutaway, covered):
    base = root.joint("merged-firebox", (0,0,0))
    for x in range(nx):
        for z in range(nz):
            tile = base.joint(f"grate-{x}-{z}", (x*16,0,z*16))
            tile.box("hearth", (0,0,0), (16,1.5,16), "brick")
            for rib in range(6):
                x0 = 1.25+2.5*rib
                tile.box(f"firebar-{rib}", (x0,3.5,.7), (x0+1.15,4.5,15.3), "iron")
            if (x,z) not in covered:
                tile.rim("idle-grate-rim", 8,8,14.6,16,8,.8,"iron")
                for rib in range(5):
                    cx = 2+rib*3
                    tile.box(f"cold-grate-{rib}", (cx,14.8,.9), (cx+.65,15.6,15.1), "iron")
                continue
            tile.box("fuel-bed", (.65,4.5,.7), (15.35,5.3,15.3), "ember", glow=28)
            for i, (cx,cz) in enumerate(((3,5),(8,9),(12,4),(4,12))):
                tile.box(f"coal-{i}", (cx,5.28,cz), (cx+2.2,6.15,cz+2), "coal")
    for side, count, wall in outside_faces(base, nx, nz):
        if cutaway and side in ("north", "east"):
            continue
        width = count*16
        # One access door per assembled furnace. Shared block faces have no masonry.
        for i in range(count):
            bay = wall.joint(f"bay-{i}", (i*16,0,0))
            hatch = side == "north" and i == 0
            feed = side == "east" and i == 0
            hole = (3.75,3.5,12.25,11.5) if hatch else (4.35,4.35,11.65,11.65) if feed else None
            panel(bay, "brickwork", 16, 1.5, 15, 1.25, "brick", hole)
            if hatch:
                bay.box("door", (3.65,3.4,-.06), (12.35,11.6,.6), "iron")
                for y in (5.1, 10):
                    bay.box(f"hinge-{y}", (3.35,y,-.23), (5.9,y+.5,0), "bronze")
                bay.box("latch", (10.7,7.2,-.26), (13,8,0), "bronze")
                for cx in (6,7.6,9.2):
                    bay.box(f"draft-slot-{cx}", (cx,4.7,-.12), (cx+.8,5.25,-.06), "ember", glow=24)
            elif feed:
                for label, x0, y0, x1, y1 in (
                    ("left",3.7,3.7,4.35,12.3), ("right",11.65,3.7,12.3,12.3),
                    ("bottom",4.35,3.7,11.65,4.35), ("top",4.35,11.65,11.65,12.3),
                ):
                    bay.box("fuel-mouth-"+label, (x0,y0,0), (x1,y1,1.35), "iron")
        wall.box("continuous-sill", (0,14.6,0), (width,16,4), "iron")


def boiler_port(bay, mode):
    # Face center and clear 4-unit bore match the project's copper pipe.
    bay.sleeve("port-"+mode, (8,8,.6), "z", 2.95, 1.2, "bronze" if mode=="water" else "copper")
    bay.sleeve("neck", (8,8,2), "z", 2.25, 2.5, "copper", thickness=.45)
    if mode == "water":
        bay.box("check-hinge", (6.5,9.8,.05), (9.5,10.35,.55), "bronze")
    else:
        bay.box("gauge-stem", (7.6,10.1,.05), (8.4,12.1,.75), "bronze")
        bay.sleeve("gauge-bezel", (8,13,.25), "z", 1.7, .8, "bronze")
        end_cover(bay, "gauge-face", (8,13,.23), "z", 1.45, "porcelain")
        bay.beam("gauge-needle", (8,12.8,-.13), (8.7,13.8,-.13), .22, .15, "iron")


def kettle_outline(width, depth, inset, corner):
    """Clockwise horizontal outline of the common vessel, with four cropped corners."""
    return [(inset+corner,inset), (width-inset-corner,inset),
            (width-inset,inset+corner), (width-inset,depth-inset-corner),
            (width-inset-corner,depth-inset), (inset+corner,depth-inset),
            (inset,depth-inset-corner), (inset,inset+corner)]


def kettle_band(root, label, width, depth, y0, y1, inset0, inset1, material, cutaway):
    # Narrow rings turn a common rectangular belly into a shouldered copper kettle.
    # One band wraps the perimeter regardless of how many blocks form the vessel.
    bottom = kettle_outline(width, depth, inset0, 3)
    top = kettle_outline(width, depth, inset1, 3)
    for i, (start, end) in enumerate(zip(bottom, bottom[1:]+bottom[:1])):
        if cutaway and i in (0,1,2,7):
            continue
        a, b = top[i], top[(i+1)%8]
        dx, dz = end[0]-start[0], end[1]-start[1]
        length = math.hypot(dx,dz)
        yaw = math.degrees(math.atan2(-dz,dx))
        joint = root.joint(f"{label}-{i}", ((start[0]+end[0])/2,y0,(start[1]+end[1])/2), (0,yaw,0))
        shift_x = (a[0]+b[0]-start[0]-end[0])/2
        shift_z = (a[1]+b[1]-start[1]-end[1])/2
        offset = (dx*shift_z-dz*shift_x)/length
        joint.beam("plate", (0,0,0), (0,y1-y0,offset), (length+math.dist(a,b))/2, .5, material)


def jacket(root, nx, nz, levels, cutaway, material, ports):
    width, depth, top = 16*nx, 16*nz, 16+16*levels
    plate = "iron" if material == "riveted-iron" else "copper"
    outer = "fireclay" if material == "ceramic-clad" else plate
    for label, y0, y1, inset0, inset1, metal in (
        ("heel",16,18,2.5,.9,"iron"), ("foot-seam",18,19,.9,.6,"bronze"),
        ("shoulder",top-4,top-2,.6,1.5,outer), ("crown",top-2,top-.7,1.5,3.2,outer),
        ("rim",top-.7,top-.3,3.2,3.4,"bronze"),
    ):
        kettle_band(root,label,width,depth,y0,y1,inset0,inset1,metal,cutaway)
    for side, count, wall in outside_faces(root, nx, nz):
        if cutaway and side in ("north","east"):
            continue
        for i in range(count):
            left = 3.6 if i == 0 else 0
            right = 12.4 if i == count-1 else 16
            # Local sheet edges meet at the block seams. The jacket has no internal partitions.
            for level in range(levels):
                bay = wall.joint(f"sheet-{i}-{level}", (i*16+left,16+level*16,.6))
                bottom = 3 if level == 0 else 0
                upper = 12 if level == levels-1 else 16
                mode = ports.get((side,i,level))
                hole = (5.6-left,5.6,10.4-left,10.4) if mode else None
                panel(bay,"pressure-shell",right-left,bottom,upper,.45,plate,hole)
                if material == "ceramic-clad":
                    # Individual insulating slabs are held to the copper shell by iron rails.
                    cladding = bay.joint("lagging", (.12,0,-.43))
                    clearance = (hole[0]-.3,hole[1]-.2,hole[2]+.3,hole[3]+.2) if hole else None
                    panel(cladding, "fired-slab", right-left-.24,bottom+.15,upper-.15,.43,"refractory",clearance)
                    for y in (bottom+.25,upper-.55):
                        cladding.box(f"rail-{y}", (0,y,-.15), (right-left-.24,y+.32,0), "iron")
                elif material == "riveted-iron":
                    for cx in (1,right-left-1):
                        bay.box(f"stay-bar-{cx}", (cx-.5,bottom,-.45), (cx+.5,upper,0), "iron")
                        for cy in (4.2,7.9,11.3):
                            bay.box(f"stay-bolt-{cx}-{cy}", (cx-.33,cy,-.62), (cx+.33,cy+.66,-.45), "bronze")
                if mode:
                    # Keep pipe sockets centered on a block face even at a bevel.
                    fitting = bay.joint("fitting", (-left,0,-.6))
                    boiler_port(fitting, mode)
                if i > 0:
                    bay.box("lap-seam", (0,bottom,-.16), (.55,upper,0), plate)
                    for cy in (4.4,10.7):
                        bay.box(f"rivet-{cy}", (.03,cy,-.31), (.5,cy+.5,-.16), "bronze")
    # Close just the four corner flats of the belly.
    points = kettle_outline(width,depth,.6,3)
    for i in (1,3,5,7):
        if cutaway and i in (1,7):
            continue
        start, end = points[i], points[(i+1)%8]
        root.beam(f"bevel-{i}", (start[0],(top+15)/2,start[1]),
                  (end[0],(top+15)/2,end[1]), .50, top-23, outer)
    for y in (19.7, top-4.5):
        kettle_band(root,f"hoop-{y}",width,depth,y,y+.65,.34,.34,"iron",cutaway)
    if levels == 2:
        kettle_band(root,"course-joint",width,depth,31.5,32.35,.30,.30,"iron",cutaway)
    # In the open state, lift the front lid sections and expose the vertical flues.
    for x in range(nx):
        for z in range(nz):
            tile = root.joint(f"water-jacket-{x}-{z}", (16*x,0,16*z))
            for edge, y, inset, kind in (("bottom",16.15,2.6,"iron"), ("tubeplate",top-2.1,1.6,plate),
                                         ("lid",top-.53,3.5,outer)):
                if edge != "bottom" and cutaway and (z == 0 or x == nx-1):
                    continue
                x0, x1 = (inset if x == 0 else 0), (16-inset if x == nx-1 else 16)
                z0, z1 = (inset if z == 0 else 0), (16-inset if z == nz-1 else 16)
                if edge == "lid" and (x,z) != (0,nz-1):
                    tile.box("closed-roof", (x0,y,z0), (x1,y+.32,z1), kind)
                    continue
                # Four sheets around the flue, leaving the passage open on both ends.
                for j,(left,front,right,back) in enumerate((
                    (x0,z0,x1,6.3), (x0,9.7,x1,z1), (x0,6.3,6.3,9.7), (9.7,6.3,x1,9.7)
                )):
                    tile.box(f"{edge}-{j}", (left,y,front), (right,y+.32,back), kind)
            tile.sleeve("heat-flue", (8,(14+top)/2,8), "y", 1.95, top-18, "iron", thickness=.35)
    # Individual hot gas passages enter a common hood with one outlet for the whole bank.
    root.sleeve("shared-chimney", (8,top-.38,depth-8), "y", 2.2, 1.7, "iron")
    root.sleeve("chimney-lip", (8,top+.4,depth-8), "y", 2.45, .55, "bronze")
    if not cutaway:
        cx, cz = (16 if nx > 1 else 6), (16 if nz > 1 else 5)
        radius = 3.1 if nx*nz > 1 else 1.6
        end_cover(root,"inspection-cover",(cx,top-.15,cz),"y",radius,"iron")
        root.box("cover-bail", (cx-radius*.7,top+.14,cz-.4), (cx+radius*.7,top+.65,cz+.4), "bronze")


def heater():
    root = new_model("greenhouse-heater")
    for x in (2.8, 12.2):
        root.box(f"foot-{x}", (x-1,0,4.6), (x+1,1.4,11.4), "iron")
        root.box(f"leg-{x}", (x-.7,1.4,7), (x+.7,4,9), "iron")
    for y in (3.8, 12.8):
        root.box(f"manifold-{y}", (2,y-.7,7.1), (14,y+.7,8.9), "copper")
    for i in range(6):
        x = 2.8 + i*2.05
        for z in (5.8, 10.2):
            root.box(f"tube-{i}-{z}", (x-.55,4,z-.55), (x+.55,13,z+.55), "copper")
        for y in (3.8, 12.8):
            root.box(f"return-{i}-{y}", (x-.7,y-.7,5.25), (x+.7,y+.7,10.75), "copper")
        for y in (5.5, 8, 10.5):
            root.box(f"fin-{i}-{y}", (x-.8,y,4.9), (x+.8,y+.45,11.1), "iron")
    root.beam("steam-neck", (13,8,8), (15.8,8,8), 1.4, 1.4, "copper")
    root.beam("valve-body", (13.4,3.8,8), (13.4,13.5,8), 1.4, 1.4, "bronze")
    root.sleeve("inlet", (15.4,8,8), "x", 2.25, 1.2, "copper")
    root.box("valve-stem", (13,13.5,7.6), (13.8,15,8.4), "iron")
    root.box("tap-key", (11.8,15,7.5), (15,15.6,8.5), "bronze")
    return root.shape


def pot_station_feet(root):
    for x in (2, 12):
        for z in (2, 12):
            root.box(f"foot-{x}-{z}", (x,0,z), (x+2,2.2,z+2), "iron")


def pot_station():
    root = new_model("pot-station")
    pot_station_feet(root)
    root.box("brick-plinth", (1,2,1), (15,7.6,15), "brick")
    root.rim("steam-jacket", 8, 8, 7.6, 10.4, 6.6, 1, "copper")
    root.box("jacket-floor", (1.4,7.4,1.4), (14.6,7.95,14.6), "copper")
    root.box("hotplate", (1.4,10.4,1.4), (14.6,11.2,14.6), "iron")
    for x in (3.4, 11.5):
        root.box(f"pot-stop-{x}", (x,11.2,5), (x+1,11.8,11), "bronze")
    root.beam("inlet-neck", (13.4,8,8), (16,8,8), 1.6, 1.6, "copper")
    root.sleeve("inlet", (15.4,8,8), "x", 2.25, 1.2, "copper")
    root.beam("valve-stem", (8,8.8,1.7), (8,8.8,.2), .85, .85, "iron")
    root.box("valve-key", (6.4,8.4,0), (9.6,9.2,.5), "bronze")
    return root.shape


def cylinder(part, flywheel, cutaway):
    for x in (2, 12):
        part.box(f"runner-{x}", (x-.7,0,1), (x+2.7,2.3,30.7), "oak")
        for z in (8, 26):
            part.box(f"stool-{x}-{z}", (x-.3,2.3,z-2), (x+2.3,7.4,z+2), "oak")
            part.sleeve(f"bearing-{x}-{z}", (x+1,8,z), "x", 1.7, 2.6, "bronze", thickness=.75)
            part.box(f"bearing-sole-{x}-{z}", (x-.3,6.05,z-1.35), (x+2.3,6.47,z+1.35), "iron")
    for z in (3.5, 28.8):
        part.box(f"tie-{z}", (2,1,z-.8), (14,2.3,z+.8), "oak")
    from graphics.models.parts.boiler_service import union
    part.beam("inlet-branch", (8,8,30.1), (13.6,8,30.1), 1.4, 1.4, "copper")
    part.beam("valve-box", (13.6,8,30.1), (13.6,8,25), 1.4, 1.4, "copper")
    union(part)
    part.box("steam-face", (10.8,6.4,23.9), (12.2,9.6,27.7), "bronze")
    part.box("chest-inlet", (12.2,7.1,24.9), (13.6,8.7,25.9), "copper")
    part.box("exhaust-neck", (11.9,8.7,25.3), (12.8,11.3,26.7), "copper")
    part.sleeve("exhaust-mouth", (12.35,11.2,26), "y", .8, .8, "copper", thickness=.25)

    crank = part.joint("crank", (8,8,8))
    for side, lower, upper in (("left",-8,-2.5), ("right",2.5,8)):
        crank.box(side+"-shaft", (lower,-.85,-.85), (upper,.85,.85), "iron")
        x = -2.5 if side == "left" else 1.85
        crank.box(side+"-web", (x,-1.1,-.9), (x+.65,3.2,.9), "iron")
    crank.box("journal", (-1.85,2.05,-.55), (1.85,3.15,.55), "bronze")
    if flywheel:
        crank.sleeve("flywheel-rim", (7,0,0), "x", 5.9, 1.4, "iron", thickness=1)
        for i in range(4):
            crank.box(f"flywheel-spoke-{i}", (6.5,-5.45,-.35), (7.5,5.45,.35),
                      "oak", rotation_origin=(7,0,0), rotation=(i*45,0,0))
        crank.sleeve("hub", (7,0,0), "x", 1.5, 1.65, "bronze", thickness=.7)

    body = part.joint("cylinder", (8,8,26))
    for side, lo, hi in (("left",-6,-2.6), ("right",2.6,6)):
        body.box(side+"-trunnion", (lo,-.75,-.75), (hi,.75,.75), "bronze")
    body.sleeve("barrel", (0,0,-4.45), "z", 2.75, 11.1, "iron",
                panels=range(1,6) if cutaway else range(8))
    end_cover(body, "head", (0,0,1.1), "z", 2.75, "bronze")
    for z in (-9.7, .7):
        body.sleeve(f"gland-{z}", (0,0,z), "z", 2.95, .8, "bronze",
                    panels=range(1,6) if cutaway else range(8))
    body.box("port-shoe", (2.45,-1.05,-1.7), (2.82,1.05,1.1), "bronze")
    piston = body.joint("piston", (0,0,0))
    piston.sleeve("big-end", (0,0,0), "x", 1.25, 1.55, "bronze", thickness=.5)
    piston.box("rod", (-.45,-.45,.9), (.45,.45,12), "iron")
    end_cover(piston, "piston-head", (0,0,12), "z", 2.15, "bronze")
    return crank.parent.name, body.parent.name, piston.parent.name


def engine(state, *, end_wheel=True):
    twin = state == "twin-cylinder"
    root = new_model(state)
    count = 2 if twin else 1
    targets = []
    for i in range(count):
        part = root.joint(f"unit-{i+1}", (16*i,0,0))
        targets.append(cylinder(part, end_wheel and i == count-1, state == "cylinder-cutaway"))
    frames = []
    for frame in range(61):
        poses = {}
        for i, (crank, body, piston) in enumerate(targets):
            phase = frame*6 + i*90
            angle = math.radians(phase)
            dy, dz = 2.6*math.cos(angle), 18 - 2.6*math.sin(angle)
            poses[crank] = {"rotationX": phase, "rotShortestDistanceX": False}
            poses[body] = {"rotationX": math.degrees(math.atan2(dy, dz))}
            poses[piston] = {"offsetZ": -math.hypot(dy, dz)}
        frames.append(Keyframe(frame, poses))
    root.shape.add_animation(Animation("Crank revolution", "run", 61, tuple(frames), 1, "Stop", "Repeat"))
    return root.shape
