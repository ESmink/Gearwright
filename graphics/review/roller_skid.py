"""Approved C reference for the Guided Roller Clutch, driven by example shaft speeds."""
import argparse
from concurrent.futures import ProcessPoolExecutor
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.model import ModelPackage
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.parts.workshop_finish import finish
from graphics.models.timber_drives import guided_skid
from graphics.review.managed_package import prepare, publish, publish_ready

REVIEW = Path("generated/roller-skid-review")
CHOICES = {"C": "Slip in place"}
FPS = 30
COUNT = FPS * 8
INPUT = 180.0  # degrees per second, 30 rpm


def ease(value, start, end):
    x = min(1., max(0., (value - start)/(end - start)))
    return x*x*(3 - 2*x)


def branch(t):
    # Load locks the output, holds it for a failed attempt and finally
    # falls away. Six seconds of lost travel give an exact one-turn loop.
    return INPUT*(1 - ease(t, .30, .70) + ease(t, 5.80, 7.20))


def pressure(t):
    relieved = (ease(t, .80, 1.10) - ease(t, 3., 3.35)
                + ease(t, 3.65, 3.95) - ease(t, 5.45, 5.80))
    return 1 - .90*relieved


def travel(drag):
    # Two equal contacts, each at half the radius of a lower drum. Integrate
    # a shared spindle with inertia. At full grip it approaches the sum of
    # the drum velocities, and clear of both drums only the bearings act.
    speed = -2*INPUT
    for frame in range(COUNT):
        t = (frame+.5)/FPS
        grip = pressure(t)
        rate = 10*grip + drag*(1-grip)
        target = -10*grip*(INPUT+branch(t))/rate
        after = target + (speed-target)*math.exp(-rate/FPS)
        yield branch(t)/FPS, (speed+after)/2/FPS
        speed = after


def cycle():
    # Calibrate bearing drag for a seamless, four-turn reference loop.
    # No phase correction or fixed duration is applied to the live shafts.
    low, high = .5, 3.
    for _ in range(32):
        drag = (low+high)/2
        if sum(step for _, step in travel(drag)) < -4*360:
            low = drag
        else:
            high = drag
    return list(travel(drag))


def shoot(job):
    repo, game, folder, start = job
    fixed = start < 0
    tag = "fixed-render-machine" if fixed else f"motion-{start}"
    params = ["--model", str(folder/"machine.shape.json"), "--vintage-story", str(game),
              "--mod", str(repo), "--output", str(folder/tag), "--strict-textures",
              "--background", "303938", "--light-direction=-.85,1,-.38",
              "--orthographic", "--orthographic-scale", "2.25" if fixed else "1.385",
              "--size", "480x480" if fixed else "560x332", "--animation", "retry"]
    if fixed:
        params += ["--views", "front,back,left,right,top,isometric", "--frames", "0,52,105,192"]
    else:
        params += ["--views", "isometric", "--orbit=-106,9,10,.5,.5,1",
                   "--frames", ",".join(str(f) for f in range(start, start+12))]
    return run(build_parser().parse_args(params), repo)


def phase(t):
    if t < .3 or t >= 7.2:
        return "Both drums turn together"
    if t < .95:
        return "The branch stalls. The roller keeps turning."
    if t < 3 or 3.8 <= t < 5.45:
        return "The leather slips under the roller"
    if t < 3.8:
        return "The roller slips against the blocked drum"
    if t < 5.8:
        return "The load eases"
    return "The branch catches up"


def compare(stage, keys, shots, steps):
    film = []
    fonts = {size: ImageFont.load_default(size=size) for size in (15, 17, 20, 24)}
    for frame in range(COUNT):
        panel = Image.new("RGB", (580*len(keys)+8, 504), "#172222")
        pen = ImageDraw.Draw(panel)

        def label(x, y, caption, size=20, colour="#ead0a4"):
            pen.text((x, y), caption, font=fonts[size], fill=colour)

        for column, key in enumerate(keys):
            x = 14+column*580
            label(x+8, 14, f"{key}    /    {CHOICES[key]}", 24)
            with Image.open(shots[key][frame]) as shot:
                panel.paste(shot, (x, 54))
            label(x+8, 399, phase(frame/FPS), 20, "#e0e9e3")
            # A common rim speed means no slip despite the different radii.
            output, roller = steps[key][frame]
            for i, (name, ratio, colour) in enumerate((
                    ("Input", 1., "#d6b581"), ("Roller", -roller*FPS/(2*INPUT), "#e8d8ae"),
                    ("Branch", output*FPS/INPUT, "#88c9bc"))):
                start = x+8+184*i
                label(start, 441, name, 17, colour)
                pen.rectangle((start, 469, start+165, 475), fill="#394949")
                if ratio > .005:
                    pen.rectangle((start, 469, start+round(166*ratio)-1, 475), fill=colour)
        film.append(panel)
    for frame, tag in ((0, "running"), (52, "comparison"), (105, "skid"), (192, "pickup")):
        film[frame].save(stage/(tag+".png"))
    film[0].save(stage/"comparison.gif", save_all=True, append_images=film[1:],
                 duration=[30, 40, 30]*(COUNT//3), loop=0)


def build(repo, game):
    stage, current, old = prepare(repo, REVIEW)
    jobs = []
    shots = {key: [] for key in CHOICES}
    steps = {key: cycle() for key in CHOICES}
    for key in CHOICES:
        folder = stage/key
        folder.mkdir()
        package = ModelPackage("roller_skid")
        package.shape(guided_skid(INPUT/FPS, steps[key]), "machine.shape.json")
        doc = compile_shape(next(iter(finish(package).outputs.values())))
        (folder/"machine.shape.json").write_bytes(json_bytes(doc))
        jobs.extend((repo, game, folder, n) for n in [*range(0, COUNT, 12), -1])
    with ProcessPoolExecutor(max_workers=7) as pool:
        for (_, _, folder, start), paths in zip(jobs, pool.map(shoot, jobs)):
            if start >= 0:
                shots[folder.name].extend(paths)
    compare(stage, CHOICES, shots, steps)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/roller_skid.py",
        "managedPath": (REVIEW/"current").as_posix(), "candidates": list(CHOICES),
        "states": ["machine"], "animations": ["retry"],
        "decision": {"status": "approved", "candidate": ["C"], "runtimePromotion": True}}))
    (stage/"README.md").write_text(
        "# Guided roller retries\n\n"
        "- C - The roller stays seated. Light rubbing continues between attempts.\n\n"
        "The left drum supplies power at 30 RPM. The right drum stalls, resists a retry and then "
        "accelerates as the load eases. The bars compare surface speeds. When they line up, the roller "
        "turns twice as fast as each drum. The eight second loop illustrates the motion at normal speed.\n\n"
        "The oak shafts sit in paired bronze bushes with inboard collars. Leather drums turn the wooden "
        "rollers on a shared iron spindle. Stone weights and their end nuts retain it. The bronze journals "
        "run on iron wear faces to protect the oak guides against repeated sliding.\n", encoding="utf-8")
    publish(stage, current, old)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--vintage-story", type=Path, required=True)
    parser.add_argument("--publish-ready", action="store_true")
    args = parser.parse_args()
    if args.publish_ready:
        publish_ready(Path.cwd(), REVIEW)
    else:
        build(Path.cwd(), args.vintage_story)
