"""Design A with a working pendulum brake beneath the Jonas comparator."""
import argparse
import math
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont
from gearwright_graphics.assets import AssetResolver, permissive_json
from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.review.opening_bloomery import sheet


REVIEW = Path("generated/jonas-manufacture-review")
from graphics.models.jonas_manufacture import COMPARATOR, CYCLE_END, DISC_RATIO, model, spindle_turns


def spindle_pivots(elements, targets):
    """Keep the original teeth and put each motion on the centre of its shaft."""
    for i, element in enumerate(elements):
        if element["name"] not in targets:
            spindle_pivots(element.get("children", []), targets)
            continue
        axis = element["rotationOrigin"]
        for field in ("from", "to", "rotationOrigin"):
            element[field] = [v-c for v, c in zip(element[field], axis)]
        elements[i] = {"name": "sample-"+element["name"], "from": axis, "to": axis,
                       "rotationOrigin": axis, "children": [element]}


def sample(doc, resolver, gearbox, pivot, rotation):
    """Fit the installed game's item about its ground-storage centre."""
    name = "gearbox01" if gearbox else "oscillator01"
    asset = resolver.shape("game:item/jonas/frames/"+name)
    native = permissive_json(asset.read(), asset.logical)
    for key, path in native["textures"].items():
        doc["textures"][key] = path if ":" in path else "game:"+path
    if gearbox:
        # Preserve the vanilla gear train's counter-rotation and the friction wheel ratio.
        spinning = next(a for a in native["animations"] if a["code"]=="running")
        final = spinning["keyframes"][-1]["elements"]
        spindle_pivots(native["elements"], set(final))
        for key in doc["animations"][0]["keyframes"]:
            turns = -spindle_turns(key["frame"], True)*DISC_RATIO
            for gear, angle in final.items():
                key["elements"]["sample-"+gear] = {"rotationY": 2*angle["rotationY"]*turns,
                                                   "rotShortestDistanceY": True}
    else:
        spindle_pivots(native["elements"], {"GearA1", "GearA5"})
        for key in doc["animations"][0]["keyframes"]:
            turns = spindle_turns(key["frame"])
            rock = 48*math.sin(math.tau*turns)
            for gear, angle in (("GearA1", rock), ("GearA5", -2*rock)):
                key["elements"]["sample-"+gear] = {"rotationZ": angle}
    group = {"name": "native-"+name, "from": list(pivot), "to": list(pivot),
             "rotationOrigin": list(pivot), "rotationY": rotation[1], "children": [
                 {"name": "centre-work", "from": [-8, 0, -8], "to": [-8, 0, -8], "children": native["elements"]}]}
    doc["elements"].append(group)


def mechanism(state):
    shape, center, rotate = model(state)
    return compile_shape(shape), center, rotate


def photos(repo, game, folder, state, frames, name, *, detail=False, elevations=False):
    target = "1.08,.94,.50" if detail else "1,.82,.50"
    args = ["--model", str(folder/(state+".shape.json")), "--mod", str(repo), "--vintage-story", str(game),
            "--strict-textures", "--light-direction=.38,.80,-.70", "--background", "272D31",
            "--orthographic", "--size", "650x472", "--orthographic-scale", "1.04" if detail else "2.23",
            "--animation", "prove", "--frames", ",".join(str(f) for f in frames),
            "--output", str(folder/name)]
    if elevations:
        args += ["--views", "front,back,left,right,top", "--camera-target", target]
    else:
        args += ["--views", "isometric", "--orbit", ("195,23,8," if detail else "150,13,8,")+target]
    return run(build_parser().parse_args(args), repo)


def preview_clip(paths, stage, state):
    frames = []
    labels = ((12, "Clamp the work"), (28, "Spin up"), (56, "Apply the test load"),
              (74, "Check the timing"), (86, "Unload the brake"), (97, "Release the part"))
    font = ImageFont.load_default(size=17)
    for n, path in enumerate(paths):
        with Image.open(path) as source:
            frame = Image.new("RGB", (source.width, source.height+38), "#1A2024")
            frame.paste(source.convert("RGB"), (0, 38))
        caption = next(label for limit, label in labels if 2*n<limit)
        draw = ImageDraw.Draw(frame)
        draw.text((14, 8), state.capitalize()+"   /   "+caption, fill="#F2D7A9", font=font)
        frames.append(frame)
    frames[0].save(stage/(state+"-cycle.gif"), save_all=True, append_images=frames[1:],
                   duration=[80]*len(frames[:-1])+[650], loop=0, disposal=2)


def render(repo, game, stage):
    resolver = AssetResolver([game])
    folder = stage/COMPARATOR
    folder.mkdir()
    shots = []
    for state in ("oscillator", "gearbox", "uncovered"):
        doc, center, rotate = mechanism(state)
        sample(doc, resolver, state=="gearbox", center, rotate)
        (folder/(state+".shape.json")).write_bytes(json_bytes(doc))
    for state in ("oscillator", "gearbox", "uncovered"):
        if state=="uncovered":
            photos(repo, game, folder, state, [38], "elevations", elevations=True)
            continue
        paths = photos(repo, game, folder, state, range(0, CYCLE_END+1, 2), "cycle-"+state)
        preview_clip(paths, stage, state)
        detail = photos(repo, game, folder, state, [38], "fixture-"+state, detail=True)
        shots.append([(state.capitalize()+" under load", paths[19]), ("Fixture detail", detail[0])])
    sheet(stage/"comparison.png", shots, 540, 392)


BRIEF = """# Jonas manufacture

## A · Clockmaker’s comparator

The two-block bench holds the work between the drive and a brake drum. The shallow drawers below hold reusable patterns. Beside them, a hanging stack of iron weights shows the torque on the work. Friction between the drum and its wooden lining lifts the weight. Gravity returns it when the shaft stops. The link passes through a slot in the bench.

The proposed starting recipes use craftable patterns and metal blanks to make the vanilla oscillator and gearbox for the Pneumatic Smart Receiver. The bench and patterns need no salvaged Jonas parts. Side-shaft rotation drives the fixture. The jeweled hand follows a nearby stable rift and the iron hand shows the work.

Both clips use the installed game's item shapes. Frames 0–12 close the vise, 12–24 bring up the spindle, and 24–74 test the work. The hands settle into phase while the brake is loaded. From 74–86 the spindle coasts down and the weight returns. By 96 the vise is open again.

The iron pinion meshes with a bronze wheel. Bronze bushes carry the shaft loads, oak provides a replaceable brake lining, and the walnut trestle supports the pattern chest and machine bed.
"""


def build(repo, game):
    repo = repo.resolve()
    base = repo/REVIEW
    stage, current, old = (base/n for n in (".current-build", "current", ".current-old"))
    if any(p.resolve()!=repo/REVIEW/p.name for p in (stage, current, old)):
        raise ValueError("Unexpected Jonas review destination")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    render(repo, game, stage)
    (stage/"README.md").write_text(BRIEF, encoding="utf-8")
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/jonas_manufacture.py",
        "managedPath": (REVIEW/"current").as_posix(), "candidates": [COMPARATOR],
        "states": ["oscillator", "gearbox", "uncovered"], "animations": ["prove"],
        "decision": {"status": "approved", "base": "A", "runtimePromotion": True}}))
    if old.exists():
        shutil.rmtree(old)
    if current.exists():
        current.rename(old)
    try:
        stage.rename(current)
    except OSError:
        if old.exists():
            old.rename(current)
        raise
    if old.exists():
        shutil.rmtree(old)
    return current


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", type=Path, required=True)
    build(Path.cwd(), parser.parse_args().vintage_story)
