"""Review the approved dished boiler head on a single kettle and a merged ceramic jacket."""
import argparse
from pathlib import Path
import shutil

from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.parts.boiler_vessel import shell
from graphics.models.parts.steam_workshop import new_model
from graphics.review.steam_consumers import comparison_sheet, render_state


REVIEW = Path("generated/boiler-crowns-review")
OPTION = "b-dished"


def build(root, game):
    base = root.resolve()/REVIEW
    stage, current, old = [base/k for k in (".current-build","current",".current-old")]
    if any(p.resolve() != root.resolve()/REVIEW/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected crown review destination")
    if old.exists() and not current.exists(): old.rename(current)
    if stage.exists(): shutil.rmtree(stage)
    folder = stage/OPTION
    folder.mkdir(parents=True)
    for size,finish,state in ((1,"copper","single"),(2,"ceramic-clad","merged")):
        part = new_model(state)
        shell(part,size,size,size,finish)
        target = f"{size/2},{1+size/2},{size/2}"
        render_state(root,game,folder,state,compile_shape(part.shape),1.73*size,target,
                     orbit=f"40,28,6,{target}")
    comparison_sheet(stage,"crowns.png",[[("B   Copper kettle",OPTION,"single","isometric.png"),
                                          ("B   Merged ceramic boiler",OPTION,"merged","isometric.png")]])
    (stage/".gearwright-review.json").write_bytes(json_bytes({"version":1,
        "source":"graphics/review/boiler_crowns.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":[OPTION],"animations":[],"decision":{"status":"approved","selected":OPTION,"runtimePromotion":True}}))
    if old.exists(): shutil.rmtree(old)
    if current.exists(): current.rename(old)
    try: stage.rename(current)
    except OSError:
        if old.exists(): old.rename(current)
        raise
    if old.exists(): shutil.rmtree(old)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--vintage-story",required=True,type=Path)
    build(Path.cwd(),parser.parse_args().vintage_story)
