"""Motion study for the selected raised transfer shaft and free-running left wheel."""
import argparse
from concurrent.futures import ProcessPoolExecutor
from copy import deepcopy
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.rift_machinery import build as machinery
from graphics.review.managed_package import prepare, publish


REVIEW = Path("generated/rift-support-review")
SPEEDS = [min(54, max(0, min(i-2, 45-i)*6)) for i in range(48)]


def cycle(model):
    """Sample accelerated shaft motion and independent needle travel in the same rig."""
    clip = deepcopy(model["animations"][0])
    clip["code"] = "drive-check"
    clip["name"] = "Forward and stop"
    clip["quantityframes"] = len(SPEEDS)
    keys = clip["keyframes"]
    per_turn = keys[-1]["elements"]
    keys.clear()
    turns = 0
    for i, rpm in enumerate(SPEEDS):
        if i:
            turns += (SPEEDS[i-1]+rpm)/2 * .05 / 60 / 4
        pose = {name: {"rotationZ": turns*part["rotationZ"]} for name, part in per_turn.items()}
        pose["dial-spindle"]["rotationZ"] = 126*rpm/120
        keys.append({"frame": i, "elements": pose})
    model["animations"].append(clip)


def shoot(job):
    repo, game, folder, batch = job
    args = ["--model", str(folder/"ring.shape.json"), "--mod", str(repo), "--vintage-story", str(game),
            "--background", "282d32", "--strict-textures", "--light-direction", ".65,.9,-1",
            "--size", "600x510", "--orthographic", "--orthographic-scale", "2.32"]
    if batch is None:
        args += ["--views", "isometric,front,back,left,right,top", "--output", str(folder/"fixed-render-ring")]
    else:
        args += ["--views", "isometric", "--orbit=165,10,8,1,.95,.42", "--animation", "drive-check",
                 "--frames", f"{batch}-{batch+11}", "--output", str(folder/f"motion-{batch}")]
    return run(build_parser().parse_args(args), repo)


def build(repo, game):
    stage, current, old = prepare(repo, REVIEW)
    folder = stage/"raised"
    folder.mkdir()
    model = next(shape for shape in machinery().outputs.values() if shape.id == "rift-generator")
    document = compile_shape(model)
    cycle(document)
    (folder/"ring.shape.json").write_bytes(json_bytes(document))
    jobs = [(repo, game, folder, n) for n in (None, 0, 12, 24, 36)]
    with ProcessPoolExecutor(max_workers=3) as pool:
        views, *batches = list(pool.map(shoot, jobs))
    sheet = Image.new("RGB", (1200, 510), "#282d32")
    for i, view in enumerate(views[1:3]):
        with Image.open(view) as original:
            sheet.paste(original, (i*600, 0))
    sheet.save(stage/"supports.png")
    files = [file for batch in batches for file in batch]
    frames = []
    font = ImageFont.load_default(size=20)
    # Reverse the actual poses. A given shaft speed has the same reading in either direction.
    for direction, order in (("Clockwise", range(len(files))), ("Anticlockwise", reversed(range(len(files))))):
        for i in order:
            with Image.open(files[i]) as original:
                frame = original.convert("RGB")
            label = direction if SPEEDS[i] else "Stopped"
            draw = ImageDraw.Draw(frame)
            draw.text((18, 12), label, font=font, fill="#e9dcc6")
            draw.text((582, 12), f"{SPEEDS[i]} RPM", font=font, fill="#c1dfd2", anchor="ra")
            frames.append(frame)
    frames[0].save(stage/"drive.gif", save_all=True, append_images=frames[1:], duration=50, loop=0)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/rift_support.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": ["raised"], "states": ["ring"], "animations": ["run", "drive-check"],
        "decision": {"status": "approved", "candidate": "raised", "runtimePromotion": False}
    }))
    (stage/"README.md").write_text(
        "# Raised drive\n\nThe raised transfer exposes both meshes and leaves the gauge readable. "
        "Two iron stands carry the loose left wheel. Bronze shoes limit sideways travel while two rollers "
        "carry the weight. The view isolates the mechanism without the shader. "
        "The dial sweeps 21 degrees for every 20 RPM in either direction.\n", encoding="utf-8")
    publish(stage, current, old)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", type=Path, required=True)
    build(Path.cwd(), parser.parse_args().vintage_story)
