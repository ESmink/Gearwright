"""Approved flat-strike Worldspike with matching physical and painted detents."""
from dataclasses import replace
import json
import math
from pathlib import Path

from gearwright_graphics.model import Vec3
from graphics.models.parts.worldspike_gravity import Rig

GROUPS = json.loads((Path(__file__).resolve().parents[3] / "code/Cartography/worldspike-stones.json").read_text())
STOPS = [*GROUPS, "merchants", "ruins", "clay"]
TEXTURES = {name: "block/stone/rock/"+name+"1" for members in GROUPS.values() for name in members}
TEXTURES.update(red="block/leather/red", wood="block/wood/planks/generic")

def layout(count):
    for i in range(count):
        yield (math.pi * (1 - (i + .5) / count), .73, count)


def axle(rig):
    rig.shape.elements = [e for e in rig.shape.elements if not
                          e.name.startswith(("journal-0-0-", "axle-collar-0-0"))]
    rig.shape.elements = [replace(e, from_=Vec3(2.95, e.from_.y, e.from_.z)) if e.name == "arbor-0" else e
                          for e in rig.shape.elements]
    hub = rig.shape.ref("shaft-0")
    # End grain presents the game's 4 by 4 cross section right at the cell boundary.
    for name, y0, y1, z0, z1 in (("web", -1, 1, -2, 2), ("ridge", 1, 2, -1, 1),
                                ("toe", -2, -1, -1, 1)):
        rig.box("input-wood-" + name, (0, y0, z0), (2.95, y1, z1), "wood", parent=hub)
    for side in (-1, 1):
        y0, y1 = sorted((side * 2.38, side * 2.93))
        z0, z1 = sorted((side * 2.38, side * 2.93))
        rig.box(f"input-bearing-cap-{side}", (1.8, 24+y0, 21.07), (2.65, 24+y1, 26.93), "bronze")
        rig.box(f"input-bearing-side-{side}", (1.8, 21.62, 24+z0), (2.65, 26.38, 24+z1), "bronze")
    rig.box("input-bearing-foot", (1.8, 2.12, 22.7), (2.65, 21.07, 25.3))
    # Replace the old turquoise drive wheel with a keyed timber wheel and iron cogs.
    for i, element in enumerate(rig.shape.elements):
        if element.name.startswith("wheel-1-"):
            faces = type(element.faces)((side, replace(face, texture="#maple")
                                        if face.texture == "#temporal" else face)
                                       for side, face in element.faces.items())
            rig.shape.elements[i] = replace(element, faces=faces)


def strike_gear(rig, fitted):
    carriage = rig.shape.ref("striker")
    rig.shape.elements = [e for e in rig.shape.elements if e.name not in ("ram-sole", "ram-taper")]
    rig.box("strike-holder", (-3.1, 4.12, -2.1), (3.1, 6.9, 3.35),
            "iron", parent=carriage)
    # Two lips catch the edges. The lower face of the gear projects below both lips.
    for side in (-1, 1):
        x = side * 3.0
        rig.box(f"slide-cheek-{side}", (x-.26, 3.34, -2.05), (x+.26, 4.48, 2.52), "bronze", parent=carriage)
    if not fitted:
        return
    # The installed item is a stepped, perforated grid with two long bars in each direction.
    # The lower face of the two crossbars reaches the ground shoe at Y=3.
    gear = rig.pivot("strike-temporal-gear", (0, 3.56, .15), parent=carriage)
    for side in (-1,1):
        x = side
        rig.box(f"gear-lattice-rail-{side}", (x-.5,-.53,-3), (x+.5,.53,3),
                "temporal",parent=gear,glow=35,uv=(5,2,7,12))
        z = side
        rig.box(f"gear-lattice-cross-{side}", (-3,-.56,z-.5), (3,.56,z+.5),
                "temporal",parent=gear,glow=35,uv=(3,7,14,9))
        x = side*2
        for j,(lo,hi) in enumerate(((-2.5,-1.5),(-.5,.5),(1.5,2.5))):
            rig.box(f"gear-lattice-return-{side}-{j}",(x-.5,-.46,lo),(x+.5,.46,hi),
                    "temporal",parent=gear,glow=35,uv=(6,10,9,13))
        z = side*2
        rig.box(f"gear-lattice-key-{side}",(-.5,-.46,z-.5),(.5,.46,z+.5),
                "temporal",parent=gear,glow=35,uv=(5,13,6,14))


def inlay(box, slot, index, r, members):
    # The small medallions are assembled from actual rock faces. Merge adjacent
    # pixels of the same sector into courses so the flat inlay remains inexpensive.
    n,cell=11,.22
    for row in range(n):
        materials=[]
        for col in range(n):
            x,z=col-5,row-5
            theta=(math.atan2(z,x)+math.pi/2)%math.tau
            member=members[int(theta/math.tau*len(members))] if x*x+z*z<=27 else None
            materials.append(member)
        start=0
        for stop in range(1,n+1):
            if stop<n and materials[stop]==materials[start]:
                continue
            name=materials[start]
            if name:
                box(f"inlay-{index}-{row}-{start}",((start-5.5)*cell,.12,r+(row-5.5)*cell),
                        ((stop-5.5)*cell,.23,r+(row-4.5)*cell),name,parent=slot,
                        uv=(start,row,stop,row+1))
            start=stop


FAN_RADIUS = 9.2
FAN_HALF_DEPTH = 1.65
LEVER_DEPTH = FAN_HALF_DEPTH + 1.38


def outer_edge(i):
    pitch = FAN_RADIUS / 10.5
    x = (i - 10) * pitch
    return x - pitch/2, x + pitch/2, math.sqrt(FAN_RADIUS**2 - (abs(x) + pitch * .45)**2)


def instrument_face(rig, dial, lever, side):
    # The faces share a spindle. Their X and radial coordinates are identical;
    # only depth reverses, so both rings always frame the very same sample.
    suffix = "" if side == 1 else "-rear"
    face = rig.pivot("fan-cheek" + suffix, (0, side * FAN_HALF_DEPTH, 0), parent=dial)

    def box(name, a, b, material, *, parent, **kwargs):
        near, far = sorted((side * a[1], side * b[1]))
        return rig.box(name + suffix, (a[0], near, a[2]), (b[0], far, b[2]),
                       material, parent=parent, **kwargs)

    radius = FAN_RADIUS
    for i in range(21):
        left, right, top = outer_edge(i)
        box(f"fan-lining-{i}", (left,0,-.53), (right,.24,top-.12), "iron", parent=face)
    targets = STOPS
    slots = list(layout(len(targets)))
    for i, (name, (angle, fraction, count)) in enumerate(zip(targets, slots)):
        turn = math.degrees(angle)-90
        slot = rig.pivot(f"detent-{i}" + suffix, (0, side*.24, 0), (0,turn,0), parent=face)
        r = radius*fraction
        width = min(1.3, r*math.sin(math.pi/(2*count))*.85)
        box(f"sample-brass-{i}", (-width, 0, r-1.2), (width, .13, r+1.2), "brass", parent=slot)
        edge=rig.pivot(f"sector-{i}" + suffix,(0,side*.24,0),(0,turn-90/count,0),parent=face)
        box(f"sector-divider-{i}",(-.055,0,2.2),(.055,.08,radius-.45),"bronze",parent=edge)
        if name in GROUPS:
            inlay(box,slot,i,r,GROUPS[name])
        elif name == "merchants":
            box("wagon-canopy", (-width*.9, .32, r-.37), (width*.9, .65, r+.39), "maple", parent=slot)
            box("wagon-body", (-width*.6, .12, r-.3), (width*.6, .32, r+.3), "bronze", parent=slot)
        elif name == "clay":
            for j,(material,x,z) in enumerate((("bauxite",-.49,-.25),("slate",.47,-.25),("claystone",0,.35))):
                box(f"clay-nodule-{j}", (x-.43,.14,r+z-.32),(x+.43,.47,r+z+.32),material,parent=slot)
        else:
            for foot in (-1, 1):
                p = foot*width*.61
                box(f"ruin-pier-{foot}", (p-width*.18,.13,r-.32),(p+width*.18,.59,r+.16),"granite",parent=slot)
            box("ruin-lintel", (-width*.8,.59,r-.26),(width*.8,.76,r+.14),"granite",parent=slot)
        box(f"detent-pin-{i}", (-.07,.13,r+.6),(.07,.33,r+.86),"brass",parent=slot)

    sight = radius * slots[0][1]
    arm = rig.pivot("sight-arm" + suffix, (0,side*LEVER_DEPTH,0), parent=lever)
    box("lever-spine",(-.32,0,.1),(.32,.48,sight-1.35),"iron",parent=arm)
    for i in range(8):
        rotation = (0, i * 45, 0)
        box(f"sight-bezel-{i}",(-.77,0,sight+1.37),(.77,.46,sight+1.85),"bronze",
            rotation_origin=(0,0,sight),rotation=rotation,parent=arm)
        box(f"sight-lip-{i}",(-.76,.46,sight+1.48),(.76,.68,sight+1.82),"brass",
            rotation_origin=(0,0,sight),rotation=rotation,parent=arm)
    # After both arms clear the fixed rim, each bends in to the common socket.
    fork_start = radius + .18
    box("lever-shank",(-.28,.02,sight+1.73),(.28,.46,fork_start+.22),"iron",parent=arm)
    depth = LEVER_DEPTH + .24
    rise = 1.48
    bend = math.degrees(math.atan2(depth,rise))
    neck = rig.pivot("lever-bend" + suffix,(0,side*depth,fork_start),(side*bend,0,0),parent=lever)
    rig.box("lever-fork" + suffix,(-.30,-.25,-.14),(.30,.25,math.hypot(depth,rise)+.12),
            "iron",parent=neck)
    box("pivot-pin",(-.59,-.03,-.53),(.59,.64,.56),"bronze",parent=arm)


def instrument(rig, stop):
    rig.shape.elements = [e for e in rig.shape.elements if not
                          (e.name.startswith("register-") or e.name in ("station-foot", "station-post", "station-slope"))]
    # The single timber fan seats on the front ground tie. Its iron sole bridges
    # the flush service treads, so the mount bears on the tie along its length.
    dial = rig.pivot("fan-bed", (27,3.36,5.6), (-90,0,0))
    rig.box("selector-sole", (17.4,2.4,3.78), (36.6,2.76,7.42), "iron")
    for i in range(21):
        left, right, top = outer_edge(i)
        rig.box(f"fan-stave-{i}",(left,-FAN_HALF_DEPTH,-.6),(right,FAN_HALF_DEPTH,top),"oak",parent=dial)
    angle,_,_ = list(layout(len(STOPS)))[stop]
    lever = rig.pivot("selector-lever",(0,0,0),(0,math.degrees(angle)-90,0),parent=dial)
    rig.box("selector-through-spindle",(-.47,-LEVER_DEPTH-.05,-.47),(.47,LEVER_DEPTH+.05,.47),"iron",parent=lever)
    for side in (1,-1):
        instrument_face(rig, dial, lever, side)
    socket = FAN_RADIUS + .18 + 1.48
    rig.box("handle-ferrule",(-.42,-.43,socket-.28),(.42,.43,socket+.38),"brass",parent=lever)
    rig.box("oxblood-grip",(-.53,-.52,socket+.35),(.53,.52,socket+2.48),"red",parent=lever)


def build_shape(*, fitted=True, review=False):
    # At unit speed the native solver advances 5 radians per second. The
    # two-start lifting screw keeps the original stroke and one-hour wind.
    rig = Rig(input_rate=5, thread_starts=2, thread_steps=48)
    for name, location in TEXTURES.items():
        rig.shape.texture(name, "game:"+location, size=(32,32))
    rig.frame()
    rig.drive()
    rig.striker()
    axle(rig)
    strike_gear(rig, fitted)
    instrument(rig, 2 if fitted or review else 0)
    if review:
        rig.animate("charge-travel", [0, 50, 100])
        rig.animate("release", [0, 12, 20, 25, 30, 35, 50])
    elif fitted:
        rig.animate("wind-and-strike", list(range(301)))
        # Register both independently posed joints in the native skin.
        clip = rig.shape.animations[0]
        frames = []
        for key in clip.keyframes:
            poses = key.elements.copy()
            poses["selector-lever"] = {"rotationY": 0}
            poses["strike-temporal-gear"] = {"offsetY": 0}
            frames.append(replace(key,elements=poses))
        rig.shape.animations[0] = replace(clip,keyframes=tuple(frames))
    return rig.shape
