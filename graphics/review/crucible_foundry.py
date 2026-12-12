"""Compare steel furnace and casting channel studies on the vanilla mold/hopper grid."""

import argparse
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.parts.steam_consumers import panel
from graphics.models.parts.steam_workshop import new_model
from graphics.review.steam_consumers import render_state
from graphics.review.steam_workshop import place_reference
from graphics.models import crucible_foundry as runtime


REVIEW = Path("generated/crucible-foundry-review")
FURNACES = ("hearth", "tower")
CHANNELS = ("gutter", "fork")


def furnace(part, style):
    if style == "tower":
        runtime.tower(part)
        part.box("lit-fireback",(3.85,3.8,5.18),(11.45,7.48,5.24),"hot",glow=160)
        return
    width, body, charge_x = 32, 12.3, 24
    part.box("foundation",(.45,0,.5),(width-.45,2,15.5),"refractory")
    part.box("back",(.85,2,11.7),(width-.85,body,15.1),"brick")
    part.box("front-sill",(.85,2,1.30),(width-.85,3.8,11.7),"brick")
    part.box("lintel",(.85,7.48,1.30),(width-.85,body,11.7),"brick")
    for index,(left,right) in enumerate(((.85,3.85),(11.45,width-.85))):
        part.box(f"jamb-{index}",(left,3.8,1.30),(right,7.48,11.7),"brick")
    part.box("fireback",(3.85,3.8,5.25),(11.45,7.48,6),"hot",glow=160)
    part.box("arch-sill",(3.60,3.50,.97),(11.70,3.95,2),"iron")
    for x in (4.38,6.01,7.64,9.27,10.90):
        part.box(f"firebar-{x}",(x-.17,3.95,1.65),(x+.17,7.49,2.15),"iron")
    for x in (1.15,width-1.85):
        for z in (1.0,13.93):
            part.box(f"upright-{x}-{z}",(x-.51,1.30,z-.44),(x+.77,body+.30,z+.98),"steel")
        for y in (2.65,body-1.22):
            part.box(f"rivet-{x}-{y}",(x-.12,y,.33),(x+.46,y+.58,.56),"iron")
    for y in (2.2,body-1.58):
        part.box(f"front-band-{y}",(.75,y,.73),(width-.76,y+.85,1.31),"steel")
        part.box(f"side-band-{y}",(width-1.30,y,1.31),(width-.70,y+.85,14.4),"steel")
    part.box("splitter",(15.30,2.8,.72),(16.65,body,1.34),"steel")
    panel(part,"crown",(.7,body,.82),(width-.7,13.30,15.30),1,
          [(4,4,12,12),(20,4,28,12)],"refractory")
    runtime.mouth(part.joint("fuel",(0,0,0)),8,16,"iron")
    runtime.mouth(part.joint("charge",(0,0,0)),charge_x,16,"lining")
    part.box("tap-boss",(width-3.15,5.10,5.85),(width-.62,9.63,10.15),"iron")
    part.box("tap-floor",(width-1.00,6.0,6.1),(width,6.56,9.9),"lining")
    for z in (6.1,9.25):
        part.box(f"lip-{z}",(width-1.00,6.56,z),(width,7.55,z+.65),"lining")
    part.box("tap-link",(width-3.05,7.76,1.98),(width-2.02,8.52,6.60),"steel")
    runtime.wheel(part.joint("tap",(0,0,0)),width-2.55,8.10,.01)


SIDES = {"north":0, "east":-90, "south":180, "west":90}


def channel(part, style, ports, outlets, pouring):
    runtime.body(part)
    if pouring:
        part.box("pool",(5.72,5.55,5.72),(10.28,5.80,10.28),"hot",glow=180)
    for side, rotation in SIDES.items():
        arm = part.joint(side,(8,0,8),(0,rotation,0))
        if side not in ports:
            arm.box("closed-wall",(-2.95,5.55,-2.95),(2.95,7.1,-2.25),"refractory")
            continue
        runtime.bed(arm)
        if pouring:
            arm.box("stream",(-1.82,5.55,-8),(1.82,5.80,-2.27),"hot",glow=180)
        if side in outlets:
            runtime.gate(arm, style == "fork", False)
            runtime.lip(arm, False)
            if pouring:
                runtime.lip(arm, True)


def mold(part, scene, x, z, number):
    base = [16*x,0,16*z]
    for offset in (5.5,10):
        part.box(f"mold-bridge-{number}-{offset}",(base[0]+.12,-.70,base[2]+offset),
                 (base[0]+15.88,0,base[2]+offset+.64),"iron")
    scene.extend((("metal/hopperh",f"hopper-{number}",[base[0],-16,base[2]]),
                  ("clay/mold/ingot",f"mold-{number}",base)))


def scene(kind, style, game):
    root=new_model(style)
    runtime.materials(root)
    refs=[]
    if kind=="furnace":
        furnace(root,style)
    elif style=="gutter":
        for x in (0,1):
            ports={"west","north"} | ({"east"} if x==0 else set())
            channel(root.joint(f"gutter-{x}",(16*x,0,0)),style,ports,{"north"},True)
            mold(root,refs,x,-1,x)
    else:
        channel(root,"fork",set(SIDES),{"east","west","north"},True)
        for i,(x,z) in enumerate(((1,0),(-1,0),(0,-1))):
            mold(root,refs,x,z,i)
    data=compile_shape(root.shape)
    for asset, name, pos in refs:
        place_reference(data,game,asset,name,pos)
    if refs:
        data["textures"].update({"floor":"game:block/clay/hardened/fire","other":"game:block/clay/hardened/fire"})
    return data


def installed_scene(game):
    root = new_model("installed-foundry")
    runtime.materials(root)
    runtime.tower(root)
    root.box("lit-fireback",(3.85,3.8,5.18),(11.45,7.48,5.24),"hot",glow=160)
    gutter = root.joint("gutter",(16,0,0))
    runtime.channel(gutter, "gutter", inventory=True)
    gutter.box("pool",(5.72,5.55,5.72),(10.28,5.80,10.28),"hot",glow=180)
    for angle in (0,90):
        gutter.joint(f"pour-{angle}",(8,0,8),(0,angle,0)).box(
            "stream",(-1.82,5.55,-8),(1.82,5.80,-2.27),"hot",glow=180)
    fork = root.joint("fork",(40,0,8),(0,-90,0)).joint("tile",(-8,0,-8))
    runtime.channel(fork, "fork", inventory=True)
    refs = [("metal/hopperh","charge-feed",[0,32,0]), ("metal/chute/elbow","fuel-chute",[-16,0,0]),
            ("metal/hopperh","fuel-feed",[-16,16,0])]
    for i,(piece,x,z) in enumerate(((gutter,1,-1),(fork,2,-1),(fork,3,0),(fork,2,1))):
        rotation = (0,90,0,-90)[i]
        outlet = piece.joint(f"lip-{i}",(8,0,8),(0,rotation,0))
        runtime.lip(outlet,False)
        if i == 0:
            runtime.lip(outlet,True)
        mold(root, refs, x, z, i)
    data = compile_shape(root.shape)
    for asset, name, pos in refs:
        place_reference(data, game, asset, name, pos)
        if name == "fuel-chute":
            data["elements"][-1].update(rotationOrigin=[-8,8,8],rotationY=180)
    data["textures"].update({"floor":"game:block/clay/hardened/fire","other":"game:block/clay/hardened/fire"})
    return data


def build(root, game):
    root=root.resolve()
    base=root/REVIEW
    stage,current,old=(base/name for name in (".current-build","current",".current-old"))
    if any(p.resolve()!=root/REVIEW/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected foundry review destination")
    if old.exists() and not current.exists(): old.rename(current)
    if stage.exists(): shutil.rmtree(stage)
    stage.mkdir(parents=True)
    sheet=Image.new("RGB",(872,790),"#272d31")
    draw=ImageDraw.Draw(sheet)
    font=ImageFont.load_default(size=18)
    for i,(kind,style,title,scale,target,angle) in enumerate((
            ("furnace","hearth","F1   Low twin-hopper hearth",2.50,"1,.46,.50","149,30"),
            ("furnace","tower","F2   Tower with side stoker",2.39,".5,.98,.50","214,24"),
            ("channels","gutter","C1   Gated casting gutter",3.05,"1,-.12,0","163,35"),
            ("channels","fork","C2   Forked casting bed",3.62,".5,-.05,.17","155,38"))):
        folder=stage/style
        folder.mkdir()
        out=render_state(root,game,folder,"assembly",scene(kind,style,game),scale,target,orbit=angle+",6,"+target)
        x,y=i%2*436,i//2*395
        draw.text((x+15,y+8),title,font=font,fill="#f3e8d2")
        with Image.open(out/"isometric.png") as im:
            sheet.paste(im,(x,y+35))
    sheet.save(stage/"comparison.png")
    installed = stage/"installed.shape.json"
    installed.write_bytes(json_bytes(installed_scene(game)))
    run(build_parser().parse_args(["--model",str(installed),"--vintage-story",str(game),"--mod",str(root),
        "--views","isometric","--strict-textures","--size","960x720","--background","272D31",
        "--light-direction",".75,.9,-1","--orthographic","--orthographic-scale","5.45",
        "--orbit","156,26,8,1.2,.91,.45","--output",str(stage/"fixed-render-installed")]),root)
    (stage/"README.md").write_text(
        "# Crucible foundry studies\n\nF1 places separate charge and fuel mouths on the same level over a wide "
        "hearth. F2 stacks the charge mouth above a lower side stoker. Both use a permanent refractory vessel, "
        "insulating masonry and a steel frame around the hot structure. C1 extends down a bench with gated "
        "mold outlets. C2 splits a pour between three gated beds. Replaceable fired-clay troughs carry the "
        "metal; iron saddles support them and steel blades close the outlets. Fired vanilla molds rest on "
        "stationary straps across vanilla hopper mouths.\n",encoding="utf-8")
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/crucible_foundry.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":[*FURNACES,*CHANNELS],"states":["assembly"],"animations":[],
        "decision":{"status":"approved","selected":["tower","gutter","fork"],"runtimePromotion":True}}))
    if old.exists(): shutil.rmtree(old)
    if current.exists(): current.rename(old)
    try: stage.rename(current)
    except OSError:
        if old.exists(): old.rename(current)
        raise
    if old.exists(): shutil.rmtree(old)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story",type=Path,required=True)
    build(Path.cwd(),parser.parse_args().vintage_story)
