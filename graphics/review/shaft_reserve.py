"""Approved floor and ceiling mounts of the large flywheel."""
import argparse
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.large_flywheel import build as models
from graphics.review.managed_package import prepare, publish, publish_ready


REVIEW = Path("generated/shaft-reserve-review")


def shoot(job):
    repo,game,folder,mode = job
    orbit = "158,11,10,.5,.5,.5"
    scale = "5.78"
    if mode == "alarm":
        orbit = "177,4,10,1.15,1.06,.08"
        scale = "1.84"
    args = ["--model", str(folder/"wheel.shape.json"), "--mod", str(repo), "--vintage-story", str(game),
            "--background","232a30","--strict-textures","--light-direction",".65,.88,-1",
            "--orthographic","--orthographic-scale",scale,"--output",str(folder/(mode+"-wheel"))]
    if mode == "fixed-render":
        args += ["--views","isometric,front,back,left,right,top","--size","420x420"]
    else:
        args += ["--views","isometric","--orbit",orbit,"--size","670x630"]
        if mode == "alarm":
            args += ["--animation","run","--frames","60,61,62,63,0,1,2,3,4"]
        elif mode == "motion":
            args += ["--animation","run","--frames",",".join(str(i) for i in range(0,64,2))]
    return run(build_parser().parse_args(args), repo)



def build(repo,game):
    stage,current,old = prepare(repo,REVIEW)
    jobs = []
    for group,shape in zip(("A","B"),models().outputs.values()):
        folder = stage/group
        folder.mkdir()
        (folder/"wheel.shape.json").write_bytes(json_bytes(compile_shape(shape)))
        jobs.extend((repo,game,folder,mode) for mode in ("fixed-render","motion","alarm"))
    with ProcessPoolExecutor(max_workers=4) as pool:
        for (_,_,folder,mode),paths in zip(jobs,pool.map(shoot,jobs)):
            if mode=="fixed-render":
                continue
            frames = []
            for path in paths:
                with Image.open(path) as original:
                    frames.append(original.convert("RGB"))
            alarm = mode=="alarm"
            name = "striker" if alarm else "wheel"
            frames[0].save(folder/(name+".gif"),save_all=True,append_images=frames[1:],
                           duration=[500,130,130,130,160,130,130,130,500] if alarm else 90,loop=0)
    film = []
    for i in range(0,64,2):
        frame = Image.new("RGB",(1072,560),"#161e21")
        pen = ImageDraw.Draw(frame)
        for group,x,title in (("A",10,"Floor stands"),("B",542,"Ceiling hangers")):
            with Image.open(stage/group/"motion-wheel"/f"isometric-run-{i}.png") as shot:
                frame.paste(shot.resize((520,489),Image.Resampling.LANCZOS),(x,60))
            pen.text((x+15,14),title,font=ImageFont.load_default(size=25),fill="#ead6ad")
        film.append(frame)
    film[0].save(stage/"comparison.png")
    film[0].save(stage/"wheels.gif",save_all=True,append_images=film[1:],duration=90,loop=0)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/shaft_reserve.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":["A","B"],"states":["wheel"],"animations":["run","clear"],
        "decision":{"status":"approved","candidate":["A","B"],"runtimePromotion":True}}))
    (stage/"README.md").write_text(
        "# Large flywheel\n\nA rests on the floor. Forked oak spokes spread the load into twelve iron shoes. "
        "B uses six swept iron webs, a head beam and hangers to clear the floor. "
        "Both shafts run in flanged bronze bushes between opposed trestles. "
        "Iron adds mass and takes hoop tension. A sliding weight on the hub trips a brass bell "
        "once per revolution below the chosen speed. The clear clip shows the outward position.\n",encoding="utf-8")
    publish(stage,current,old)


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story",type=Path,required=True)
    parser.add_argument("--publish-ready",action="store_true",
                        help="Retry the final rename if an open preview blocked publication.")
    args = parser.parse_args()
    if args.publish_ready:
        publish_ready(Path.cwd(),REVIEW)
    else:
        build(Path.cwd(),args.vintage_story)
