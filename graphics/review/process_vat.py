"""Model studies for the upright copper vat selected in the farm-processing tech tree."""

import argparse
import hashlib
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.process_vat import vat
from gearwright_graphics.photoshoot import build_parser, run
from graphics.review.pipe_wood_supports import _pipe
from graphics.review.steam_workshop import place_reference


REVIEW = Path("generated/process-vat-review")
OPTIONS = {"a2-headstock": "Rear axle and paddle spindle"}


def build_review(root, game):
    base = root.resolve()/REVIEW
    stage, current, old = (base/name for name in (".current-build", "current", ".current-old"))
    if any(path.resolve().parent != base for path in (stage, current, old)):
        raise ValueError("Unexpected vat review destination")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    size = (480, 440)
    sheet = Image.new("RGB", (size[0]*2, size[1]+43), "#263031")
    draw = ImageDraw.Draw(sheet)
    for col, (option, title) in enumerate(OPTIONS.items()):
        folder = stage/option
        folder.mkdir(parents=True)
        for row, state in enumerate(("assembly", "cutaway")):
            shape = folder/(state+".shape.json")
            shape.write_bytes(json_bytes(compile_shape(vat(cutaway=bool(row), filled=not row))))
            target = ".5,.98,.5"
            args = ["--model", str(shape), "--vintage-story", str(game), "--mod", str(root),
                    "--strict-textures", "--views", "isometric", "--size", "480x440", "--orthographic",
                    "--orthographic-scale", "2.36", "--camera-target", target, "--orbit", "220,19,7,"+target,
                    "--light-direction", ".48,.91,-.76", "--background", "30393A",
                    "--output", str(folder/state), "--animation", "stir", "--frames", "0,4,8" if row else "0"]
            run(build_parser().parse_args(args), root)
            still = next(iter(sorted((folder/state).glob("isometric*.png"))))
            x = row*size[0]
            draw.text((x+15, 10), title if not row else "Paddles and steam jacket",
                      font=ImageFont.load_default(size=20), fill="#F2E9D7")
            with Image.open(still) as photo:
                sheet.paste(photo, (x, 43))
        connected = vat(filled=True)
        _pipe(connected, "supply-", (-16, 0, 0), connections=("west", "east"))
        scene = compile_shape(connected)
        place_reference(scene, game, "wood/mechanics/axle", "rear-axle", [0, 16, 16])
        scene["elements"][-1].update(rotationOrigin=[8, 24, 24], rotationY=90)
        assembly = folder/"installed.shape.json"
        assembly.write_bytes(json_bytes(scene))
        focus = ".17,.91,.80"
        run(build_parser().parse_args(["--model", str(assembly), "--vintage-story", str(game), "--mod", str(root),
            "--strict-textures", "--views", "isometric", "--size", "720x520", "--orthographic",
            "--orthographic-scale", "2.85", "--camera-target", focus, "--orbit", "242,22,7," + focus,
            "--light-direction", ".48,.91,-.76", "--background", "30393A", "--output", str(folder/"installed")]), root)
    sheet.save(stage/"comparison.png")
    (stage/"README.md").write_text(BRIEF, encoding="utf-8")
    (stage/"recipes.md").write_text(RECIPES, encoding="utf-8")
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/process_vat.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": list(OPTIONS), "states": ["assembly", "cutaway", "installed"], "animations": ["stir"],
        "decision": {"status": "approved", "selected": "a2-headstock", "approvedStudy": "A — Upright copper vat",
                     "reference": "a2-headstock/assembly.shape.json", "runtimePromotion": True,
                     "sha256": hashlib.sha256((stage/"a2-headstock/assembly.shape.json").read_bytes()).hexdigest()}
    }))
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


BRIEF = """# Steam-jacketed process vat

The selected A2 headstock drives the upright copper vessel. The vat occupies one floor square and stands two blocks high. The steam union is a quarter turn from the front draw-off cock. These views show a full kettle, a section through its jacket and paddles, and the installed axle and steam pipe.

- **A2 · Side-driven headstock.** A horizontal axle enters the back of the upper block. A bronze pinion turns an oak crown wheel on the upright spindle. The two rear posts support the bearings and keep the front half of the mouth open.

Copper sheets contain the batch and conduct heat from the surrounding steam space. Bronze forms the bearing liners and tap. Iron keys and a narrow spindle carry the repeated stirring load. Oak carries the dead weight and forms replaceable paddle blades. Scrub the cutaway through a full turn to follow the three staggered blade pairs.
"""

RECIPES = """# Process vat recipes

An axle drives the paddles during mixing. Steam goes into the copper jacket separately from the ingredients. Resting batches finish on the game calendar with the steam and axle disconnected.

| Batch | Load | Process | Draw or collect |
| --- | --- | --- | --- |
| Compost slurry | 16 rot and 4 L fresh water | Warm and stir, then rest for 48 game hours | 4 scoops of wet fertilizer mash |
| Pomace mash | 8 pressed fruit mash and 4 L fresh water | Warm and stir, then rest for 48 game hours | 2 scoops of the same fertilizer mash |
| Harvest ale | 10 spelt, rye, rice or amaranth grain of one kind and 10 L fresh water | Warm and stir, then ferment for 168 game hours | 2 L of the matching vanilla drink, including sake for rice |
| Orchard cider or berry wine | 8 pressable fruits of a single kind | Crush and stir cold, then ferment for 168 game hours | 2 L of the matching vanilla cider or wine |
| Papermaker’s pulp | 16 flax fibers and 8 L fresh water | Heat and stir until the fibers separate | 4 vanilla linen pulp for papermaking |

Wet fertilizer mash can be spread immediately. Each scoop supplies 16 N, 3 P and 3 K. The common mash leaves a useful input for the fertilizer press in the tech tree. The drinks can be drawn into ordinary liquid containers or used in the existing distilling chain.

The grain batch keeps the vanilla barrel’s two litres per ten ingredients and skips milling. Pressing eight ordinary fruits can yield 2.5 L of juice, so the two-litre vat shortcut still leaves a reason to run a fruit press. The pulp batch keeps the barrel’s fiber-to-paper yield and trades its day-long soak for heat and shaft work.
"""

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", required=True, type=Path)
    print(build_review(Path.cwd(), parser.parse_args().vintage_story).relative_to(Path.cwd()))
