"""Approved standing-ring generator and A1 steam fork."""

import argparse
import json
import math
import shutil
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from gearwright_graphics.raster import Camera, _camera_points, _project
from graphics.models.rift_machinery import CENTRE, PITCH, PINION, generator, new_model, stabilizer


REVIEW = Path("generated/rift-machinery-review")
HEAD = "tip-jets"
VIEWS = "isometric,front,back,left,right,top"


def aperture_preview(folder, state):
    """Approximate the native after-blit pass for the orthographic reviewer."""
    if state in ("idle", "breached"):
        return folder/"isometric.png"
    source = np.array(Image.open(folder/"isometric.png").convert("RGB"), dtype=float)
    height, width = source.shape[:2]
    entry = json.loads((folder/"manifest.json").read_text())["camera"][0]
    camera = Camera(entry["position"],entry["target"],width,height,orthographic=True,
                    orthographic_scale=entry["orthographicScale"])
    radius = {"forming":.24,"decaying":.36,"unstable":.55}.get(state,.52)
    center = np.array([CENTRE,CENTRE,6.35])/16
    points = np.array([center, center+[radius,0,0], center+[0,radius,0]])
    pixels,_ = _project(_camera_points(points,camera),camera)
    y,x = np.indices((height,width))
    plane = np.linalg.inv((pixels[1:]-pixels[0]).T)
    u,v = plane @ (np.stack([x,y]).reshape(2,-1) - pixels[0,:,None])
    angle = np.arctan2(v,u).reshape(height,width)
    distance = np.hypot(u,v).reshape(height,width)
    # The game uses moving noise, fog and a depth texture. The still shows one
    # representative phase over real pixels of a fork on the far side.
    spoke = np.sin(19*angle + 2*np.sin(8*angle)) + .5*np.sin(43*angle)
    edge = .77 + .08*np.sin(6*angle) + .095*spoke
    mask = np.clip((edge-distance)*4,0,1)[...,None]
    waviness = np.sin(x*.088+y*.045)+.4*np.cos(y*.19-x*.014)
    offset = np.rint(waviness*height*.011).astype(int)
    view = source[np.clip(y+offset,0,height-1),np.clip(x+offset,0,width-1)]
    light = view @ [.32,.58,.10]
    rust = light[...,None]*[.58,.30,.16] + np.array([17,4,1])
    rust *= np.clip(1 + .40*spoke[...,None]*distance[...,None],.4,2)
    result = source*(1-mask) + rust*mask
    out = folder/"aperture.png"
    Image.fromarray(np.clip(result,0,255).astype(np.uint8)).save(out)
    return out


def capture(repo, game, folder, state, root, *, scale, target, azimuth=155, altitude=19,
            views="isometric", size=(400,320)):
    folder.mkdir(parents=True,exist_ok=True)
    source = folder/(state+".shape.json")
    source.write_bytes(json_bytes(compile_shape(root.shape)))
    output = folder/("fixed-render-"+state)
    target_text = ",".join(str(v) for v in target)
    run(build_parser().parse_args(["--model",str(source),"--vintage-story",str(game),"--mod",str(repo),
        "--views",views,"--size",f"{size[0]}x{size[1]}","--orthographic","--orthographic-scale",str(scale),
        "--orbit",f"{azimuth},{altitude},8,{target_text}","--light-direction",".65,.9,-1",
        "--background","282d32","--strict-textures","--output",str(output)]),repo)
    return output


def vapor(folder):
    # Review-only particles drawn from the actual outlet centres and orientations.
    with Image.open(folder/"isometric.png") as original:
        still = original.convert("RGBA")
    entry=json.loads((folder/"manifest.json").read_text())["camera"][0]
    camera=Camera(entry["position"],entry["target"],*still.size,orthographic=True,orthographic_scale=entry["orthographicScale"])
    fog=Image.new("RGBA",still.size)
    draw=ImageDraw.Draw(fog)
    jets=[((8+s*4.47,19.95,8+s*2.16),(0,s)) for s in (-1,1)]
    for index,(origin,(dx,dz)) in enumerate(jets):
        for n in range(15):
            age=n/15
            x,y,z=origin
            pos=np.array([[x+dx*age*7+.25*math.sin(5*age+index),y+age**1.7*3.5,z+dz*age*7]])/16
            point,_=_project(_camera_points(pos,camera),camera)
            px,py=point[0]
            r=1+3.4*age
            draw.ellipse((px-r,py-r,px+r,py+r),fill=(215,231,232,int(100*(1-age)**1.4)))
    Image.alpha_composite(still,fog).convert("RGB").save(folder/"working.png")


def build(repo, game):
    repo=repo.resolve()
    base=repo/REVIEW
    stage,current,old=(base/n for n in (".current-build","current",".current-old"))
    if any(p.resolve()!=base/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected rift review destination")
    if old.exists() and not current.exists(): old.rename(current)
    if stage.exists(): shutil.rmtree(stage)
    stage.mkdir(parents=True)
    preview={}
    for state in ("idle","forming","stable","decaying","unstable","breached"):
        root=new_model("standing-ring-"+state)
        generator(root,state,animated=state=="stable")
        out=capture(repo,game,stage/"standing-ring",state,root,scale=2.45,target=(1,.96,.46),
                    views=VIEWS if state=="stable" else "isometric")
        preview[state]=aperture_preview(out,state)
    for state in ("running","cutaway","idle"):
        root=new_model(HEAD+"-"+state)
        stabilizer(root,cutaway=state=="cutaway",animated=state=="running",running=state!="idle")
        out=capture(repo,game,stage/HEAD,state,root,scale=1.86,target=(.5,.70,.50),
                    views=VIEWS if state=="running" else "isometric")
        if state=="running":
            vapor(out)
            preview[HEAD]=out/"working.png"
    chamber=new_model("four-stabilizer-installation")
    generator(chamber,"stable")
    for i,(x,z) in enumerate(((-16,-16),(32,-16),(-16,16),(32,16))):
        stabilizer(chamber.joint(f"stabilizer-{i}",(x,0,z)))
    installation = capture(repo,game,stage/"installation","four-forks",chamber,scale=4.75,target=(1,.61,.44),
                           altitude=32,azimuth=151,size=(780,510))
    aperture_preview(installation,"stable")
    scene = new_model("view-through-ring")
    generator(scene,"idle")
    stabilizer(scene.joint("far-fork",(5,-2,20)))
    for i in range(10):
        scene.box(f"beam-{i}",(-6,i*4,41),(43,i*4+3.85,42),"oak")
    for x in (4,30):
        scene.box(f"post-{x}",(x,0,38),(x+2,40,41),"iron")
    scene.box("floor",(-5,-1,-5),(45,0,42),"stone")
    view = capture(repo,game,stage/"installation","window",scene,scale=2.16,target=(1.03,.95,.4),
                   altitude=5,azimuth=175,size=(560,490))
    with Image.open(view/"isometric.png") as idle, Image.open(aperture_preview(view,"stable")) as live:
        pair = Image.new("RGB",(1120,534),"#282d32")
        draw = ImageDraw.Draw(pair)
        for i,(title,picture) in enumerate((("Drive stopped",idle),("Open ring   /   CPU preview",live))):
            draw.text((i*560+18,10),title,font=ImageFont.load_default(size=20),fill="#f3e8d2")
            pair.paste(picture,(i*560,44))
        pair.save(stage/"window.png")
    sheet=Image.new("RGB",(800,367),"#282d32")
    draw=ImageDraw.Draw(sheet)
    font=ImageFont.load_default(size=20)
    for i,(key,title) in enumerate((("stable","A   Standing-ring generator"),
                                    (HEAD,"A1   Fork with tip jets"))):
        with Image.open(preview[key]) as im: sheet.paste(im,(i*400,40))
        draw.text((i*400+18,12),title,font=font,fill="#f3e8d2")
    sheet.save(stage/"comparison.png")
    states=Image.new("RGB",(1200,220),"#282d32")
    labels=ImageDraw.Draw(states)
    for i,(key,title) in enumerate((("idle","Stopped"),("forming","Opening"),("stable","Contained"),
                                    ("decaying","Coasting down"),("unstable","Unstable"),("breached","Breached"))):
        with Image.open(preview[key]) as im: states.paste(im.resize((200,160),Image.Resampling.LANCZOS),(i*200,43))
        labels.text((i*200+15,13),title,font=ImageFont.load_default(size=17),fill="#f3e8d2")
    states.save(stage/"generator-states.png")
    (stage/".gearwright-review.json").write_bytes(json_bytes({"version":1,"source":"graphics/review/rift_machinery.py",
        "managedPath":(REVIEW/"current").as_posix(),"candidates":["standing-ring",HEAD],
        "states":["idle","forming","stable","decaying","unstable","breached","running","cutaway"],"animations":["run"],
        "decision":{"status":"approved","candidate":"A1","basis":"Standing ring and A1 tip jets","runtimePromotion":True}}))
    (stage/"README.md").write_text(
        "# Rift machinery\n\nThe copper ring surrounds a live view through the game’s rift shader. Its rear axle turns an eight-tooth bronze pinion against a 32-tooth iron rim. Two journalled rollers support the back of the ring. Copper faces the aperture; iron carries the teeth and radial load.\n\n"
        "A1 ducts steam through the hollow rotating spindle and up the fork. Opposite tangential outlets turn the head and release steam at tip height.\n\n"
        "The cutaway views expose the steam path. The installation view shows four A1 stabilizers around one generator. The particle trails illustrate exhaust direction. The window comparison approximates refraction on the CPU. The game samples its live color and depth buffers.\n",encoding="utf-8")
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
