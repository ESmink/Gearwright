"""Gallery of the finished workshop, rendered directly from the compiled shapes."""
import argparse
from concurrent.futures import ProcessPoolExecutor
from html import escape
import json
import math
from pathlib import Path
import shutil

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import json_bytes
from gearwright_graphics.geometry import bounds, triangles
from gearwright_graphics.photoshoot import build_parser, run
from graphics.review.managed_package import prepare, publish
from graphics.review.waterworks import VIEWS


ROOT = Path(__file__).resolve().parents[2]
REVIEW = Path("generated/workshop-finishes-review")
SWATCHES = ("oiled-timber", "planed-timber", "worked-copper", "forged-iron", "brushed-brass", "kiln-brick")
SECTIONS = (
    ("Benches and instruments", "Light work surfaces stand out against darker frames. The grain follows the timber, even on the moving arms.", (
        ("Cartography table", "cartography-table-inventory"), ("Worldspike", "ground-surveyor"),
        ("Clockmaker’s comparator", "comparator-gearbox"), ("Shaking table", "shaking-table-wet"),
        ("Process vat", "process-vat"), ("Potter’s profile", "pottery-profile-tool"))),
    ("Shaft power", "Forged straps and warm bearing metal pick out the joints. The bellow view isolates the linkage that fits the game’s leather body.", (
        ("Small flywheel", "small-flywheel-inventory"), ("Overrunning transmission", "overrunning-transmission-inventory"),
        ("Automatic bellow linkage", "large-bellows-top"), ("Reciprocating pump", "reciprocating-pump-inventory"),
        ("Drive shaft", "lateral-crank-inventory"), ("Legacy pump", "passive-fluid-pump"))),
    ("Fire and casting", "Kiln brick surrounds the fire. Iron protects the edges of doors, grates and the casting channels.", (
        ("Crucible furnace", "tower"), ("Opening bloomery", "bloomery-hot"), ("Casting fork", "fork-inventory"),
        ("Liquid-fuel burner", "burner-inventory"), ("Coal firebox", "hearth-inventory"), ("Casting channel", "gutter-inventory"))),
    ("Steam", "Copper, ceramic and riveted iron keep their distinct surfaces. The same dark grates and lighter fittings tie them to the hearth.", (
        ("Copper kettle", "kettle-copper-1-1"), ("Ceramic kettle", "kettle-ceramic-clad-1-1"),
        ("Riveted kettle", "kettle-riveted-iron-1-1"), ("Ceramic cylinder", "cylinder-standard-wide-ceramic"),
        ("Steam engine", "engine"), ("Radiator", "radiator"))),
    ("Pneumatics", "Brass outlines the glass. Darker guide edges and the green of a temporal gear help the mechanism stand out inside the frame.", (
        ("Sender", "pneumatic-sender-terminal"), ("Receiver", "pneumatic-receiver-terminal"),
        ("Smart receiver", "pneumatic-smart-receiver"), ("Router", "pneumatic-router"),
        ("Accumulator", "pneumatic-accumulator"), ("Elbow", "pneumatic-elbow"))),
    ("Rift machinery", "The left wheel turns freely against the rim. Bronze guides hold the ring over two rollers. Each tick on the dial marks 20 shaft RPM in either direction.", (
        ("Rift generator", "generator"), ("Steam stabilizer", "running"), ("Breached ring", "wreck"))),
)
WATER = ("Waterworks", "Riveted copper sockets surround the pipe. Bronze tips turn below the wooden braces, even with the insulation in place.",
         tuple((v[0], k) for k, v in VIEWS.items()))
PLATE = ("generator", "comparator-gearbox", "shaking-table-wet", "process-vat", "bloomery-hot", "tower",
         "engine", "small-flywheel-inventory", "pneumatic-smart-receiver", "pump", "bare", "irrigator")


def shoot(job):
    stage, game, path = job
    stem = Path(path).stem
    data = json.loads((ROOT / path).read_text(encoding="utf-8-sig"))
    lo, hi = bounds(triangles(data))
    scale = math.dist(lo, hi) * .96
    camera = ["--orbit=-136,18,8,0,.5,0"] if stem == "passive-fluid-pump" else []
    run(build_parser().parse_args([
        "--model", str(ROOT / path), "--vintage-story", str(game), "--mod", str(ROOT), "--views", "isometric",
        *camera, "--size", "418x340", "--orthographic", "--orthographic-scale", str(scale),
        "--light-direction", ".65,.9,-1", "--background", "282d32", "--strict-textures",
        "--output", str(stage / stem)]), ROOT)
    return stem


def board(stage):
    labels = {key: title for _, _, rows in (*SECTIONS, WATER) for title, key in rows}
    sheet = Image.new("RGB", (1286, 1666), "#141a1d")
    draw = ImageDraw.Draw(sheet)
    draw.text((20, 12), "GEARWRIGHT    /    THE WORKSHOP", font=ImageFont.load_default(size=25), fill="#efdcc0")
    for i, key in enumerate(SWATCHES):
        with Image.open(stage / (key + ".png")) as photo:
            sheet.paste(photo.resize((46, 46), Image.Resampling.NEAREST), (18 + 212*i, 62))
        draw.text((74 + 212*i, 75), key.replace("-", " ").capitalize(), font=ImageFont.load_default(size=18), fill="#ddcaaa")
    for i, key in enumerate(PLATE):
        x, y = 8 + 426*(i%3), 130 + 384*(i//3)
        with Image.open(stage / key / "isometric.png") as photo:
            sheet.paste(photo, (x, y))
        draw.text((x+10, y+345), labels[key], font=ImageFont.load_default(size=20), fill="#cddad1")
    sheet.save(stage / "workshop.png")


def gallery(stage):
    html = ['''<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Gearwright · The workshop</title><style>
*{box-sizing:border-box}body{margin:auto;max-width:1280px;padding:3vw;color:#e9dfcf;background:#141a1d;font:17px/1.53 system-ui}
h1,h2{font:normal clamp(2.1rem,4vw,3.8rem)/1.1 Georgia;margin:.3em 0}h2{font-size:2rem}p{color:#c4c9c4;max-width:68ch}
a{color:#9ed1c0;text-underline-offset:.25em}nav{display:flex;flex-wrap:wrap;gap:.45em 1.4em;font-size:.95em}
header{display:grid;grid-template-columns:1fr 1.1fr;align-items:center;gap:4%}b{color:#e7ad77;letter-spacing:.18em;font-size:.8rem}
section{margin-top:3rem;padding-top:1.6rem;border-top:1px solid #495153}figure{margin:0}img{width:100%;display:block}
article,aside{display:grid;grid-template-columns:repeat(3,1fr);gap:1.5em .65em}aside{grid-template-columns:repeat(6,1fr);margin:2rem 0}
aside img{height:64px;object-fit:cover;image-rendering:pixelated}figcaption{margin-top:.4em;font-size:.96em}
@media(max-width:750px){article{grid-template-columns:1fr 1fr}header{display:block}aside{grid-template-columns:repeat(3,1fr)}}
</style><header><div><b>GEARWRIGHT &nbsp; / &nbsp; MACHINE STUDIES</b><h1>The workshop</h1>
<p>Follow the pale marks around the copper ring. Inside, a broken edge of light traces the opening as the workshop behind it turns rust red.</p>
<p>The animation runs the contained rift shader over a fixed workshop view. The plates below show the actual model shapes in neutral light.</p>
<nav><a href="workshop.png">Workshop plate</a><a href="../../photoshoot/whole-workshop/index.html">All parts and animation poses</a></nav></div>
<a href="rift.gif"><picture><source media="(prefers-reduced-motion: reduce)" srcset="rift.png"><img alt="The opening grows inside the copper ring" src="rift.gif"></picture></a></header><aside>''']
    for key in SWATCHES:
        html.append(f'<figure><img src="{key}.png" alt=""><figcaption>{key.replace("-", " ").capitalize()}</figcaption></figure>')
    html.append("</aside><nav>")
    groups = (*SECTIONS[:2], WATER, *SECTIONS[2:])
    for i, (name, _, _) in enumerate(groups):
        html.append(f'<a href="#group{i}">{escape(name)}</a>')
    html.append("</nav>")
    for i, (name, note, rows) in enumerate(groups):
        html.append(f'<section id="group{i}"><b>0{i+1}</b><h2>{escape(name)}</h2><p>{escape(note)}</p><article>')
        for title, key in rows:
            html.append(f'<figure><a href="{key}/isometric.png"><img loading="lazy" src="{key}/isometric.png" '
                        f'alt="{escape(title)}"></a><figcaption>{escape(title)}</figcaption></figure>')
        html.append("</article>")
        if name == "Rift machinery" and (ROOT / "generated/rift-support-review/current/drive.gif").is_file():
            html.append('<p><a href="../../rift-support-review/current/drive.gif">Watch the drive stop and reverse</a>'
                        ' · <a href="../../rift-support-review/current/supports.png">Front and rear supports</a></p>')
        html.append("</section>")
    (stage / "index.html").write_text("\n".join(html) + "</html>", encoding="utf-8")


def build(game, inventory):
    stage, current, old = prepare(ROOT, REVIEW)
    models = {Path(path).stem: path for p in json.loads(
        inventory.read_text(encoding="utf-8-sig"))["packages"] for path in p["outputs"]}
    jobs = [(stage, game, models[key]) for _, _, rows in SECTIONS for _, key in rows]
    with ProcessPoolExecutor(max_workers=3) as pool:
        states = list(pool.map(shoot, jobs))
    for key in VIEWS:
        (stage / key).mkdir()
        source = ROOT / "generated/waterworks-review/current" / ("fixed-render-" + key)
        shutil.copyfile(source / "isometric.png", stage / key / "isometric.png")
    for key in SWATCHES:
        shutil.copyfile(ROOT / "assets/gearwright/textures/block" / (key + ".png"), stage / (key + ".png"))
    for extension in ("png", "gif"):
        source = ROOT / "generated/photoshoot/whole-workshop" / ("installed-effect." + extension)
        shutil.copyfile(source, stage / ("rift." + extension))
    board(stage)
    gallery(stage)
    (stage / ".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/workshop_finishes.py", "managedPath": (REVIEW / "current").as_posix(),
        "candidates": ["workshop"], "states": states + list(VIEWS), "animations": [],
        "decision": {"status": "approved", "candidate": "workshop", "runtimePromotion": False}
    }))
    publish(stage, current, old)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", type=Path, required=True)
    parser.add_argument("--inventory", type=Path, required=True)
    args = parser.parse_args()
    build(args.vintage_story, args.inventory)
