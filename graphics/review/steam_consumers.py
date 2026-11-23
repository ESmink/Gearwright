"""Render the approved header grille and brick cooking station with bolted inlets."""

import argparse
import json
import shutil
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from gearwright_graphics.raster import Camera, _camera_points, _project
from graphics.models.parts.steam_consumers import STOVE_VENT, brick_stove, grille
from graphics.models.pipe_wood_support import compose_support
from graphics.review.pipe_wood_supports import _pipe
from graphics.review.steam_workshop import place_reference


REVIEW = Path("generated/steam-consumers-review")
GRILLE = "b-header-grille"
BOLTED = "d-bolted-insets"
SIZE = (436, 360)
HEATER_STATES = ("wall", "floor", "sealed-wall")
STOVE_STATES = ("cooking", "bottom-feed", "side-feed", "open-jacket")
VIEWS = "isometric,front,back,left,right,top,bottom"
CROSS_SLOTS = "g-slots-across-tubes"
GRATE_STATES = ("bare", "pot", "uncovered")


def heater(wall=False, connected=False, cutaway=False):
    shape = grille(wall, cutaway)
    if connected:
        offset,ends = ((0,0,16),("north","south")) if wall else ((0,-16,0),("up","down"))
        _pipe(shape,"feed-through-",offset,connections=ends)
        compose_support(shape,"seal-",offset,connections=ends,insulated=True)
    return shape


def render_state(root, game, folder, state, scene, scale, target, *, views="isometric", orbit=None):
    model = folder / (state + ".shape.json")
    model.write_bytes(json_bytes(scene))
    output = folder / ("fixed-render-" + state)
    options = ["--model", str(model), "--vintage-story", str(game), "--mod", str(root),
               "--views", views, "--strict-textures", "--size", f"{SIZE[0]}x{SIZE[1]}",
               "--background", "272D31", "--light-direction", ".75,.9,-1", "--orthographic",
               "--orthographic-scale", str(scale), "--camera-target", target, "--output", str(output)]
    if orbit:
        options.extend(["--orbit", orbit])
    run(build_parser().parse_args(options), root)
    return output


def vapor_preview(folder, mouths, *, wall=False):
    """Preview exhaust in image space from its projected 3-D outlet and normal."""
    entry = json.loads((folder / "manifest.json").read_text())["camera"][0]
    camera = Camera(entry["position"], entry["target"], *SIZE, orthographic=True,
                    orthographic_scale=entry["orthographicScale"])
    with Image.open(folder / "isometric.png") as still:
        idle = still.convert("RGBA")
    frames = []
    for frame in range(16):
        cloud = Image.new("RGBA", SIZE)
        draw = ImageDraw.Draw(cloud)
        for jet, (x, y, z) in enumerate(mouths):
            origin = np.array((x, z, 16-y) if wall else (x, y, z)) / 16
            normal = np.array((0,0,-1) if wall else (0,1,0))
            for puff in range(18):
                age = (frame/16 + puff/18 + jet*.27) % 1
                spread = age*(.04 if len(mouths) > 1 else .065)
                drift = [np.sin(8*age+jet)*spread, .20*age**1.6, np.cos(9*age+jet)*spread]
                location = origin + normal*(.013 + .32*age) + drift
                point, _ = _project(_camera_points(location[None,:], camera), camera)
                px, py = point[0]
                radius = (2.4 + (12 if len(mouths) > 1 else 21)*age**.88) / camera.orthographic_scale
                alpha = int(154*(1-age)**.82)
                for dx, dy, r, opacity in ((-.65,.22,.76,.54),(.48,-.28,.67,.64),(0,.08,.77,1)):
                    left, top = px+dx*radius, py+dy*radius
                    draw.rounded_rectangle((left-r*radius, top-r*radius, left+r*radius, top+r*radius),
                                           radius=max(1,int(radius*.34)), fill=(224,233,233,int(alpha*opacity)))
        frames.append(Image.alpha_composite(idle, cloud).convert("RGB"))
    frames[4].save(folder / "working.png")
    frames[0].save(folder / "working.gif", save_all=True, append_images=frames[1:], duration=85, loop=0)


def comparison_sheet(staging, filename, rows):
    width, height = SIZE
    sheet = Image.new("RGB", (len(rows[0])*width, len(rows)*(height+34)), "#272D31")
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.load_default(size=18)
    for row, entries in enumerate(rows):
        top = row*(height+34)
        for col, (label, candidate, state, image) in enumerate(entries):
            left = col*width
            draw.text((left+15,top+8), label, font=font, fill="#F0E5CD")
            with Image.open(staging/candidate/("fixed-render-"+state)/image) as photo:
                sheet.paste(photo, (left, top+34))
    sheet.save(staging/filename)


def render_package(staging, root, game):
    folder = staging/GRILLE
    folder.mkdir(parents=True)
    for state in HEATER_STATES:
        wall, connected = state != "floor", state == "sealed-wall"
        scale, target = (1.62, ".5,.54,.8") if wall else (1.58, ".5,.26,.5")
        if connected:
            scale, target = 2.22, ".5,.5,1.4"
        output = render_state(root, game, folder, state, compile_shape(heater(wall,connected)), scale, target,
                              views=VIEWS if state == "wall" else "isometric")
        vapor_preview(output, [(4.2,4.84,12.0),(8,4.84,12.95),(11.8,4.84,12.0)], wall=wall)
    render_state(root, game, folder, "open-grille", compile_shape(heater(cutaway=True)), 1.58, ".5,.26,.5")
    folder = staging/BOLTED
    folder.mkdir()
    for state in STOVE_STATES:
        attached = ("east",) if state == "side-feed" else ("floor",) if state != "open-jacket" else ()
        shape = brick_stove(cutaway=state == "open-jacket", connected=attached)
        if state == "bottom-feed":
            _pipe(shape, "underfloor-", (0,-16,0), connections=("up","west"))
        if state == "side-feed":
            _pipe(shape, "side-feed-", (16,0,0), connections=("west","down"))
        scene = compile_shape(shape)
        if state == "cooking":
            place_reference(scene, game, "clay/pot-closed", "vanilla-cooking-pot", [0,11.2,0])
            render_state(root, game, folder, state, scene, 1.92, ".5,.76,.5", views=VIEWS)
            output = render_state(root, game, folder, "exhaust", scene, 1.92, ".5,.76,.5",
                                  orbit="70,25,3,.5,.76,.5")
            vapor_preview(output, [STOVE_VENT])
        elif state == "bottom-feed":
            render_state(root, game, folder, state, scene, 2.05, ".5,.1,.5", orbit="55,12,3,.5,.1,.5")
        elif state == "side-feed":
            render_state(root, game, folder, state, scene, 1.88, ".82,.45,.5")
        else:
            render_state(root, game, folder, state, scene, 1.62, ".5,.45,.5")
    comparison_sheet(staging, "heaters.png", [[
        ("Wall mount on an insulated pipe", GRILLE, "sealed-wall", "working.png"),
        ("Floor mount", GRILLE, "floor", "working.png")]])
    comparison_sheet(staging, "cooking.png", [[
        ("Cooking with a floor feed", BOLTED, "exhaust", "working.png"),
        ("Bolted side connection", BOLTED, "side-feed", "isometric.png"),
        ("Pipe from below", BOLTED, "bottom-feed", "isometric.png")]])
    comparison_sheet(staging, "cutaways.png", [[
        ("Greenhouse exchanger", GRILLE, "open-grille", "isometric.png"),
        ("Heating coil and corner exhaust", BOLTED, "open-jacket", "isometric.png")]])
    folder = staging/CROSS_SLOTS
    folder.mkdir()
    for state in GRATE_STATES:
        scene = compile_shape(brick_stove(cutaway=state=="uncovered", connected=("floor",)))
        if state == "pot":
            place_reference(scene, game, "clay/pot-closed", "vanilla-cooking-pot", [0,11.2,0])
            output = render_state(root, game, folder, state, scene, 1.89, ".5,.66,.5",
                                  orbit="72,32,3,.5,.66,.5")
            vapor_preview(output,[STOVE_VENT])
        else:
            render_state(root, game, folder, state, scene, 1.48, ".5,.53,.5",
                         views=VIEWS if state=="bare" else "isometric")
    comparison_sheet(staging, "grates.png", [[
        ("Four crosswise slits", CROSS_SLOTS, "bare", "isometric.png"),
        ("Under a cooking pot", CROSS_SLOTS, "pot", "working.png"),
        ("Copper coil beneath the grate", CROSS_SLOTS, "uncovered", "isometric.png")]])
    comparison_sheet(staging, "grate-details.png", [[
        ("Grate seen from above", CROSS_SLOTS, "bare", "top.png"),
        ("Tube returns and corner exhaust", CROSS_SLOTS, "uncovered", "isometric.png")]])


def build_review(root, game):
    root = root.resolve()
    review = root / REVIEW
    staging, current, backup = (review/name for name in (".current-build", "current", ".current-old"))
    for path in (staging, current, backup):
        if path.resolve() != root/REVIEW/path.name:
            raise ValueError("Review directory resolves outside its managed location")
    if backup.exists():
        if current.exists():
            shutil.rmtree(backup)
        else:
            backup.rename(current)
    if staging.exists():
        shutil.rmtree(staging)
    render_package(staging, root, game)
    (staging / ".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/steam_consumers.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": [GRILLE, BOLTED, CROSS_SLOTS], "states": {GRILLE: [*HEATER_STATES,"open-grille"],
        BOLTED: [*STOVE_STATES,"exhaust"], CROSS_SLOTS: GRATE_STATES}, "animations": [],
        "decision": {"status": "approved", "heater": GRILLE, "cooker": BOLTED, "runtimePromotion": True,
        "newTop": {"status":"approved", "runtimePromotion":True, "candidate":CROSS_SLOTS}}
    }))
    (staging/"README.md").write_text(
        "# Steam consumers\n\nThe maintainer selected heater B. Its rear inlet meets the insulated pipe and its four tubes "
        "supply the room-facing grille.\n\nThe selected D brick cooking station has four horizontal inlets, a centered bottom inlet "
        "and a rear corner exhaust. Connected pipes meet bolted iron plates with a bronze seating ring. Unused faces have plugs. "
        "Each pipe lines up with the jacket on the block grid. A firebrick plinth supports the heated pot surface. "
        "The selected G grate has four crosswise slots and about 61% open area. The vanilla pot rests directly on the "
        "flat iron. Steam runs along five copper passes from the inlet chamber to the corner vent. "
        "The working images preview the discharge. See grates.png and grate-details.png.\n",
        encoding="utf-8")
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
    print(build_review(args.root, args.vintage_story).relative_to(args.root.resolve()))
