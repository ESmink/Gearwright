"""Show the installed sprinkler in three mounting conditions and its supply hardware."""
import argparse
from pathlib import Path

from gearwright_graphics.compiler import json_bytes
from gearwright_graphics.model import Shape
from graphics.models import creative_fluid_pump, irrigator_pipe
from graphics.models.parts.steam_workshop import Part
from graphics.review.managed_package import prepare, publish
from graphics.review.pipe_wood_supports import _pipe, candidate_shape
from graphics.review.rift_machinery import capture


REVIEW = Path("generated/waterworks-review")
VIEWS = {
    "pipe": ("Copper junction", 1.31, (.5, .5, .5), 147, 23),
    "pump": ("Creative pipe source", 1.47, (.5, .48, .5), 150, 21),
    "irrigator": ("Bronze irrigator", 1.3, (.5, .61, .5), 122, -18),
    "bare": ("Steel sprinkler", 1.28, (.5, .31, .5), 157, -23),
    "sprinkler": ("Braced sprinkler", 1.93, (.5, .5, .5), 145, -28),
    "insulated-sprinkler": ("Insulated sprinkler", 1.93, (.5, .5, .5), 145, -28),
}


def assembly(name):
    if name == "pump":
        return creative_fluid_pump.build().outputs["assets/gearwright/shapes/block/creative-fluid-pump.json"]
    if name == "irrigator":
        return irrigator_pipe.build().outputs["assets/gearwright/shapes/block/irrigator-pipe-inventory.json"]
    if name in ("bare", "pipe"):
        shape = Shape(name)
        outlets = ("west", "east") if name == "bare" else ("west", "east", "south", "up")
        _pipe(shape, "pipe-", connections=outlets, sprinkler=name == "bare")
        return shape
    return candidate_shape("c-braced-trestle", name)


def build(repo, game):
    stage, current, old = prepare(repo, REVIEW)
    for name, (_, scale, target, azimuth, altitude) in VIEWS.items():
        capture(repo, game, stage, name, Part(assembly(name)), scale=scale, target=target,
                azimuth=azimuth, altitude=altitude, size=(418, 340),
                views="isometric,front,back,left,right,top")
    (stage / ".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/waterworks.py", "managedPath": (REVIEW / "current").as_posix(),
        "candidates": ["installed"], "states": list(VIEWS), "animations": [],
        "decision": {"status": "approved", "candidate": "installed", "runtimePromotion": False}
    }))
    publish(stage, current, old)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story", type=Path, required=True)
    build(Path.cwd(), parser.parse_args().vintage_story)
