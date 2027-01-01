"""Two-block branch clutch with opposed climbing journals, shown along each axis."""
import argparse
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.model import ModelPackage
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.timber_drives import guided
from graphics.models.parts.workshop_finish import finish
from graphics.review.managed_package import prepare, publish, publish_ready

REVIEW = Path("generated/roller-guides-review")


def shoot(job):
    repo,game,folder,mode,start = job
    scale,orbit,size = {
        "side":("1.20","90,4,10,.5,.5,1","680x370"),
        "end":("1.04","180,0,10,.5,.55,1","456x448"),
        "over":("1.18","90,87,10,.5,.5,1","680x370"),
        "whole":("1.58","132,20,10,.5,.5,1","600x448"),
        "fixed":("2.22",None,"512x512")}[mode]
    args = ["--model",str(folder/"machine.shape.json"),"--mod",str(repo),"--vintage-story",str(game),
            "--strict-textures","--size",size,"--background","30363b","--light-direction",".65,.9,-1",
            "--orthographic","--orthographic-scale",scale,"--output",str(folder/(mode+str(start)))]
    if not orbit:
        args += ["--views","isometric,front,back,left,right,top"]
    else:
        args += ["--views","isometric","--orbit",orbit,"--animation","run",
                 "--frames",",".join(str(n) for n in range(start,start+16,2))]
    return run(build_parser().parse_args(args),repo)


def build(repo,game):
    stage,current,old = prepare(repo,REVIEW)
    folder = stage/"roller"
    folder.mkdir()
    pkg = ModelPackage("roller_guides")
    pkg.shape(guided(),"machine.shape.json")
    doc = compile_shape(next(iter(finish(pkg).outputs.values())))
    (folder/"machine.shape.json").write_bytes(json_bytes(doc))
    jobs = [(repo,game,folder,"fixed",-1)]
    jobs.extend((repo,game,folder,mode,n) for mode in ("side","end","over","whole") for n in range(0,64,16))
    clips = {}
    with ProcessPoolExecutor(max_workers=5) as pool:
        for job,files in zip(jobs,pool.map(shoot,jobs)):
            if job[-1]<0:
                continue
            frames = clips.setdefault(job[3],[])
            for path in files:
                with Image.open(path) as shot:
                    frames.append(shot.convert("RGB"))
    film = []
    for i in range(32):
        panel = Image.new("RGB",(1172,896),"#161e21")
        pen = ImageDraw.Draw(panel)
        def label(x,y,value,size=19,colour="#c4d6ce"):
            pen.text((x,y),value,font=ImageFont.load_default(size=size),fill=colour)
        label(22,14,"01   /   Two separate drum axles",23,"#edd3a9")
        label(720,14,"02   /   The sloping guides",23,"#edd3a9")
        panel.paste(clips["side"][i],(12,56))
        panel.paste(clips["end"][i],(704,56))
        label(22,442,"03   /   One roller joins the drums",23,"#edd3a9")
        panel.paste(clips["over"][i],(12,482))
        panel.paste(clips["whole"][i].resize((456,340),Image.Resampling.LANCZOS),(704,513))
        text = ("The top roller turns the second drum. Both axles run together." if i<8 else
                "The branch stops. The drums push opposite ends of the top roller sideways." if i<14 else
                "Both ends ride up the slopes. The input spins clear of the branch." if i<=17 else
                "The stone weights bring the roller back down for another try." if i<24 else
                "The branch can move again. Both drums turn together.")
        label(20,862,text,21,"#f1dab6")
        film.append(panel)
    film[16].save(stage/"released.png")
    film[0].save(stage/"engaged.png")
    times = [155]*32
    for i in (0,8,16,24):
        times[i] = 780
    film[0].save(stage/"guide.gif",save_all=True,append_images=film[1:],duration=times,loop=0)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/roller_guides.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":["roller"],"states":["machine"],"animations":["run"],
        "decision":{"status":"approved","candidate":["roller"],"runtimePromotion":True}}))
    (stage/"README.md").write_text(
        "# Guided roller\n\nThe two lower shafts stop short of one another. Each carries a leather drum. "
        "A single iron spindle connects the two upper wooden rollers. Stone weights hold them down. "
        "Under a jam, opposed forces turn the spindle across the bed. The bronze bushes ride up the "
        "iron-faced slopes, clearing both drums. Gravity returns the weights for the next attempt. "
        "The animation slows down the lift to show the motion. "
        "The frame is oak. Iron faces protect the wood against repeated sliding and impact.\n",encoding="utf-8")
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
