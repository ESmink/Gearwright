"""Render the approved double deck with the installed vanilla feed equipment."""

import argparse
import hashlib
from pathlib import Path
import shutil

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.shaking_table import OPTIONS, mirror_across_bench, table
from graphics.review.steam_workshop import place_reference


REVIEW = Path("generated/shaking-table-review")
APPROVED = "b-stepped-double-deck"
REFERENCE_HASH = "f5b1bd7eba609a2b6d5bf19818ee5036eff3faf71c0863b1ecbbcf61d6773073"
STATES = ("assembly", "mirrored", "crusher", "hopper-chute", "drive")
CELL = (640, 420)


def installed_scene(option, state, game):
    shape = table(option, state)
    scene = compile_shape(mirror_across_bench(shape) if state == "mirrored" else shape)
    if state == "crusher":
        place_reference(scene, game, "wood/mechanics/pulverizer-fullsetup", "vanilla-crusher", [-16, 16, 0])
        placement = scene["elements"][-1]
        placement.update(rotationOrigin=[-8, 24, 8], rotationY=90)
    if state == "hopper-chute":
        place_reference(scene, game, "metal/chute/straight", "vanilla-chute", [0, 16, 0])
        scene["elements"][-1].update(rotationOrigin=[8, 24, 8], rotationZ=90)
        place_reference(scene, game, "metal/hopperh", "vanilla-hopper", [0, 32, 0])
    return scene


def photos(root, game, folder, state, scale, target, views="isometric", frames="0", orbit=None, suffix=""):
    output = folder/("photos-"+state+suffix)
    args = ["--model", str(folder/(state+".shape.json")), "--mod", str(root), "--vintage-story", str(game),
            "--views", views, "--orthographic", "--orthographic-scale", str(scale), "--camera-target", target,
            "--size", f"{CELL[0]}x{CELL[1]}", "--background", "30383A", "--light-direction", ".42,.90,-.76",
            "--strict-textures", "--animation", "wash", "--frames", frames, "--output", str(output)]
    if orbit:
        args.extend(["--orbit", orbit+",7,"+target])
    run(build_parser().parse_args(args), root)


def comparison(stage):
    rows = (("assembly", "Wash decks"), ("crusher", "Vanilla pulverizer on a one-block plinth"),
            ("hopper-chute", "Vanilla hopper and vertical chute"))
    width, height = CELL
    canvas = Image.new("RGB", (width*len(OPTIONS), 60+(height+34)*len(rows)), "#202829")
    draw = ImageDraw.Draw(canvas)
    for col, (option, (title, _, _)) in enumerate(OPTIONS.items()):
        x = col*width
        draw.text((x+20, 15), title, fill="#f3dfb3", font=ImageFont.load_default(size=26))
        for i, (state, label) in enumerate(rows):
            y = 60+i*(height+34)
            draw.text((x+20, y+4), label, fill="#dcded4", font=ImageFont.load_default(size=18))
            with Image.open(stage/option/("photos-"+state)/"isometric-wash-0.png") as photo:
                canvas.paste(photo.convert("RGB"), (x, y+34))
    canvas.save(stage/"comparison.png")
    details = Image.new("RGB", (width*2, height+48), "#202829")
    draw = ImageDraw.Draw(details)
    for i, (state, title) in enumerate((("crusher", "Crusher ramp and ore feed shoe"),
                                        ("hopper-chute", "Chute saddle over the feed shoe"))):
        draw.text((width*i+16, 9), title, fill="#f3dfb3", font=ImageFont.load_default(size=23))
        source = stage/next(iter(OPTIONS))/("photos-"+state+"-detail")/"isometric-wash-0.png"
        with Image.open(source) as photo:
            details.paste(photo.convert("RGB"), (width*i, 48))
    details.save(stage/"feed-connections.png")
    sides = Image.new("RGB", (width*2, height+48), "#202829")
    draw = ImageDraw.Draw(sides)
    for i, (state, label) in enumerate((("assembly", "Axle and water on the far side"),
                                        ("mirrored", "Axle and water on the near side"))):
        draw.text((width*i+16, 9), label, fill="#f3dfb3", font=ImageFont.load_default(size=23))
        with Image.open(stage/APPROVED/("photos-"+state)/"isometric-wash-0.png") as photo:
            sides.paste(photo.convert("RGB"), (width*i, 48))
    sides.save(stage/"supply-sides.png")


def separation(stage):
    """Trace the two material paths on the orthographic plan of the running deck."""
    source = stage/APPROVED/"photos-assembly-profile"/"top-wash-0.png"
    canvas = Image.new("RGB", (1110, 440), "#30383a")
    with Image.open(source) as photo:
        plan = photo.convert("RGB").crop((64, 112, 436, 312)).resize((744, 400), Image.Resampling.NEAREST)
    canvas.paste(plan, (0, 40))
    draw = ImageDraw.Draw(canvas)
    def label(at, message, size, color="#f0eadb"):
        draw.text(at, message, fill=color, font=ImageFont.load_default(size=size))
    label((23, 14), "Stepped shaking table", 28)
    def trace(points, color):
        path = [(2*(x-64), 40+2*(y-112)) for x, y in points]
        draw.line(path, fill="#273031", width=7, joint="curve")
        draw.line(path, fill=color, width=3, joint="curve")
        x, y = path[-1]
        draw.polygon([(x+2, y), (x-10, y-6), (x-10, y+6)], fill=color)
    trace([(278, 178), (323, 178), (376, 178)], "#f1c478")
    trace([(280, 220), (306, 244), (309, 268), (376, 268)], "#8ad7e3")
    label((758, 78), "Coarse tray", 23)
    label((758, 113), "Water spreads the crushed feed", 19)
    label((758, 138), "before it drops to the fine tray.", 19)
    label((758, 192), "Concentrate drawer", 23, "#f1c478")
    label((758, 227), "Dense grains settle in the grooves", 19)
    label((758, 252), "and move along the shaking deck.", 19)
    label((758, 309), "Settling box", 23, "#8ad7e3")
    label((758, 344), "Water carries the lighter rubble", 19)
    label((758, 369), "across the deck into the side gutter.", 19)
    canvas.save(stage/"separation.png")


BRIEF = """# Shaking table

- `b-stepped-double-deck` — Two blocks long. Coarse feed crosses the short upper tray. Its overflow drops onto the closely spaced riffles on the lower tray.

The table takes crushed feed from the vanilla pulverizer. Set the crusher on a one-block plinth with its wooden ramp facing the open end of the feed shoe. Vanilla ejects a loose item about 0.3 blocks beyond this face, a quarter block to either side of center. Both drop points land over the shoe. For a gravity line, stack a vanilla hopper and vertical chute above the first table block. Two copper angles seat the chute over the same shoe. The rear water union supplies the header. At the tail, the lip divides the wash between the concentrate drawer and the settling box.

The rear axle turns the spoked crank. A bronze shoe rides its eccentric pin and slides vertically in the yoke. The drawbar takes the horizontal stroke to both runners. Travel is 1.44 model units per revolution. Open the drive view and scrub frames 0, 8, 16 and 24 to follow the pin through both ends of the stroke.

Oak carries the trays and frame. The stepped table carries its upper tray on the common carriage. Bronze bushes and slide strips take the repeated wet sliding load that would wear bare wood. Iron retains the wheel and reinforces the slotted yoke. Copper lines the wet feed lip and carries wash water.

The maintainer selected B, the stepped double deck. Ore crushing recipes belong to the vanilla pulverizer.
"""


def build_review(root, game):
    root = root.resolve()
    base = root/REVIEW
    stage, current, old = (base/name for name in (".current-build", "current", ".current-old"))
    if any(path.resolve() != root/REVIEW/path.name for path in (stage, current, old)):
        raise ValueError("Unexpected shaking table review destination")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    for option in OPTIONS:
        folder = stage/option
        folder.mkdir(parents=True)
        for state in STATES:
            (folder/(state+".shape.json")).write_bytes(json_bytes(installed_scene(option, state, game)))
        photos(root, game, folder, "assembly", 1.98, "1,.49,.50", orbit="153,29")
        photos(root, game, folder, "mirrored", 1.98, "1,.49,.50", orbit="153,29")
        photos(root, game, folder, "assembly", 2.4, "1.4,.55,.5", views="front,back,left,right,top", suffix="-profile")
        photos(root, game, folder, "crusher", 5.12, ".72,2.21,.5", orbit="155,18")
        photos(root, game, folder, "hopper-chute", 3.86, "1.23,1.47,.5", orbit="156,21")
        if option == next(iter(OPTIONS)):
            photos(root, game, folder, "crusher", 1.58, ".08,.94,.47", orbit="144,27", suffix="-detail")
            photos(root, game, folder, "hopper-chute", 1.58, ".45,.98,.47", orbit="147,19", suffix="-detail")
        photos(root, game, folder, "drive", 1.48, ".65,.45,.38", frames="0,8,16,24,31", orbit="163,19")
    comparison(stage)
    separation(stage)
    (stage/"README.md").write_text(BRIEF, encoding="utf-8")
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/shaking_table.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": list(OPTIONS), "states": list(STATES), "animations": ["wash"],
        "decision": {"status": "approved", "selected": APPROVED, "runtimePromotion": True,
                     "selectedStudySha256": REFERENCE_HASH, "reference": APPROVED+"/assembly.shape.json",
                     "sha256": hashlib.sha256((stage/APPROVED/"assembly.shape.json").read_bytes()).hexdigest()},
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


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", required=True, type=Path)
    print(build_review(Path.cwd(), parser.parse_args().vintage_story).relative_to(Path.cwd()))
