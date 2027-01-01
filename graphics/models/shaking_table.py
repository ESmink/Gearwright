"""Approved stepped shaking table with its crusher apron and chute saddle."""

from copy import copy
from dataclasses import dataclass, replace
from math import cos, radians, sin, tan

from graphics.models.parts.workshop_finish import finish as finish_workshop
from gearwright_graphics.model import ModelPackage, Shape, Vec3, animate
from graphics.models.parts.steam_workshop import Part


MATERIALS = {
    "timber": "wood/debarked/oak", "boards": "wood/planks/oak1",
    "iron": "metal/sheet/iron4", "bronze": "metal/sheet/tinbronze1",
    "copper": "metal/sheet/copper1", "masonry": "stone/cobblestone/granite1",
    "wetwood": "wood/planks/aged1", "sand": "stone/gravel/granite",
    "heavy": "stone/gravel/slate", "water": "liquid/waterportion",
}
THROW = .72


@dataclass(frozen=True)
class Deck:
    x: float
    height: float
    length: float
    pitch: float
    ribs: int
    crossfall: float = 0

    def underside(self, x, z=2):
        return (self.height - (x-self.x)*tan(radians(self.pitch))
                - (z-2)*tan(radians(self.crossfall)) - .72/cos(radians(self.pitch)))


UPPER = Deck(3, 13.05, 15.1, 4, 5)
LOWER = Deck(12.6, 10.22, 12.9, 4, 8, crossfall=4)
OPTIONS = {
    "b-stepped-double-deck": ("B   Stepped double deck", 32, (UPPER, LOWER)),
}


def bench(root, length, guides):
    """The cross ties carry both guide rails and transfer the stroke into the feet."""
    stations = (2.15, length/2, length-2.15)
    for i, x in enumerate(stations):
        for side, z in (("near", 2.2), ("far", 13.8)):
            post = root.joint(f"trestle-{i}-{side}", (x, 0, z))
            post.box("foot", (-1.4, 0, -1.22), (1.4, .6, 1.22), "timber")
            post.box("leg", (-.99, .6, -.93), (.99, 5.0, .93), "timber")
            post.box("shoe", (-1.05, .65, -.99), (1.05, 1.16, .99), "iron")
        root.box(f"tie-{i}", (x-1.0, 4.9, 1.02), (x+1.0, 5.65, 14.98), "boards")
    for i, z in enumerate((2.2, 13.8)):
        root.box(f"bench-rail-{i}", (.7, 3.1, z-.62), (length-.7, 4.9, z+.62), "timber")
        root.beam(f"inlet-knee-{i}", (2.3, 1.3, z), (6.3, 3.6, z), .75, .85, "boards")
        root.beam(f"outlet-knee-{i}", (length-2.3, 1.3, z), (length-6.3, 3.6, z), .75, .85, "boards")
        for x in stations:
            root.box(f"peg-{i}-{x}", (x-.18, 3.8, z-1), (x+.18, 4.17, z+1), "timber")
    for i, z in enumerate(guides):
        end = catch_start(length)-.03
        root.box(f"slide-bed-{i}", (2, 5.65, z-.61), (end, 6.12, z+.61), "timber")
        root.box(f"wear-strip-{i}", (2, 6.12, z-.52), (end, 6.32, z+.52), "bronze")


def power_train(root, carriage):
    # A rear shaft drives the wheel on the aisle side. The crankpin runs in a
    # vertical slot, leaving only the horizontal component at the deck shoes.
    root.box("bearing-cross-tie", (6.85, 4.9, 3.45), (9.15, 5.65, 14.3), "timber")
    root.box("bearing-tie-seat", (6.85, 4.45, 2.45), (9.15, 4.9, 3.95), "boards")
    for label, z in (("near", 5.75), ("far", 10.2)):
        root.box(label+"-bearing-stool", (6.95, 5.65, z-.8), (9.05, 6.93, z+.8), "boards")
        root.sleeve(label+"-shaft-bush", (8, 8, z), "z", 1.10, 1.55, "bronze", thickness=.33)
    crank = root.joint("crank", (8, 8, 0))
    crank.box("axle", (-.54, -.54, 2.45), (.54, .54, 16), "iron")
    for i, z in enumerate((4.80, 11.15)):
        crank.sleeve(f"keeper-{i}", (0, 0, z), "z", 1.0, .30, "iron", thickness=.45)
    crank.box("drive-tenon", (-.76, -.76, 14.3), (.76, .76, 16), "timber")
    crank.sleeve("wheel-band", (0, 0, 2.25), "z", 2.82, .72, "iron", thickness=.32)
    crank.sleeve("wheel-felloe", (0, 0, 2.25), "z", 2.53, .69, "boards", thickness=.42)
    for i in range(3):
        crank.box(f"spoke-{i}", (-.27, -2.26, 1.96), (.27, 2.26, 2.53), "timber",
                  rotation_origin=(0, 0, 2.25), rotation=(0, 0, i*60))
    crank.box("keyed-hub", (-.8, -.83, 1.69), (.8, 1.16, 2.7), "iron")
    crank.box("pin", (-.21, THROW-.21, .44), (.21, THROW+.21, 1.69), "bronze")
    # A square bronze shoe swivels on the round journal and slides between cheeks.
    shoe = carriage.joint("pin-shoe", (8, 8, 0))
    shoe.box("slider", (-.34, -.34, .68), (.34, .34, 1.41), "bronze")
    for label, x in (("left", 7.22), ("right", 8.35)):
        carriage.box("yoke-"+label, (x, 6.54, .63), (x+.43, 9.46, 1.46), "iron")
    for i, y in enumerate((6.17, 9.46)):
        carriage.box(f"slot-end-{i}", (7.22, y, .63), (8.78, y+.37, 1.46), "iron")
    carriage.box("drawbar", (8.78, 7.64, .68), (13.5, 8.36, 1.41), "timber")
    carriage.box("drawbar-heel", (12.55, 6.77, .68), (13.5, 8.36, 4.03), "iron")
    return crank, shoe


def feed(root):
    # The west end is open to the elevated crusher ramp. The same shoe sits
    # immediately beneath the 8 x 8 mouth of a vertical vanilla chute.
    intake = root.joint("feed-shoe", (.05, 15.80, 2.0), (0, 0, -6.5))
    intake.box("sole", (0, -.44, 0), (12.45, 0, 12), "boards")
    for i, z in enumerate((0, 11.52)):
        intake.box(f"cheek-{i}", (0, 0, z), (12.45, 1.13, z+.48), "boards")
        intake.box(f"lip-{i}", (0, 1.13, z-.05), (12.45, 1.36, z+.53), "copper")
    intake.box("wear-apron", (10.6, .014, .48), (12.5, .19, 11.52), "copper")
    for i, (x, z, w, d, h) in enumerate(((4.7, 3.6, 2.5, 1.1, .24), (5.4, 4.5, 2.9, 1.2, .35),
                                           (6.5, 5.6, 1.2, .70, .17), (7.0, 7.9, 1.3, .7, .22))):
        intake.box(f"crushed-feed-{i}", (x, 0, z), (x+w, h, z+d), "sand", uv=(3, 5, 10, 12))
    for i, z in enumerate((1.16, 14.05)):
        root.box(f"inlet-upright-{i}", (.95, 5.65, z), (1.95, 15.47, z+.78), "timber")
        root.box(f"inlet-cleat-{i}", (1.10, 14.8, z-.35), (4.6, 15.14, z+1.12), "iron")
        center = 1.32 if i == 0 else 14.74
        root.beam(f"inlet-kneebrace-{i}", (1.57, 10, center), (8.8, 14.35, center), .62, .76, "timber")
        intake.box(f"edge-bearer-{i}", (.44, -.85, z-2.47), (10.65, -.42, z-1.33), "timber")


def chute_seat(root):
    # Two copper angles bridge the cheek boards, supporting the vanilla tube
    # under its side walls while its six-unit bore stays open over the shoe.
    for i, (z0, z1, rail) in enumerate(((2.05, 4.85, 3.72), (11.15, 13.95, 12))):
        root.box(f"chute-seat-{i}", (3.84, 15.65, z0), (12.16, 16, z1), "copper")
        root.box(f"chute-keeper-{i}", (3.84, 16, rail), (12.16, 16.47, rail+.28), "bronze")


def crusher_apron(root):
    # A short liner bridges the setback of the game's timber discharge ramp.
    root.box("apron-seat", (-.78, 16, 2.15), (.02, 16.10, 13.85), "copper")
    apron = root.joint("apron-fold", (0, 16.09, 2.15), (0, 0, -16))
    apron.box("liner", (0, -.10, 0), (1.75, 0, 11.70), "copper")


def water_header(root, double):
    # The rear water union and the axle occupy different grid faces.
    head = 15.65
    root.sleeve("water-union", (24, 8, 15.42), "z", 1.48, 1.16, "bronze", thickness=.44)
    root.box("water-inlet", (23.45, 7.45, 14.35), (24.55, 8.55, 15.74), "copper")
    root.box("water-riser", (23.53, 8.53, 14.45), (24.47, head+.39, 15.39), "copper")
    root.box("header", (12.65, head-.37, 14.48), (24, head+.37, 15.36), "copper")
    for i, x in enumerate((13.1, 16.15) if double else (13.1, 18.5, 23.2)):
        root.box(f"pour-lip-{i}", (x-.54, head-.27, 12.6), (x+.54, head+.24, 14.49), "copper")
        root.box(f"pour-{i}", (x-.27, 13.12-(x-3)*tan(radians(4 if double else 6)), 12.63),
                 (x+.27, head-.26, 12.98), "water", render_pass=1)
    root.box("pipe-foot", (22.85, 4.88, 14.28), (25.12, 7.47, 15.36), "timber")
    root.box("pipe-saddle", (23.1, 7.42, 14.29), (24.9, 7.84, 15.52), "iron")


def wash_deck(carriage, deck, label, final):
    bed = carriage.joint(label, (deck.x, deck.height, 2), (deck.crossfall, 0, -deck.pitch))
    # Each board uses a fresh length of grain, including on the three-block bed.
    count = max(1, int(deck.length//12)+1)
    for section in range(count):
        lo, hi = section*deck.length/count, (section+1)*deck.length/count
        bed.box(f"lining-{section}", (lo, -.72, 0), (hi, 0, 10.48 if final else 12), "wetwood")
    for side, z in (("near", -.13), ("far", 11.68)):
        if final and side == "far":
            z = 10.48
            # The lowered edge spills crosswash into a separate side launder.
            bed.box("waste-weir", (0, -.96, z), (deck.length, .04, z+.33), "timber")
            bed.box("launder-invert", (.1, -.85, z+.33), (deck.length+.7, -.60, z+1.55), "copper")
            bed.box("launder-curb", (.1, -.60, z+1.31), (deck.length+.7, .16, z+1.55), "boards")
            bed.box("launder-flow", (.15, -.59, z+.34), (deck.length+.67, -.41, z+1.3),
                    "water", faces=("up",))
            continue
        bed.box(side+"-rail", (0, -.98, z), (deck.length, .68, z+.46), "timber")
        for i, x in enumerate((1.5, deck.length*.52, deck.length-1.5)):
            bed.box(f"{side}-strap-{i}", (x, -.99, z-.06), (x+.44, .73, z+.51), "iron")
    # Longitudinal tapered riffles open a fan of clear wash at the tail.
    spacing = (9.51 if final else 10.55)/deck.ribs
    for i in range(deck.ribs):
        z = .64+i*spacing
        end = deck.length-(.8+i*.058*deck.length)
        bed.box(f"riffle-{i}", (.35, 0, z), (end, .43, z+.33), "boards")
        # The wetted fan broadens towards the waste side. Short deposits lie
        # against the riffle shoulders and stop where the channel opens out.
        wet_start = deck.length*(.24-.021*i)
        wet_end = deck.length-(deck.ribs-i)*.47
        bed.box(f"wash-{i}", (wet_start, .011, z+.34), (wet_end, .083, z+spacing-.14),
                "water", faces=("up",), uv=(1, i, 15, i+2))
        sediment = max(wet_start+.4, end-deck.length*(.19+.012*(i%3)))
        bed.box(f"heavy-grains-{i}", (sediment, .037, z+.34), (end-.15, .18, z+.63), "heavy")
    bed.box("wet-tail", (deck.length-1.35, .09, 6.15), (deck.length+.02, .13, 10.45 if final else 11.62),
            "water", faces=("up",), uv=(1, 4, 6, 13))
    if final:
        bed.box("outlet-divider", (deck.length-4.6, 0, 5.68), (deck.length+.32, .72, 6.04), "copper")
    else:
        bed.box("overflow-lip", (deck.length-.65, -.78, .34), (deck.length+.50, -.58, 11.63), "copper")


def spill(carriage, deck, below):
    # The water falls vertically at the lip. On B, the first fall lands on
    # the moving recovery deck. The last fall on both tables enters the waste box.
    lip = deck.length + (.06 if below is None else .53)
    x = deck.x + lip*cos(radians(deck.pitch))
    top = deck.height - lip*sin(radians(deck.pitch)) + .10
    bottom = 6.73 if below is None else below.underside(x)+.82
    streams = ((13.14, .45),) if below is None else ((3.05, .76), (4.14, .62), (5.16, .88))
    if below is None:
        x += .56
        top -= 1.35
    for i, (z, width) in enumerate(streams):
        carriage.box(f"spill-{deck.x}-{i}", (x-.17, bottom, z), (x+.03, top, z+width),
                     "water", uv=(4, 2, 7, 12), render_pass=1)


def catch_start(length):
    return length-9.0


def collection(root, length):
    start = catch_start(length)
    for i, z in enumerate((2.25, 8.0, 13.75)):
        root.box(f"catch-shelf-{i}", (start, 4.92, z-.55), (length-.5, 5.65, z+.55), "timber")
    # The table tail overlaps two fixed, open pockets throughout the stroke.
    for label, z0, z1, fill in (("concentrate", .65, 7.81, "heavy"), ("settling", 7.9, 15.35, "water")):
        pocket = root.joint(label, (start, 5.65, z0))
        w, d = length-.42-start, z1-z0
        pocket.box("bottom", (0, 0, 0), (w, .36, d), "boards")
        for side, z in (("front", 0), ("back", d-.43)):
            pocket.box(side, (0, .36, z), (w, 2.0, z+.43), "boards")
        for side, x in (("left", 0), ("right", w-.4)):
            pocket.box(side, (x, .36, .43), (x+.4, 2.0, d-.43), "boards")
        pocket.box("bed", (.41, .36, .44), (w-.41, 1.04, d-.44), fill)
        for i, x in enumerate((.50, w-1.0)):
            pocket.box(f"corner-strap-{i}", (x, .08, -.07), (x+.4, 2.04, .09), "iron")
        if label == "concentrate":
            for i, (x, z, size) in enumerate(((.35, .42, .48), (.52, .69, .31), (.63, .55, .52), (.77, .39, .33))):
                pocket.box(f"mineral-{i}", (w*x, 1.04, d*z), (w*x+size, 1.20, d*z+size*.65), "copper")
            for i, x in enumerate((w*.4, w*.63)):
                pocket.box(f"pull-stud-{i}", (x-.13, .98, -.53), (x+.13, 1.28, 0), "bronze")
            pocket.box("pull", (w*.4-.13, .96, -.66), (w*.63+.13, 1.31, -.49), "iron")


def table(option, state):
    title, length, decks = OPTIONS[option]
    root = Part(Shape(option))
    for key, source in MATERIALS.items():
        root.shape.texture(key, "game:block/" + source)
    guides = (3.75, 12.1)
    bench(root, length, guides)
    carriage = root.joint("carriage", (0, 0, 0))
    crank, shoe = power_train(root, carriage)
    if len(decks) == 2:
        # Carry the upper lip around the lower bed so it can wash the full width.
        carriage.box("upper-tray-cross-tie", (15.25, 6.77, .92), (16.45, 7.24, 15.1), "timber")
    for i, z in enumerate(guides):
        last = decks[-1].x+decks[-1].length-4.8
        carriage.box(f"runner-{i}", (3.8, 6.32, z-.46), (last+.7, 6.78, z+.46), "timber")
        for j, deck in enumerate(decks):
            stations = (deck.x+1.7, last if j == len(decks)-1 else deck.x+deck.length-2.3)
            for k, x in enumerate(stations):
                # Outside uprights carry the high tray above the lower wash.
                if j == 0 and len(decks) == 2 and x > LOWER.x:
                    edge = 1.37 if i == 0 else 14.65
                    top = deck.underside(x)
                    carriage.box(f"upper-upright-{i}", (x-.45, 7.24, edge-.36), (x+.45, top, edge+.36), "boards")
                    carriage.box(f"upper-cap-{i}", (x-.47, top-.46, min(edge,z)-.36),
                                 (x+.47, top+.055, max(edge,z)+.36), "timber")
                else:
                    carriage.box(f"seat-{i}-{j}-{k}", (x-.48, 6.78, z-.44),
                                 (x+.48, deck.underside(x,z)+.055, z+.44), "boards")
    if state != "drive":
        for i, deck in enumerate(decks):
            wash_deck(carriage, deck, f"deck-{i+1}", i == len(decks)-1)
            spill(carriage, deck, decks[i+1] if i+1 < len(decks) else None)
        feed(root)
        if state == "hopper-chute":
            chute_seat(root)
        water_header(root, len(decks) == 2)
        collection(root, length)
    if state == "crusher":
        root.box("crusher-plinth", (-16, 0, 0), (0, 16, 16), "masonry")
        crusher_apron(root)

    motion = animate(root.shape, title.strip()+" wash stroke", "wash", 33, version=1,
                     on_activity_stopped="Stop", on_animation_end="Repeat")
    for frame in range(33):
        angle = frame*360/32
        motion.keyframe(frame, crank.parent, rotationZ=angle, rotShortestDistanceZ=True)
        motion.keyframe(frame, carriage.parent, offsetX=-THROW*sin(radians(angle)))
        motion.keyframe(frame, shoe.parent, offsetY=THROW*cos(radians(angle)))
    root.shape.add_animation(motion.build())
    return root.shape


def attachment(name):
    root = Part(Shape(name))
    for key in ("copper", "bronze"):
        root.shape.texture(key, "game:block/" + MATERIALS[key])
    (chute_seat if name == "chute-seat" else crusher_apron)(root)
    return root.shape


def mirror_across_bench(shape):
    """Reflect the installed deck across its width, keeping both footprint cells fixed."""
    mirrored = copy(shape)
    mirrored.elements = []
    depths = {None: 16}
    for part in shape.elements:
        # A child's coordinates are relative to its parent's minimum corner.
        span = depths[part.parent]
        depths[part.name] = part.to.z - part.from_.z
        start = replace(part.from_, z=span-part.to.z)
        end = replace(part.to, z=span-part.from_.z)
        pivot = part.rotation_origin
        if pivot is not None:
            pivot = replace(pivot, z=span-pivot.z)
        rot = part.rotation
        opposite = {"north": "south", "south": "north"}
        faces = {opposite.get(side, side): face for side, face in part.faces.items()}
        mirrored.elements.append(replace(part, from_=start, to=end, rotation_origin=pivot,
                                         rotation=Vec3(-rot.x, -rot.y, rot.z), faces=faces))
    # The wash stroke uses only rotation around Z and translation in X and Y.
    # These three animated components are invariant under reflection in Z.
    return mirrored


def build():
    package = ModelPackage("shaking_table")
    for mode in ("wet", "dry"):
        shape = table("b-stepped-double-deck", "assembly")
        if mode == "dry":
            shape.elements = [part for part in shape.elements if not liquid_or_ore(part.name)]
        package.shape(shape, f"assets/gearwright/shapes/block/shaking-table-{mode}.json")
        package.shape(mirror_across_bench(shape), f"assets/gearwright/shapes/block/shaking-table-{mode}-mirrored.json")
    for name in ("crusher-apron", "chute-seat"):
        package.shape(attachment(name), f"assets/gearwright/shapes/block/shaking-table-{name}.json")
    return finish_workshop(package)


def liquid_or_ore(name):
    if name.startswith("pour-"):
        return not name.startswith("pour-lip-")
    return name in ("settling-bed", "concentrate-bed") or any(tag in name for tag in
        ("-wash-", "-wet-tail", "-heavy-grains-", "-spill-", "-launder-flow", "crushed-feed-", "concentrate-mineral-"))
