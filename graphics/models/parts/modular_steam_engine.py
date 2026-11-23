"""Approved B counterweighted crank webs and independently fitted oscillating cylinders."""

from dataclasses import dataclass
import math

from gearwright_graphics.model import Animation, Keyframe
from graphics.models.parts.steam_consumers import chamber, hole, panel, path
from graphics.models.parts.steam_workshop import end_cover, new_model


@dataclass(frozen=True)
class Cylinder:
    throw: float = 2.6
    bore_radius: float = 2.05
    finish: str = "bronze"


STROKES = {"short": 1.8, "standard": 2.6, "long": 3.4}
BORES = {"narrow": 1.55, "standard": 2.05, "wide": 2.65}
FINISHES = ("bronze", "iron", "ceramic")
FIRST_PORT_Z, SECOND_PORT_Z = 23.5, 27.72
VENT = (13.45, 12.65, 20.55)


def bed(part, cylinder_end):
    start = 16 if cylinder_end else 0
    for x in (1.1, 12.4):
        part.box(f"runner-{start}-{x}", (x, 0, start+.35), (x+2.5, 1.4, start+15.65), "oak")
    for z in (start+2.0, start+13.0):
        part.box(f"tie-{z}", (3.6,.42,z), (12.4,1.3,z+1.0), "oak")


def pedestal(part, label, x, z, *, bearing=True):
    part.box(label+"-sole", (x-1.24,1.4,z-2.0), (x+1.24,2.0,z+2.0), "iron")
    part.box(label+"-stool", (x-.91,2.0,z-1.37), (x+.91,6.60,z+1.37), "oak")
    part.box(label+"-cap-seat", (x-1.0,6.60,z-1.48), (x+1.0,6.85,z+1.48), "iron")
    if bearing:
        part.sleeve(label+"-bush", (x,8,z), "x", 1.54, 1.84, "bronze", thickness=.34)
        for dz in (-1.77, 1.34):
            part.box(f"{label}-keeper-{dz}", (x-.76,6.30,z+dz), (x+.76,7.42,z+dz+.43), "iron")


def crankshaft(part, engine, phase, *, mounted=True):
    if mounted:
        bed(part, False)
        for x in (2.15, 13.85):
            pedestal(part, f"bearing-{x}", x, 8)
    mount = part.joint("shaft-mount", (8,8,8), (phase,0,0))
    crank = mount.joint("crank", (0,0,0))
    if engine is None:
        crank.box("through-shaft", (-8,-.79,-.79), (8,.79,.79), "iron")
        return crank

    radius = engine.throw
    crank.box("left-shaft", (-8,-.79,-.79), (-3.08,.79,.79), "iron")
    crank.box("right-shaft", (3.08,-.79,-.79), (8,.79,.79), "iron")
    for label, lo, hi in (("left",-3.08,-2.18), ("right",2.18,3.08)):
        # Each matched web has a fixed pin boss and a broad counterweight across the shaft.
        panel(crank, label+"-web", (lo,-1.25,-1.10), (hi,radius+.85,1.10),
              0, [hole(radius,0,.64)], "iron")
        for i,(bottom,top,width) in enumerate(((-3.65,-3.05,1.6),(-3.05,-2.32,2.42),(-2.32,-1.25,2.85))):
            crank.box(f"{label}-counterweight-{i}", (lo,bottom,-width), (hi,top,width), "iron")
        crank.sleeve(label+"-journal-bush", ((hi+lo)/2,radius,0), "x", .83, hi-lo+.10,
                     "bronze", thickness=.22)
        outside = lo-.16 if lo < 0 else hi
        crank.box(label+"-pin-head", (outside,radius-.45,-.45), (outside+.16,radius+.45,.45), "iron")
    crank.box("journal", (-3.08,radius-.49,-.49), (3.08,radius+.49,.49), "iron")
    return crank


def valve_chest(part):
    # The moving shoe uncovers one upper admission window and one lower exhaust window.
    windows = [hole(y,z,.21) for z in (FIRST_PORT_Z, SECOND_PORT_Z) for y in (7.49,8.51)]
    chamber(part, "valve-chest", (11.85,6.22,22.18), (14.65,9.78,28.5), {
        (0,-1): windows, (2,1): [hole(13.45,8.95,.37)], (2,-1): [hole(13.45,7.05,.37)]},
        material="bronze")
    part.box("gallery-divider", (12.03,7.88,22.36), (14.47,8.12,28.32), "bronze")
    part.box("blind-trunnion-boss", (12.03,7.44,25.35), (13.26,8.56,26.65), "bronze")
    part.box("chest-foot", (12.48,1.4,24.0), (14.45,6.22,27.65), "oak")
    path(part, "admission", [(8,8,30.55), (8,8,30.1), (13.45,8,30.1),
                             (13.45,8.95,30.1), (13.45,8.95,28.5)], radius=.44)
    from graphics.models.parts.boiler_service import union
    union(part)
    path(part, "exhaust", [(13.45,7.05,22.18), (13.45,7.05,20.55), VENT], radius=.56)
    part.sleeve("vent-lip", (VENT[0],12.38,VENT[2]), "y", .88, .54, "bronze", thickness=.28)


def piston_pose(spec, degrees):
    angle = math.radians(degrees)
    lift = spec.throw*math.cos(angle)
    reach = 18 - spec.throw*math.sin(angle)
    return math.degrees(math.atan2(lift,reach)), math.hypot(lift,reach)


def cylinder(part, spec, phase, cutaway):
    bed(part, True)
    pedestal(part, "trunnion-support", 2.34, 26)
    valve_chest(part)
    rest_tilt, rest_distance = piston_pose(spec, phase)
    trunnion = part.joint("trunnion", (8,8,26), (rest_tilt,0,0))
    barrel = trunnion.joint("barrel", (0,0,0))
    piston = barrel.joint("piston", (0,0,-rest_distance))
    r = spec.bore_radius + .46
    metal = "bronze" if spec.finish == "bronze" else "iron"
    # Replace the valve-side flat with a drilled plate. The cutaway opens the viewer-side flats.
    panels = [i for i in range(8) if i != 6 and not (cutaway and i in (0,1,2,3))]
    barrel.sleeve("shell", (0,0,-4.30), "z", r, 10.0, metal, thickness=.46, panels=panels)
    width = r*math.tan(math.pi/8)
    panel(barrel, "drilled-flat", (r-.46,-width,-9.30), (r,width,.70), 0,
          [hole(0,-8.97,.20),hole(0,.27,.20)], metal)
    end_cover(barrel, "head", (0,0,1.02), "z", r, metal)
    end_cover(barrel, "rod-gland", (0,0,-9.62), "z", r, "bronze", holes=[(0,0,.51)])
    barrel.box("left-trunnion", (-6.57,-.75,-.75), (-r+.10,.75,.75), "iron")
    barrel.box("right-trunnion", (r-.10,-.69,-.69), (3.85,.69,.69), "iron")
    for name, low, high, inlet, outlet in (("front", -9.27,-2.17,-8.97,-2.50),
                                          ("rear", -.03,2.03,.27,1.72)):
        chamber(barrel, name+"-passage", (r,-.51,low), (3.85,.51,high),
                {(0,-1):[hole(0,inlet,.20)], (0,1):[hole(0,outlet,.22)]}, wall=.12)
    for z in (-7.3,-1.25):
        barrel.sleeve(f"hoop-{z}", (0,0,z), "z", r+.18, .43, "iron", thickness=.18, panels=panels)
    if spec.finish == "ceramic":
        barrel.sleeve("jacket", (0,0,-4.27), "z", r+.27, 5.50, "refractory",
                      thickness=.27, panels=panels)
    piston.sleeve("rod-eye", (0,0,0), "x", 1.20, 1.75, "bronze", thickness=.46)
    piston.box("rod", (-.41,-.41,.98), (.41,.41,12.68), "iron")
    # The stepped packing must also clear the diagonal flats at its widest corners.
    head = piston.joint("piston-head", (0,0,13))
    seal_radius = spec.bore_radius-.08
    for row in range(-4,5):
        low, high = ((row+edge)*seal_radius/4.5 for edge in (-.5,.5))
        width = min(seal_radius, math.sqrt(2)*seal_radius-max(abs(low),abs(high)))
        head.box(f"row-{row}", (-width,low,-.32), (width,high,.32), "bronze")
    return barrel, piston, rest_tilt, rest_distance


def compound_receiver(root):
    # First cylinder's exhaust alone fills the receiver. Its far end feeds the second inlet.
    path(root, "interstage-feed", [VENT, (13.45,14.65,20.55), (13.45,14.65,37.2),
                                   (13.45,9.9,37.2), (14.68,9.9,37.2)], radius=.53)
    root.sleeve("receiver", (18.4,9.9,37.2), "x", 2.3, 6.16, "copper", thickness=.33)
    for x in (15,21.8):
        end_cover(root, f"receiver-head-{x}", (x,9.9,37.2), "x", 2.3, "bronze", holes=[(0,0,.50)])
    path(root, "interstage-delivery", [(22.12,9.9,37.2), (24,9.9,37.2), (24,8,37.2),
                                       (24,8,32)], radius=.53)
    for x in (16.2,20.6):
        root.box(f"receiver-foot-{x}", (x-.66,0,35.0), (x+.66,1.22,39.4), "oak")
        root.box(f"receiver-post-{x}", (x-.50,1.22,36.32), (x+.50,7.60,38.08), "oak")


def assemble(name, specs, *, crank_only=False, cutaway=False, compound=False, component="assembly"):
    root = new_model(name)
    # A cylinder and receiver have their own block origins in the placed assembly.
    base = root
    if component == "receiver":
        compound_receiver(root.joint("mount", (-16,0,-32)))
        return root.shape
    if component == "cylinder":
        base = root.joint("mount", (0,0,-16))
    drives = []
    for i, spec in enumerate(specs):
        bay = base.joint(f"bay-{i+1}", (16*i,0,0))
        phase = i*90
        crank = None if component == "cylinder" else crankshaft(bay, spec, phase, mounted=not crank_only)
        moving = None
        if spec and not crank_only and component != "shaft":
            moving = cylinder(bay, spec, phase, cutaway)
        drives.append((crank,moving,spec))
    if compound:
        compound_receiver(root)
    frames = []
    for frame in range(61):
        poses = {}
        for index,(crank,moving,spec) in enumerate(drives):
            degrees = frame*6
            if crank:
                poses[crank.parent.name] = {"rotationX": degrees, "rotShortestDistanceX": False}
            if moving:
                barrel, piston, rest_tilt, rest_distance = moving
                tilt, distance = piston_pose(spec, degrees+index*90)
                poses[barrel.parent.name] = {"rotationX": tilt-rest_tilt}
                poses[piston.parent.name] = {"offsetZ": rest_distance-distance}
        frames.append(Keyframe(frame, poses))
    root.shape.add_animation(Animation("Shaft revolution", "run", 61, tuple(frames), 1, "Stop", "Repeat"))
    return root.shape
