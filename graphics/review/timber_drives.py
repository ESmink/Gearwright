"""Readable, low-tech alternatives to enclosed drums and springs."""
import argparse
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.model import ModelPackage
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.timber_drives import belt, guided
from graphics.models.parts.workshop_finish import finish
from graphics.review.managed_package import prepare, publish, publish_ready


REVIEW = Path("generated/timber-drives-review")


def shoot(job):
    repo,game,folder,mode,start = job
    tag = "fixed-render-machine" if start<0 else mode+str(start)
    args = ["--model",str(folder/"machine.shape.json"),"--mod",str(repo),"--vintage-story",str(game),
            "--strict-textures","--size","520x464","--background","30363b","--light-direction",".65,.9,-1",
            "--orthographic","--orthographic-scale","2.14","--output",str(folder/tag)]
    if start<0:
        args += ["--views","isometric,front,back,left,right,top"]
    else:
        orbit = "121,15,10,.5,.5,1" if folder.name=="roller" else "162,19,10,1,.5,.5"
        args += ["--views","isometric","--orbit",orbit,"--animation",mode,
                 "--frames",",".join(str(n) for n in range(start,start+16,2))]
    return run(build_parser().parse_args(args),repo)


def build(repo,game):
    stage,current,old = prepare(repo,REVIEW)
    jobs = []
    for name,make in (("roller",guided),("belt",belt)):
        folder = stage/name
        folder.mkdir()
        pkg = ModelPackage("timber_drives")
        pkg.shape(make(),"machine.shape.json")
        doc = compile_shape(next(iter(finish(pkg).outputs.values())))
        (folder/"machine.shape.json").write_bytes(json_bytes(doc))
        jobs.append((repo,game,folder,"run",-1))
        jobs.extend((repo,game,folder,"run",n) for n in range(0,64,16))
    clips = {}
    with ProcessPoolExecutor(max_workers=4) as pool:
        for job,files in zip(jobs,pool.map(shoot,jobs)):
            if job[-1]<0:
                continue
            frames = clips.setdefault((job[2].name,job[3]),[])
            for path in files:
                with Image.open(path) as shot:
                    frames.append(shot.convert("RGB"))
    for (name,mode),frames in clips.items():
        frames[0].save(stage/name/(mode+".gif"),save_all=True,append_images=frames[1:],duration=134,loop=0)
    def label(draw,x,y,value,size=19,colour="#c4d6ce"):
        draw.text((x,y),value,font=ImageFont.load_default(size=size),fill=colour)
    film = []
    for i,(left,right) in enumerate(zip(clips["roller","run"],clips["belt","run"])):
        panel = Image.new("RGB",(1076,624),"#161e21")
        pen = ImageDraw.Draw(panel)
        panel.paste(left,(12,65))
        panel.paste(right,(544,65))
        label(pen,26,17,"Guided roller   /   branch priority",26,"#edd3a9")
        label(pen,557,17,"Leather belt   /   power sharing",26,"#edd3a9")
        trip = "Branch running" if i<8 else "Lifting clear" if i<10 else "Branch stopped, main shaft turning" if i<=22 else "Trying again" if i<24 else "Drive restored"
        lead = "Right shaft leads" if i<8 or i>24 else "Left shaft leads" if i not in (8,24) else "Shaft speeds meet"
        label(pen,26,543,trip,21)
        label(pen,557,543,lead,21)
        label(pen,26,580,"Watch the gap under the top roller.",18,"#b7b2a8")
        label(pen,557,580,"Watch the stitches pass over the pulleys.",18,"#b7b2a8")
        film.append(panel)
    film[14].save(stage/"comparison.png")
    film[0].save(stage/"comparison.gif",save_all=True,append_images=film[1:],duration=134,loop=0)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/timber_drives.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":["roller","belt"],"states":["machine"],"animations":["run"],
        "decision":{"status":"approved","candidate":["roller","belt"],"runtimePromotion":True}}))
    (stage/"README.md").write_text(
        "# Timber drives\n\nThe roller runs inline over two blocks. The belt spans two adjacent parallel shafts. Oak carries the load. "
        "Bronze bushes line the small journals where bare wood would wear loose. Iron straps bind the feet.\n\n"
        "The upper shaft bridges two independent leather drums. Opposing forces at a stalled branch "
        "skew it across the bed. The journals climb the guides and release the load. "
        "Wrench settings let a branch drop out early when power runs short.\n\n"
        "Straight spans meet equal pulleys at the tangents. One lap of a lace corresponds to two turns "
        "at equal speed. The shafts run in pairs of bronze bushes, with stops inboard.\n",encoding="utf-8")
    publish(stage,current,old)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--vintage-story",type=Path,required=True)
    parser.add_argument("--publish-ready",action="store_true")
    args = parser.parse_args()
    if args.publish_ready:
        publish_ready(Path.cwd(),REVIEW)
    else:
        build(Path.cwd(),args.vintage_story)
