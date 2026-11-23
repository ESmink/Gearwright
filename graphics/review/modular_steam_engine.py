"""Design review for a metal crankshaft bay and a detachable oscillating cylinder."""

import argparse
from dataclasses import replace
import json
from pathlib import Path
import shutil

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.parts.modular_steam_engine import Cylinder, VENT, assemble


REVIEW = Path("generated/modular-steam-engine-review")
WEB = "b-counterweighted-web"
DESIGNS = (WEB,)
TITLES = {WEB: "B   Counterweighted webs"}


STANDARD = Cylinder()
SHORT = replace(STANDARD, throw=1.8)
LONG = replace(STANDARD, throw=3.4)
WIDE = replace(STANDARD, bore_radius=2.65)
IRON = replace(STANDARD, finish="iron")
CLAD = replace(STANDARD, finish="ceramic")
MIXED = (replace(SHORT, bore_radius=1.55), replace(WIDE, throw=3.4, finish="iron"))
SCENES = {
    "shaft": (None,), "crank": (STANDARD,), "starter": (STANDARD,), "short": (SHORT,), "long": (LONG,),
    "wide": (WIDE,), "iron": (IRON,), "ceramic": (CLAD,), "cutaway": (LONG,),
    "mixed": MIXED, "compound": (STANDARD, WIDE),
}
CELL = (420, 300)
MOTION_FRAMES = tuple(range(0, 60, 3))


def engine_shape(design, state):
    if design != WEB:
        raise ValueError(design)
    return assemble(design+"-"+state, SCENES[state], crank_only=state=="crank",
                    cutaway=state=="cutaway", compound=state=="compound")


def photos(root, game, folder, state, camera, *, name=None, frames=(6,), views="isometric"):
    target, scale, orbit = camera
    output = folder / ("fixed-render-" + (name or state))
    args = ["--model", str(folder/(state+".shape.json")), "--vintage-story", str(game),
            "--mod", str(root), "--output", str(output), "--size", f"{CELL[0]}x{CELL[1]}",
            "--strict-textures", "--background", "30383C", "--light-direction=-.65,1,-.82",
            "--orthographic", "--orthographic-scale", str(scale), "--camera-target", target,
            "--views", views, "--animation", "run", "--frames", ",".join(map(str,frames))]
    if orbit:
        args.append(f"--orbit={orbit},4,{target}")
    run(build_parser().parse_args(args), root)
    return output


def sheet(staging, filename, rows):
    width, height = CELL
    header = 37
    canvas = Image.new("RGB", (width*len(rows[0]), (height+header)*len(rows)), "#30383C")
    draw = ImageDraw.Draw(canvas)
    font = ImageFont.load_default(size=19)
    for row, entries in enumerate(rows):
        for column, (title, candidate, state) in enumerate(entries):
            left, top = column*width, row*(height+header)
            draw.rectangle((left,top,left+width-1,top+header-1), fill="#20272A")
            draw.text((left+12,top+7), title, font=font, fill="#F1E8D2")
            with Image.open(staging/candidate/("fixed-render-"+state)/"isometric-run-6.png") as still:
                canvas.paste(still, (left,top+header))
    canvas.save(staging/filename)


def motion_clip(folder, filename, design_labels, *, exhaust=False):
    """Combine the posed photos. Exhaust puffs use each bay's projected outlet and shaft phase."""
    from gearwright_graphics.raster import Camera, _camera_points, _project
    import numpy as np

    font = ImageFont.load_default(size=18)
    views = []
    for design, label, state in design_labels:
        source = folder/design/("fixed-render-"+state)
        camera = json.loads((source/"manifest.json").read_text())["camera"][0]
        view = Camera(camera["position"], camera["target"], *CELL, orthographic=True,
                      orthographic_scale=camera["orthographicScale"])
        views.append((source, label, state, view))
    images = []
    for frame in MOTION_FRAMES:
        image = Image.new("RGB", (len(views)*CELL[0], CELL[1]+34), "#20272A")
        for col,(source,label,state,view) in enumerate(views):
            left = col*CELL[0]
            ImageDraw.Draw(image).text((left+12,7), label, font=font, fill="#F1E8D2")
            with Image.open(source/f"isometric-run-{frame}.png") as photo:
                still = photo.convert("RGBA")
            if exhaust:
                vapor = Image.new("RGBA", CELL)
                draw = ImageDraw.Draw(vapor)
                for i, _ in enumerate(SCENES[state]):
                    # One release at each end of the double-acting stroke.
                    for puff in range(5):
                        age = (frame/30 + i*.5 + puff*.058) % 1
                        point = np.array(VENT)/16 + (i+.065*age**2,.43*age,.035*age)
                        xy, _ = _project(_camera_points(point[None,:], view), view)
                        x, y = xy[0]
                        r = (1.8+4.8*age)/view.orthographic_scale
                        draw.rounded_rectangle((x-r,y-r,x+r,y+r), radius=r*.45,
                                               fill=(225,234,233,int(126*(1-age)**1.3)))
                still = Image.alpha_composite(still, vapor)
            image.paste(still, (left,34))
        images.append(image)
    images[0].save(folder/filename, save_all=True, append_images=images[1:], duration=90,
                   loop=0, disposal=2)


def render_package(staging, root, game):
    starter = (".5,.39,.99", 1.76, "-125,29")
    for design in DESIGNS:
        folder = staging/design
        folder.mkdir(parents=True)
        for state in SCENES:
            (folder/(state+".shape.json")).write_bytes(json_bytes(compile_shape(engine_shape(design,state))))
            if game is None:
                continue
            camera = starter
            if state == "shaft":
                camera = (".5,.34,.50",1.22,"-125,30")
            elif state == "crank":
                camera = (".5,.53,.50",.73,"-126,25")
            elif state == "mixed":
                camera = ("1,.38,1",2.18,"-136,32")
            elif state == "compound":
                camera = ("1,.48,1.21",2.18,"44,31")
            photos(root, game, folder, state, camera,
                   frames=MOTION_FRAMES if state in ("mixed","cutaway") else (6,))
        if game is not None:
            photos(root, game, folder, "starter", (".5,.45,1",2.28,None), name="orthographic",
                   views="front,back,left,right,top")
    if game is None:
        return
    sheet(staging,"comparison.png", [[(TITLES[d],d,"crank") for d in DESIGNS],
                                      [("With a standard cylinder",d,"starter") for d in DESIGNS]])
    sheet(staging,"assembly.png", [[("1   Place a shaft",WEB,"shaft"),("2   Fit a cylinder",WEB,"starter"),
                                    ("3   Extend the shaft and mix strokes",WEB,"mixed")]])
    sheet(staging,"materials.png", [[("Bronze cylinder",WEB,"starter"),("Iron cylinder",WEB,"iron"),
                                     ("Ceramic-clad iron cylinder",WEB,"ceramic")]])
    sheet(staging,"sizes.png", [[("Short stroke",WEB,"short"),("Standard stroke",WEB,"starter")],
                                [("Long stroke",WEB,"long"),("Wider bore / standard stroke",WEB,"wide")]])
    sheet(staging,"layouts.png", [[("Parallel / separate steam inlets",WEB,"mixed"),
                                   ("Compound / exhaust feeds the next inlet",WEB,"compound")]])
    motion_clip(staging, "motion.gif", [(d,TITLES[d]+" / mixed strokes","mixed") for d in DESIGNS], exhaust=True)
    motion_clip(staging, "cutaway.gif", [(d,TITLES[d]+" / open cylinder","cutaway") for d in DESIGNS])


BRIEF = """# Modular steam engine design review

Place one metal shaft on the same centerline as a mechanical axle. Fit a cylinder beside it with its rod pointing at the shaft. The cylinder sets the crank throw in that block. A bare block passes rotation straight through. Add another shaft end-to-end to fit a second cylinder. Each has its own throw and bore. Adjacent crank pins are a quarter turn apart. For gameplay, take the block coordinate along the shaft modulo four as the phase index, using the same positive axis for either placement direction. Extending the shaft at either end or removing its first cylinder then preserves the timing of every other bay.

## Approved crank

**B · Counterweighted webs.** Two iron cheeks carry the journal in bronze bushes. Each fitted cylinder brings a matched pair of webs with its pin at a fixed radius. The weight opposite the pin makes the revolving mass easy to follow.

The iron crank carries alternating shaft torque across the gap where a wooden axle would be too bulky. The oak feet and uprights carry weight, bronze takes sliding wear at the journals, and separate copper tubes carry admission and exhaust. One complete starter occupies two floor blocks. A single shared shaft angle sets every rod, oscillating barrel and piston head. The stroke comes from the distance between the crank pin and the cylinder pivot. Slowing, stopping or back-driving the shaft can use the same poses.

## Proposed tuning for playtesting

At the same pressure and bore, a short stroke trades starting torque for speed. A long stroke shifts useful work toward heavy machinery. Model travel is 3.6, 5.2 or 6.8 sixteenths of a block per stroke. A wider bore increases piston force and steam use per revolution together. Gear output to the same useful speed and compare delivered work per litre when tuning efficiency. Short/standard/long starting points for torque are 0.7 / 1.0 / 1.5 and for light-load speed are 1.4 / 1.0 / 0.65. Mixed cylinders on one shaft always turn at the same RPM.

Bronze is the quick-start, low-pressure choice. Iron reinforcement trades warm-up and material cost for a higher useful pressure ceiling. The ceramic jacket adds thermal mass and reduces running heat loss for long shifts. Initial design ratings are 200 kPa for bronze and 320 kPa for iron, including jacketed iron. The jacket changes heat retention at the same rating. A raised rating helps when the connected boiler can actually supply that pressure.

An unjacketed standard single cylinder is the steam-use reference at 100 standard litres per game hour at its reference duty. A single hot copper boiler over one firebox can supply 125 standard litres per game hour. It could sustain one such cylinder, while a pair drawing 200 would eventually drain the reserve. Steam admission should follow load and displacement, with only the small heat-maintenance cost at rest.

Parallel cylinders each take live steam and vent locally. They favor starting torque and short, variable loads. In compound operation steam enters the first cylinder, passes through the receiver to a larger second cylinder, and vents there. Target 15–25% less fresh steam per equal geared work once warm, with slower starting and an extra block row for the receiver. Exhaust puffs follow actual steam release. Coasting or back-driving with admission shut still moves the rods. These are proposed tuning targets. The reference assembly and shaft-driven motion appear in this review.

Open comparison.png for the cranks, assembly.png for placement, sizes.png for stroke and bore, materials.png for jackets and layouts.png for steam routing. Motion.gif shows a mixed pair with the selected webs. Cutaway.gif exposes the long-stroke piston. The starter also has five orthographic views.
"""


def build_review(root, game):
    root = root.resolve()
    base = root/REVIEW
    staging, current, backup = (base/n for n in (".current-build","current",".current-old"))
    for directory in (staging,current,backup):
        if directory.resolve() != root/REVIEW/directory.name:
            raise ValueError("Review output resolves outside its managed location")
    if backup.exists():
        if current.exists():
            shutil.rmtree(backup)
        else:
            backup.rename(current)
    if staging.exists():
        shutil.rmtree(staging)
    render_package(staging, root, game)
    (staging/".gearwright-review.json").write_bytes(json_bytes({
        "version":1, "source":"graphics/review/modular_steam_engine.py", "managedPath":(REVIEW/"current").as_posix(),
        "candidates":list(DESIGNS), "states":{d:list(SCENES) for d in DESIGNS},
        "animations":["run"], "decision":{"status":"approved", "candidate":WEB, "runtimePromotion":True}}))
    (staging/"README.md").write_text(BRIEF, encoding="utf-8")
    if current.exists():
        current.rename(backup)
    try:
        staging.rename(current)
    except OSError:
        if backup.exists():
            backup.rename(current)
        raise
    if backup.exists():
        shutil.rmtree(backup)
    return current


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path.cwd())
    parser.add_argument("--vintage-story", type=Path, required=True)
    args = parser.parse_args()
    print(build_review(args.root,args.vintage_story).relative_to(args.root.resolve()))
