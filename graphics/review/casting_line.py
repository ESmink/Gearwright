"""Tap and mold-bridge motion studies for the automatic casting gutter."""
import argparse
import math
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.model import ModelPackage, animate
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models import crucible_foundry as kiln
from graphics.models.parts.steam_workshop import new_model
from graphics.models.parts.workshop_finish import finish
from graphics.review.crucible_foundry import SIDES
from graphics.models.parts.casting_line import fire, valve
from graphics.review.managed_package import prepare, publish
from graphics.review.steam_workshop import place_reference

REVIEW = Path("generated/casting-line-review")


def study(game):
    root=new_model("casting-line")
    kiln.materials(root)
    kiln.tower(root, bare=True)
    drive,gate=valve(root)
    flames=fire(root)
    wet=root.joint("liquid",(0,0,0))
    wet.box("spout",(15.96,6.56,6.96),(18.91,6.89,9.04),"hot",glow=235)
    wet.box("spill",(18.87,5.82,7.04),(19.26,6.88,8.96),"hot",glow=225)
    refs=[]
    for index in (1,2):
        trough=root.joint(f"gutter-{index}",(16*index,0,0))
        kiln.body(trough)
        pool=wet.joint(f"gutter-{index}",(16*index,0,0))
        pool.box("well",(5.72,5.55,5.72),(10.28,5.80,10.28),"hot",glow=180)
        for name,rotation in SIDES.items():
            end=trough.joint(name,(8,0,8),(0,rotation,0))
            if name=="south" or (index==2 and name=="east"):
                end.box("cap",(-2.95,5.55,-2.95),(2.16,7.14,-2.16),"refractory")
                continue
            kiln.bed(end,sectional=True)
            flow=pool.joint(name,(8,0,8),(0,rotation,0))
            flow.box("stream",(-1.82,5.55,-8),(1.82,5.80,-2.28),"hot",glow=180)
            if name!="north":
                continue
            kiln.gate(end,False,False)
            kiln.lip(end,False)
            kiln.lip(flow,True)
        refs.append(("clay/mold/ingot",f"mold-{index}",[16*index,0,-16]))
    motion=animate(root.shape,"Open and pour","pour",32,version=1,
                   on_activity_stopped="Stop",on_animation_end="Hold")
    for i in range(32):
        f=max(0,min(1,(i-2)/8,(29-i)/8))
        f=f*f*(3-2*f)
        motion.keyframe(i,drive.parent,rotationZ=37-89*f)
        motion.keyframe(i,gate.parent,offsetY=1.82*f)
        motion.keyframe(i,wet.parent,offsetY=0 if f>.43 else -50)
        for j,flame in enumerate(flames):
            t=math.tau*i/32
            motion.keyframe(i,flame.parent,offsetY=.67*math.sin(4*t+j*2)+.38*math.cos(7*t+j*1.2)+.06)
    root.shape.add_animation(motion.build())
    pack=ModelPackage("crucible_foundry")
    pack.shape(root.shape,"study.shape.json")
    doc=compile_shape(next(iter(finish(pack).outputs.values())))
    for asset,name,pos in refs:
        if name.startswith("mold"):
            place_reference(doc,game,asset,name,pos)
    doc["textures"].update({"floor":"game:block/clay/hardened/fire","other":"game:block/clay/hardened/fire"})
    return doc


def shoot(job):
    root,game,folder,start=job
    args=["--model",str(folder/"study.shape.json"),"--mod",str(root),"--vintage-story",str(game),
          "--views","isometric","--orbit","146,23,9,1.43,.82,.02","--strict-textures","--size","618x490",
          "--background","282d32","--light-direction",".65,.9,-1","--orthographic","--orthographic-scale","3.08",
          "--animation","pour","--frames",",".join(str(n) for n in range(start,start+8)),
          "--output",str(folder/f"motion-{start}")]
    return run(build_parser().parse_args(args),root)


def build(root,game):
    stage,current,old=prepare(root,REVIEW)
    jobs=[]
    for letter in ("B",):
        folder=stage/letter
        folder.mkdir()
        (folder/"study.shape.json").write_bytes(json_bytes(study(game)))
        jobs.extend((root,game,folder,n) for n in range(0,32,8))
    clips={"B":[]}
    with ProcessPoolExecutor(max_workers=4) as pool:
        for job,files in zip(jobs,pool.map(shoot,jobs)):
            for path in files:
                with Image.open(path) as im:
                    clips[job[2].name].append(im.convert("RGB"))
    frames=clips["B"]
    frames[15].save(stage/"comparison.png")
    frames[0].save(stage/"comparison.gif",save_all=True,append_images=frames[1:],duration=95,loop=0)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/casting_line.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":["B"],"animations":["pour"],"states":["study"],
        "decision":{"status":"approved","selected":["B"],"runtimePromotion":True}}))
    publish(stage,current,old)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--vintage-story",type=Path,required=True)
    build(Path.cwd(),parser.parse_args().vintage_story)
