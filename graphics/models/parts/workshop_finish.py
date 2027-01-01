"""Shared workshop materials. Apply after splitting a rig into its runtime parts.

Use the same treatment on the bench, its inventory pose and its moving meshes.
The source definitions retain their named mechanical materials and joints.
"""
from dataclasses import replace
from zlib import crc32

from gearwright_graphics.model import UVRect


FRAME = "gearwright:block/oiled-timber"
BOARD = "gearwright:block/planed-timber"
COPPER = "gearwright:block/worked-copper"
IRON = "gearwright:block/forged-iron"
BRASS = "gearwright:block/brushed-brass"
BRICK = "gearwright:block/kiln-brick"
ACCENTS = {
    "oiled": FRAME,
    "planed": BOARD,
    "burnished": COPPER,
    "collar": "game:block/metal/tarnished/copper",
    "plate": "game:block/metal/plate/copper",
    "enamel": "game:block/clay/flintporcelain/fired",
    "graphite": IRON,
    "trim": BRASS,
    "journal": "game:block/metal/sheet/tinbronze1",
    "springsteel": "game:block/metal/sheet/steel1",
    "bore": "gearwright:block/inspection-shadow",
}

# Do not remap glass, atlas sprites, fluid surfaces, temporal gears, map
# materials, caller-supplied support planks or the gears' contact faces.
BASE = {
    "oak": FRAME, "timber": FRAME, "plainoak": FRAME, "strippedoak": FRAME,
    "oakplanks": FRAME, "gw-oak": FRAME, "boards": BOARD,
    "copper": COPPER, "gw-copper": COPPER, "iron": IRON, "gw-iron": IRON,
    "brass": BRASS, "brick": BRICK, "masonry": BRICK,
}


def accent(family, shape, part, key):
    """Accent only the visible joint or working face that explains the part."""
    name = part.name
    if family == "ground_surveyor":
        if key == "oak":
            return "planed" if "guide" in name else "oiled"
        return {"iron":"graphite", "brass":"trim"}.get(key)
    if family == "cartography_table" and key == "oak" and any(n in name for n in ("ledge","edge","tabletop")):
        return "planed"
    if family == "jonas_manufacture" and key == "walnut" and any(n in name for n in ("top","way","drawer")):
        return "planed"
    if family == "shaking_table" and name.endswith("waste-weir") and key == "timber":
        return "plate"
    if family == "pottery_profile_tool":
        if name == "pivot-pin":
            return "journal"
        return "oiled" if name.startswith("handle") else "planed"
    if family == "small_flywheel" and "spoke" in name and key in ("oak","strippedoak"):
        return "planed"
    if family == "overrunning_transmission" and part.group == "pawl-spring":
        return "springsteel"
    if family == "passive_fluid_pump":
        if name == "gauge-face":
            return "enamel"
        if name == "gauge-needle" or name.startswith("gauge-mark-"):
            return "graphite"
        if name in ("foot","upper-header"):
            return "collar"
    if family == "process_vat" and key == "copper":
        if "flange" in name or "union" in name:
            return "collar"
        if "rolled" in name or "spout" in name:
            return "plate"
    if family == "steam_workshop" and key == "refractory":
        if "ceramic" in shape.id and any(n in name for n in ("jacket-","cladding-course","roof-","shoulder-")):
            if "vessel-jacket-" not in name:
                return "enamel"
    if family == "fluid_pipe" and key == "copper":
        if "coupling-" in name:
            return "collar"
        if name.startswith("frame-"):
            return "plate"
        if "fastener" in name:
            return "journal"
    if family.startswith("pneumatic_"):
        if name.startswith("stock-hood-") and key == "jonas-cupro":
            return "burnished"
        if key == "brass" and any(n in name for n in ("cuff","outer-","mouth","rail","wear-","guide-")):
            return "journal"
    return None


def grain(part, side):
    # A stable offset per timber keeps the same knots on moving and
    # inventory meshes. Cut faces with their own end-grain alias stay intact.
    x,y,z = (part.to-part.from_).values()
    width,height = ((x,y) if side in ("north","south") else
                    (z,y) if side in ("east","west") else (x,z))
    vertical = height > width
    if vertical:
        width,height = height,width
    w,h = min(width,16), min(height,16)
    seed = crc32(part.name.encode("utf-8"))
    u = seed % (int(16-w)+1)
    v = (seed>>16) % (int(16-h)+1)
    return UVRect(u,v,u+w,v+h), 90 if vertical else 0


def brick_courses(part, side, tower):
    """Keep joints at a common height across the sill, door jambs and lintel."""
    x, y, z = part.from_.values()
    right, top, back = part.to.values()
    if side in ("up", "down"):
        return UVRect(x, z, right, back)
    left, end = (x, right) if side in ("north", "south") else (z, back)
    if side in ("north", "east"):
        left, end = 16 - end, 16 - left
    scale = 16 / 24 if tower else 1
    return UVRect(left, 16 - top * scale, end, 16 - y * scale)


def finish(package):
    family = package.package_id
    for shape in package.outputs.values():
        # Some runtime submeshes share a source texture table.
        shape.textures = shape.textures.copy()
        for key,binding in list(shape.textures.items()):
            if family == "ground_surveyor" or (family == "overrunning_transmission" and key=="brass"):
                continue
            if key in BASE:
                shape.textures[key] = replace(binding,location=BASE[key])
        # These meshes must keep the original mapping when they are split into
        # direct motion layers. Their timber and metal use the shared swatches.
        if family == "reciprocating_pump":
            continue
        for i,part in enumerate(shape.elements):
            faces = part.faces.copy()
            for side,face in part.faces.items():
                key = face.texture.lstrip("#")
                mark = accent(family,shape,part,key)
                if mark:
                    key = mark
                    shape.texture(key,ACCENTS[key])
                    face = replace(face,texture="#"+key,uv=None,rotation=0,auto_uv=None)
                if key == "brick":
                    uv = brick_courses(part, side, family == "crucible_foundry")
                    face = replace(face, uv=uv, rotation=0, auto_uv=False)
                elif shape.textures[key].location in (FRAME,BOARD) or (
                        family in ("irrigator_pipe","pipe_wood_support") and key=="wood"):
                    uv,turn = grain(part,side)
                    face = replace(face,uv=uv,rotation=turn,auto_uv=False)
                faces[side] = face
            if faces != part.faces:
                shape.elements[i] = replace(part,faces=faces)
    return package
