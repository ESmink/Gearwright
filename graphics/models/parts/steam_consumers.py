"""Greenhouse header grille and the brick cooker with a cross-slotted iron grate."""

from graphics.models.parts.steam_workshop import new_model, pot_station_feet


GRILLE_TUBES = (3.8, 6.6, 9.4, 12.2)


def panel(part, name, lo, hi, normal, holes=(), material="iron"):
    """Tile a plate around rectangular openings given in its two tangent axes."""
    u,v = [i for i in range(3) if i != normal]
    us = sorted({lo[u], hi[u], *(x for h in holes for x in (h[0],h[2]) if lo[u] < x < hi[u])})
    vs = sorted({lo[v], hi[v], *(z for h in holes for z in (h[1],h[3]) if lo[v] < z < hi[v])})
    for i,(a,b) in enumerate(zip(us,us[1:])):
        for j,(c,d) in enumerate(zip(vs,vs[1:])):
            if any(l <= (a+b)/2 <= r and f <= (c+d)/2 <= k for l,f,r,k in holes):
                continue
            p,q = list(lo),list(hi)
            p[u],q[u],p[v],q[v] = a,b,c,d
            part.box(f"{name}-{i}-{j}",p,q,material)


def chamber(part,name,lo,hi,ports,wall=.18,material="copper"):
    """Six butt-jointed plates, with open connections only where a tube enters."""
    for axis in range(3):
        for side in (-1,1):
            a,b = list(lo),list(hi)
            for earlier in range(axis):
                if ports.get((earlier,-1), ()) is not None:
                    a[earlier] += wall
                if ports.get((earlier,1), ()) is not None:
                    b[earlier] -= wall
            if side < 0:
                b[axis] = a[axis]+wall
            else:
                a[axis] = b[axis]-wall
            holes = ports.get((axis,side), ())
            if holes is None:
                continue
            panel(part,f"{name}-{axis}-{side}",a,b,axis,holes,material)


def path(part, name, points, radius=.65):
    """Open-ended copper runs with hollow square return bends."""
    segments = []
    for start,end in zip(points,points[1:]):
        (axis,) = [i for i in range(3) if start[i] != end[i]]
        segments.append((axis,1 if end[axis] > start[axis] else -1))
    for i,(axis,sign) in enumerate(segments):
        a,b = list(points[i]),list(points[i+1])
        if i:
            a[axis] += sign*radius
        if i+1 < len(segments):
            b[axis] -= sign*radius
        if (b[axis]-a[axis])*sign <= 0:
            raise ValueError(f"Overlapping bends in {name} run {i}")
        lo = [min(a[k],b[k])-(radius if k != axis else 0) for k in range(3)]
        hi = [max(a[k],b[k])+(radius if k != axis else 0) for k in range(3)]
        chamber(part,f"{name}-run-{i}",lo,hi,{(axis,-1): None,(axis,1): None})
        if i:
            center = points[i]
            pre, direction = segments[i-1]
            chamber(part,f"{name}-bend-{i}",[k-radius for k in center],[k+radius for k in center],
                    {(pre,-direction): None,(axis,sign): None})


def hole(x,z,r):
    return (x-r,z-r,x+r,z+r)


def backing(part, bore):
    panel(part,"backplate",(.55,0,.55),(15.45,.80,15.45),1,[hole(8,8,bore)])
    # The concentric gasket presents a full-size pipe seat on the flat mounting face.
    part.sleeve("inlet-seat",(8,.41,8),"y",2.55,.82,"bronze",thickness=.48)
    for x in (1.6,14.4):
        for z in (1.6,14.4):
            part.box(f"anchor-{x}-{z}",(x-.36,.8,z-.36),(x+.36,1.11,z+.36),"bronze")


def header_grille(part, cutaway):
    backing(part,.61)
    # Feed from the rear face into the cold header. Four branches share the hot header.
    path(part,"feed",[(8,0,8),(8,1.98,8),(8,1.98,4.5)],.61)
    mouths = [hole(x,2.58,.52) for x in GRILLE_TUBES]
    chamber(part,"supply-header",(2.4,1.02,2.2),(13.6,3.5,4.5),
            {(2,1): [*mouths,hole(8,1.98,.43)]}, material="bronze")
    for i,x in enumerate(GRILLE_TUBES):
        path(part,f"exchanger-{i}",[(x,2.58,4.5),(x,2.58,10.95)],.70)
    for i,z in enumerate((5.3,6.85,8.4,9.95)):
        openings = [hole(x,2.58,.70) for x in GRILLE_TUBES]
        if z < 8.61:
            openings.append(hole(8,1.98,.61))
        panel(part,f"exchange-fin-{i}",(2.6,1.42,z),(13.4,3.85,z+.32),2,
              openings)
    chamber(part,"outlet-header",(2.15,.82,10.95),(13.85,4.1,14.0),
            {(2,-1): mouths, (1,1): [(3.0,11.36,13,13.55)]}, material="copper")
    for x in (1.38,13.87):
        part.box(f"side-flange-{x}",(x,.8,2.15),(x+.75,2.78,14.02),"iron")
    if not cutaway:
        for i,z in enumerate((11.52,12.47,13.42)):
            part.box(f"outlet-louvre-{i}",(2.45,4.29,z-.40),(13.55,4.49,z+.40),
                     "iron",rotation_origin=(8,4.39,z),rotation=(25,0,0))
        for x in (2.25,13.33):
            part.box(f"louvre-seat-{x}",(x,4.1,11.05),(x+.42,4.82,13.91),"bronze")


def grille(wall=False, cutaway=False):
    root = new_model("radiator")
    mount = root.joint("mount", (0,0,16), (-90,0,0)) if wall else root.joint("mount", (0,0,0))
    header_grille(mount, cutaway)
    return root.shape


STOVE_VENT = (13.1, 13.5, 15.0)
STOVE_FACES = (
    ("north", (0, 0, 0), (0, 0, 0)), ("east", (16, 0, 0), (0, -90, 0)),
    ("south", (16, 0, 16), (0, 180, 0)), ("west", (0, 0, 16), (0, 90, 0)),
    ("floor", (0, 0, 16), (-90, 0, 0)),
)
TUBE_ROWS = (3.20, 5.55, 7.90, 10.25, 12.60)
COOKING_COIL = (
    (3.05, 9.10, 3.20), (3.05, 10.13, 3.20), (13.10, 10.13, 3.20),
    (13.10, 10.13, 5.55), (3.05, 10.13, 5.55), (3.05, 10.13, 7.90),
    (13.10, 10.13, 7.90), (13.10, 10.13, 10.25), (3.05, 10.13, 10.25),
    (3.05, 10.13, 12.60), (13.10, 10.13, 12.60), (13.10, 10.13, 15.0), STOVE_VENT,
)


def stove_body(cutaway=False):
    root = new_model("hotplate-body")
    pot_station_feet(root)
    panel(root, "firebrick-plinth", (1, 2, 1), (15, 6.98, 15), 1, [hole(8, 8, 1.0)], "brick")
    for face, origin, rotation in STOVE_FACES:
        fitting = root.joint(face + "-inlet", origin, rotation)
        length = 6.98 if face == "floor" else 1.4
        path(fitting, "bore", [(8, 8, 0), (8, 8, length)], 1.0)
    root.sleeve("vent-lip", (13.1, 13.13, 15.0), "y", .88, .74, "bronze", thickness=.32)
    feed = hole(8, 8, .82)
    chamber(root, "supply-chamber", (1.4, 6.98, 1.4), (14.6, 9.10, 14.6), {
        (0, -1): [feed], (0, 1): [feed], (1, -1): [feed], (2, -1): [feed], (2, 1): [feed], (1, 1): None,
    })
    panel(root, "manifold-lid", (1.58, 8.92, 1.58), (14.42, 9.10, 14.42), 1, [hole(3.05, 3.2, .41)])
    # Open surround above the sealed supply chamber. Its rear notch clears the exhaust tube.
    chamber(root, "skirt", (1.4, 9.10, 1.4), (14.6, 10.72, 14.6), {
        (1, -1): None, (1, 1): None, (2, 1): [hole(13.1, 10.13, .59)],
    }, material="iron")
    path(root, "copper-coil", COOKING_COIL, .59)
    # Low saddles support the long runs near each return. The tubing remains visible through the slots.
    for x in (4.05, 11.95):
        for z in TUBE_ROWS:
            root.box(f"coil-saddle-{x}-{z}", (x-.25, 9.10, z-.46), (x+.25, 9.54, z+.46), "iron")
    if not cutaway:
        openings = [(x-1.12, 2.05, x+1.12, 13.95) for x in (3.43, 6.48, 9.53, 12.58)]
        panel(root, "slotted-top", (1.4, 10.72, 1.4), (14.6, 11.2, 14.6), 1, openings)
    return root


def stove_fitting(fitting, connected):
    if not connected:
        fitting.sleeve("plug-seat",(8,8,.88),"z",1.72,.96,"copper",thickness=.51)
        fitting.box("plug",(6.9,6.9,.03),(9.1,9.1,.58),"iron")
        fitting.box("plug-key",(7.3,7.8,.01),(8.7,8.2,.03),"bronze")
    else:
        panel(fitting,"faceplate",(4.6,4.6,.26),(11.4,11.4,.64),2,[hole(8,8,1.0)],"iron")
        fitting.sleeve("seat",(8,8,.13),"z",3.04,.26,"bronze",thickness=.54)
        for x in (5.12,10.88):
            for y in (5.12,10.88):
                fitting.box(f"rivet-{x}-{y}",(x-.23,y-.23,.11),(x+.23,y+.23,.26),"bronze")


def brick_stove(cutaway=False, connected=()):
    root = stove_body(cutaway)
    for face, origin, rotation in STOVE_FACES:
        stove_fitting(root.joint(face+"-fitting",origin,rotation), face in connected)
    return root.shape
