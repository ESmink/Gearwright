"""Measure workshop icons in the installed game's rotating inventory slot."""
import argparse
from itertools import product
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.assets import permissive_json
from gearwright_graphics.geometry import triangles
from gearwright_graphics.photoshoot import _resolver, _textures_for
from gearwright_graphics.raster import Camera, render
from gearwright_graphics.scene import SceneObject, transform_matrix


ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT/"assets/gearwright"
# GuiElementPassiveItemSlot and InventoryItemRenderer.RenderItemstackToGui
# in the target SDK, at 1x UI scale.
ITEM = 25.6
SLOT = 48


def machines(*,include_game=False,all_sizes=False):
    for path in sorted((ASSETS/"blocktypes").glob("*.json")):
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        # These parts occupy a single cell, but their crank or fitting reaches
        # into the adjacent block. Include the extension when aiming the icon.
        if path.stem in ("reciprocating-pump","steamreceiver","steamcylinder","automatic-bellow"):
            icon = data.get("shapeInventory") or data["shapeByType"]["*-north"]
            if icon["base"].startswith("game:") and not include_game:
                continue
            gui = data.get("guiTransform",{})
            if path.stem=="steamcylinder":
                choices = {v["code"]:v["states"] for v in data["variantgroups"] if "{"+v["code"]+"}" in icon["base"]}
                rows = product(*choices.values()) if all_sizes else [("standard","standard","bronze")]
                for values in rows:
                    name = path.stem+"-"+"-".join(values) if all_sizes else path.stem
                    yield name,icon["base"].format(**dict(zip(choices,values))),gui
            else:
                yield path.stem,icon["base"],gui
            continue
        if not any("cposition" in spec for behavior in data.get("behaviors",[])
                   for spec in (behavior.get("properties",{}),*behavior.get("propertiesByType",{}).values())):
            continue
        if path.stem=="timber-drive":
            for device in ("roller","belt"):
                pattern = f"*-{device}-*"
                icon = data.get("shapeInventoryByType",{}).get(pattern,data["shapeByType"][f"*-{device}-north"])
                gui = data.get("guiTransformByType",{}).get(pattern,data.get("guiTransform",{}))
                yield device,icon["base"],gui
        else:
            icon = data.get("shapeInventory") or data.get("shape") or next(iter(data["shapeByType"].values()))
            yield path.stem,icon["base"],data.get("guiTransform",{})


def geometry(base,game=None):
    if base.startswith("game:"):
        shape = permissive_json(_resolver(ROOT,game,[],None).shape(base).read())
        shape["textures"] = {name: value if ":" in value or value.startswith("#") else "game:"+value
                             for name,value in shape["textures"].items()}
    else:
        path = ASSETS/"shapes"/(base.split(":")[1]+".json")
        shape = json.loads(path.read_text(encoding="utf-8-sig"))
    faces = triangles(shape)
    points = np.unique(np.concatenate([t.vertices for t in faces]),axis=0)
    return shape,faces,points


def project(gui,spin=0):
    def xyz(field,default):
        return np.array([gui.get(field,{}).get(key,v) for key,v in zip("xyz",default)],dtype=float)
    origin = xyz("origin",(.5,.5,.5))
    translation = xyz("translation",(0,0,0))
    x,y,z = xyz("rotation",(-22.6,-45.3,0))
    # The engine uses Rx(180+x) Ry(y+spin) Rz(z) and downwards screen Y.
    # Convert to the photoshoot camera's upward Y and forward depth.
    rotation = transform_matrix((0,0,0),(-x,-y-spin,-z))[:3,:3].T
    scale = ITEM*gui.get("scale",1)
    offset = (origin+translation)*[1,-1,0]
    return rotation,scale,offset-rotation@origin*scale


def measure(points,gui):
    result = []
    for spin in range(0,360,5):
        rotation,scale,shift = project(gui,spin)
        p = points @ (scale*rotation[:2]).T+shift[:2]
        lo,hi = p.min(axis=0),p.max(axis=0)
        result.append(((lo+hi)/2,hi-lo,np.maximum(-lo,hi)))
    return np.array(result)


def preview(base,gui,shape,faces,game):
    resolver = _resolver(ROOT,game,[],None)
    materials,_,_ = _textures_for([SceneObject("item",base,shape)],resolver,True,ROOT,[])
    rotation,scale,offset = project(gui)
    for face in faces:
        face.vertices[:] = face.vertices@rotation.T*scale+offset
        face.normal[:] = face.normal@rotation.T
    camera = Camera((0,0,-200),(0,0,0),192,192,orthographic=True,orthographic_scale=SLOT)
    return render(faces,materials,camera,background=(.19,.21,.23,1),key=(.45,.7,-1))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story",type=Path,help="Include the installed bellows shape and render a contact sheet")
    parser.add_argument("--measure-only",action="store_true",help="Report framing without rendering textures")
    args = parser.parse_args()
    items = list(machines(include_game=args.vintage_story is not None))
    sheet = Image.new("RGB",(5*208,((len(items)+4)//5)*232),"#151c21")
    pen = ImageDraw.Draw(sheet)
    for i,(name,base,gui) in enumerate(items):
        shape,faces,points = geometry(base,args.vintage_story)
        if name == "creative-rift":
            variant = json.loads((ASSETS/"blocktypes/creative-rift.json").read_text())
            shape["textures"].update({key:value["base"] for key,value in variant["textures"].items()})
        center = (points.min(axis=0)+points.max(axis=0))*.5
        fit = measure(points,gui)
        unit = measure(points,dict(gui,origin=dict(zip("xyz",center)),scale=1,
                                   translation=dict(zip("xyz",-center))))
        print(name, "pivot",center.round(3),"offset",fit[0,0].round(2),
              "size",fit[0,1].round(1),"edge",round(float(fit[:,2].max()),2),
              "fit",round(20.8/float(unit[:,2].max()),3),flush=True)
        if args.vintage_story and not args.measure_only:
            x,y = i%5*208+8,i//5*232+8
            sheet.paste(preview(base,gui,shape,faces,args.vintage_story),(x,y))
            pen.text((x+1,y+196),name,fill="#ecd5ae",font=ImageFont.load_default(size=15))
    if args.vintage_story and not args.measure_only:
        target = ROOT/"generated/photoshoot/inventory"
        target.mkdir(parents=True,exist_ok=True)
        sheet.save(target/"slots.png")


if __name__=="__main__":
    main()
