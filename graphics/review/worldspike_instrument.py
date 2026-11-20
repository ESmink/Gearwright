"""Rebuild the approved flat strike face and ground instrument review."""
import argparse
import json
from pathlib import Path
import shutil

from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.photoshoot import build_parser, run as shoot
from graphics.models.parts.worldspike_instrument import build_shape
from graphics.recipes.worldspike_dial import materials, paint
from graphics.review.ground_scanner_render import make_sheet

MANAGED = Path("generated/worldspike-instrument-review")
DESIGNS = {"a-face-seat": "A   /   Flat strike face"}


def build(root, game):
    folder = root / MANAGED
    folder.mkdir(parents=True, exist_ok=True)
    stage, current, old = (folder/name for name in (".current-build","current",".current-old"))
    if old.exists() and not current.exists():
        old.rename(current)
    for path in (stage, old):
        if path.exists():
            if path.resolve().parent != folder.resolve():
                raise ValueError("Unexpected review directory")
            shutil.rmtree(path)
    stage.mkdir()
    panels = []
    for design, title in DESIGNS.items():
        dest = stage/design
        dest.mkdir()
        for name,fitted in (("fitted",True),("empty",False)):
            (dest/(name+".shape.json")).write_text(json.dumps(compile_shape(build_shape(fitted=fitted,review=True)),
                                                   separators=(",",":")),encoding="utf-8")
        def photo(label, state, frame, view, target, scale, *extra):
            args = ["--vintage-story",str(game),"--mod",str(root),"--model",str(dest/(state+".shape.json")),
                    "--animation","charge-travel","--frames",str(frame),"--output",str(dest/label),
                    "--views","front-left","--camera-position="+view,"--camera-target="+target,
                    "--orthographic","--orthographic-scale",str(scale),"--size","480x480",
                    "--light-direction=-.6,1,-.8","--background","#2b3233","--strict-textures",*extra]
            return shoot(build_parser().parse_args(args),root)[0]
        hero = photo("assembly","fitted",55,"-3.3,3.3,-4.7","1.48,1.41,1.43",4.2)
        select = photo("instrument","fitted",0,"2.70,1.5,-3.30","1.69,.52,.38",1.6)
        instrument_parts = [arg for pattern in ("fan-*","detent-*","inlay-*","sector-*","sample-brass-*",
                              "wagon-*","ruin-*","clay-*","selector-*","lever-*","sight-*","handle-*","oxblood-*",
                              "pivot-pin*","bed-tie-5","station-tread-*") for arg in ("--only",pattern)]
        back = photo("instrument-rear","fitted",0,"2.24,1.10,2.91","1.69,.52,.38",1.55,*instrument_parts)
        fork = photo("instrument-fork","fitted",0,"3.2,1.95,-.15","1.79,.82,.38",1.00,*instrument_parts)
        photo("underside","fitted",45,"1.75,-2.5,-2.1","1.5,.87,1.52",1.1,
                     "--only","gear-lattice-*","--only","strike-holder","--only","slide-cheek-*","--only","split-jaw-*",
                     "--only","ballast-*","--only","striker-core","--only","ram-cap")
        photo("empty-clamp","empty",0,"-3.3,2.8,-4.7","1.48,1.4,1.43",3.88)
        if design == "a-face-seat":
            photo("input","fitted",0,"-2.3,2.2,.45",".20,1.5,1.50",1.08)
        panels.extend([("Worldspike · front ground beam",hero),("Ground selector · front",select),
                       ("Rear face · frame hidden",back),("Fork and shared grip · detail",fork)])
    paint(stage/"selector.png",materials(game),2,preview=True)
    make_sheet(stage/"controls.png",panels,columns=2,size=480)
    (stage/".gearwright-review.json").write_text(json.dumps({
        "version":1,"source":"graphics/review/worldspike_instrument.py",
        "managedPath":(MANAGED/"current").as_posix(),"candidates":list(DESIGNS),
        "states":["fitted","empty"],"animations":["charge-travel","release"],"decision":{"status":"approved","selected":"a-face-seat","runtimePromotion":True}
    },indent=2)+"\n",encoding="utf-8")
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
    parser.add_argument("--vintage-story",type=Path,required=True)
    args = parser.parse_args()
    build(Path.cwd(),args.vintage_story)
