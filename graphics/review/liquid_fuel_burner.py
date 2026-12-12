"""Render the selected standalone burner from the same modular parts as the game."""

import argparse
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.fluid_pipe import ROTATIONS, compose_pipe_shape
from graphics.models.liquid_fuel_burner import casing, inlet, rails
from graphics.models.parts.boiler_service import fitting, shell, wall
from graphics.models.parts.steam_workshop import new_model, outside_faces
from graphics.review.steam_consumers import render_state


REVIEW = Path("generated/liquid-fuel-burner-review")
VIEWS = (
    ("single", "Single burner", 1, 1, 1.77, ".5,.49,.5", 207, 48),
    ("bank", "Three wide, two deep", 3, 2, 3.74, "1.5,.51,1", 207, 53),
    ("installed", "Fuel inlet beneath the kettle", 1, 1, 2.71, ".5,.90,.19", 222, 21),
    ("deck", "Same bank with the top grate lifted", 3, 2, 3.74, "1.5,.51,1", 207, 53),
)


def assembly(view, width, depth):
    root = new_model("liquid-burner-" + view)
    root.shape.texture("flame", "game:block/fire-orange")
    for x in range(width):
        for z in range(depth):
            tile = root.joint(f"tile-{x}-{z}", (x*16, 0, z*16))
            ends = "single" if depth == 1 else "front" if z == 0 else "back" if z == depth-1 else "middle"
            casing(tile, ends)
            rails(tile, ends, True)
            for side, _, face in outside_faces(tile, 1, 1):
                if (side == "north" and z == 0) or (side == "south" and z == depth-1) or (
                        side == "west" and x == 0) or (side == "east" and x == width-1):
                    if side == "north" and x == 0:
                        inlet(face)
                    else:
                        wall(face, "wall")
    if view == "deck":
        root.shape.elements[:] = [e for e in root.shape.elements if "-heating-grate-" not in e.name]
    if view == "installed":
        shell(root, 1, 1, 1, "copper")
        fitting(root.joint("steam-outlet", (0, 16, 0)), "steam")
    scene = compile_shape(root.shape)
    if view == "installed":
        pipe = compose_pipe_shape({"south": "connection", "west": "connection"})
        for element in pipe["elements"]:
            face = element["name"].split("-", 1)[0]
            if face in ROTATIONS:
                for axis, angle in zip("XYZ", ROTATIONS[face]):
                    if angle:
                        element["rotation" + axis] = angle
        scene["textures"].update(pipe["textures"])
        scene["elements"].append({"name": "connected-pipe", "from": [0, 0, -16],
                                  "to": [0, 0, -16], "children": pipe["elements"]})
    return scene


def build(root, game):
    root = root.resolve()
    base = root / REVIEW
    stage, current, old = (base / name for name in (".current-build", "current", ".current-old"))
    if any(path.resolve() != root / REVIEW / path.name for path in (stage, current, old)):
        raise ValueError("Unexpected burner review destination")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    sheet = Image.new("RGB", (872, 790), "#272d31")
    labels = ImageDraw.Draw(sheet)
    font = ImageFont.load_default(size=18)
    for index, (view, caption, width, depth, scale, target, azimuth, elevation) in enumerate(VIEWS):
        folder = render_state(root, game, stage, view, assembly(view, width, depth), scale, target,
                              orbit=f"{azimuth},{elevation},6,{target}")
        x, y = index % 2 * 436, index // 2 * 395
        labels.text((x+15, y+8), caption, fill="#f3e8d2", font=font)
        with Image.open(folder / "isometric.png") as photo:
            sheet.paste(photo, (x, y+35))
    sheet.save(stage / "comparison.png")
    (stage / ".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/liquid_fuel_burner.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": ["ring", "rails"], "states": [view[0] for view in VIEWS], "animations": [],
        "decision": {"status": "approved", "selected": "rails", "runtimePromotion": True,
                     "revision": "Raised twin rails on a closed refractory deck; extend each row through the bank."}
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


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", type=Path, required=True)
    build(Path.cwd(), parser.parse_args().vintage_story)
