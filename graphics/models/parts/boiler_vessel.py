"""Closed dished boiler jacket with continuous heat-exchange flues."""
import math


def outline(w, d, inset, radius):
    """Horizontal strips of a rounded rectangle, symmetric about both axes."""
    steps = 4
    strips = []
    for n in range(steps):
        lo, hi = inset + radius*n/steps, inset + radius*(n+1)/steps
        offset = inset + radius * (1 - math.sqrt(1 - (1 - (n+.5)/steps)**2))
        strips.extend([(offset, lo, w-offset, hi), (offset, d-hi, w-offset, d-lo)])
    strips.append((inset, inset+radius, w-inset, d-inset-radius))
    return strips


def tile_edges(a, b):
    return [a, *range(16*(math.floor(a/16)+1), math.ceil(b), 16), b]


def rectangles(outer, inner):
    """Cover each occupied run with one rectangle until its width changes."""
    strips = sorted({z for rect in outer+inner for z in (rect[1], rect[3])})
    active = {}
    for low, high in zip(strips, strips[1:]):
        z = (low+high)/2
        spans = [(a,b) for a,c,b,e in outer if c < z < e]
        for u,c,v,e in inner:
            if c < z < e:
                spans = [(l,r) for a,b in spans for l,r in ((a,min(b,u)),(max(a,v),b)) if r-l > 1e-5]
        for span in list(active):
            if span not in spans:
                yield span[0], active.pop(span), span[1], low
        for span in spans:
            active.setdefault(span, low)
    for (left,right), low in active.items():
        yield left, low, right, strips[-1]


def uv(a,b,c,d):
    return (a%16,b%16,a%16+c-a,b%16+d-b)


def sheet(part, name, outer, inner, y0, y1, material):
    count = 0
    for left,low,right,high in rectangles(outer,inner):
        xs, ys, zs = tile_edges(left,right), tile_edges(y0,y1), tile_edges(low,high)
        for x,u in zip(xs,xs[1:]):
            for y,v in zip(ys,ys[1:]):
                for z,w in zip(zs,zs[1:]):
                    # All four side faces use the same world height for the ceramic courses.
                    face_uvs = dict.fromkeys(("up","down"),uv(x,z,u,w))
                    face_uvs.update(dict.fromkeys(("north","south"),uv(x,-v,u,-y)))
                    face_uvs.update(dict.fromkeys(("east","west"),uv(z,-v,w,-y)))
                    part.box(f"{name}-{count}",(x,y,z),(u,v,w),material,face_uvs=face_uvs)
                    count += 1


def bore(x,z,r):
    a = .63*r
    return [(x-a,z-r,x+a,z-a),(x-r,z-a,x+r,z+a),(x-a,z+a,x+a,z+r)]


def shell(part, nx, nz, levels, finish):
    w, d, top = 16*nx, 16*nz, 16+16*levels
    metal = {"copper":"copper","ceramic-clad":"refractory","riveted-iron":"iron"}[finish]
    depth, rounding = 4.5, 4.0
    def rim(name,inset,low,high,thickness,mat):
        sheet(part,name,outline(w,d,inset,2),outline(w,d,inset+thickness,2),low,high,mat)
    centers = [(8+16*x,8+16*z) for x in range(nx) for z in range(nz)]
    holes = [rect for x,z in centers for rect in bore(x,z,1.55)]
    def deck(name,inset,low,high,mat):
        sheet(part,name,outline(w,d,inset,2),holes,low,high,mat)
    deck("sole",.55,16,16.45,"iron")
    rim("skirt",.35,16.45,17.2,1.0,"iron")
    rim("jacket",.55,17.2,top-depth,1.35,metal)
    if finish == "ceramic-clad":
        for y in range(20, int(top-depth), 4):
            if y % 16:
                rim(f"cladding-course-{y}",.40,y-.16,y+.16,.15,metal)
    if finish == "riveted-iron":
        for i in range(nx):
            for j in range(levels):
                for y in (19+16*j,25+16*j):
                    for x in (3.6+16*i,12.4+16*i):
                        part.box(f"rivet-n-{x}-{y}",(x-.28,y,.25),(x+.28,y+.56,.55),"bronze")
                        part.box(f"rivet-s-{x}-{y}",(x-.28,y,d-.55),(x+.28,y+.56,d-.25),"bronze")
        for i in range(nz):
            for j in range(levels):
                for y in (19+16*j,25+16*j):
                    for z in (3.6+16*i,12.4+16*i):
                        part.box(f"rivet-w-{z}-{y}",(.25,y,z-.28),(.55,y+.56,z+.28),"bronze")
                        part.box(f"rivet-e-{z}-{y}",(w-.55,y,z-.28),(w-.25,y+.56,z+.28),"bronze")
    for level in range(1,levels):
        rim(f"hoop-{level}",.32,16+16*level-.42,16+16*level+.42,.22,"iron")
    rim("head-seam",.32,top-depth-.6,top-depth,.22,"bronze")
    # Horizontal courses trace a quarter ellipse. Each overlaps the next at its vertical joint.
    for k in range(8):
        a, b = k*math.pi/16, (k+1)*math.pi/16
        inset = .55+rounding*(1-math.cos(a))
        rim(f"shoulder-{k}",inset,top-depth+depth*math.sin(a),top-depth+depth*math.sin(b),
            1+rounding*(math.cos(a)-math.cos(b)),metal)
    deck("roof",.55+rounding,top,top+.15,metal)
    for i,(x,z) in enumerate(centers):
        sheet(part,f"exchanger-{i}",bore(x,z,1.55),bore(x,z,1.18),16,top+.40,"copper")
        sheet(part,f"outlet-{i}",bore(x,z,1.98),bore(x,z,1.18),top+.40,top+.80,"iron")
