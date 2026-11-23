"""Opening firebox hatches, flush boiler seats and pipe-size cylinder unions."""
import argparse
from pathlib import Path
import shutil

from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.parts.steam_workshop import new_model, outside_faces
from graphics.models.parts.boiler_service import fitting, hearth, pointer, wall, shell
from graphics.models.parts.modular_steam_engine import assemble, Cylinder
from graphics.review.pipe_wood_supports import _pipe
from graphics.review.steam_consumers import render_state, comparison_sheet

REVIEW = Path("generated/boiler-service-review")
OPTIONS = ("a-side-hinge",)


def sample(state,option):
    if state=="inlet":
        s=assemble("connected-cylinder",(Cylinder(),))
        _pipe(s,"supply-",(0,0,32),connections=("north","east"))
        return s
    root=new_model(state)
    root.shape.texture("coal","game:block/coal/bituminous")
    hearth(root,"lit" if state=="assembled" else "loaded")
    for side,_,face in outside_faces(root,1,1):
        wall(face,"door" if side=="north" else "wall",state=="open")
    if state=="assembled":
        shell(root.joint("vessel",(0,0,0)),1,1,1,"copper")
        outlet = root.joint("outlet",(0,16,0))
        fitting(outlet,"steam")
        pointer(outlet,0)
    return root.shape


def build(root,game):
    root=root.resolve()
    base=root/REVIEW
    stage,current,old=[base/k for k in (".current-build","current",".current-old")]
    if any(p.resolve()!=root/REVIEW/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected review destination")
    if old.exists() and not current.exists(): old.rename(current)
    if stage.exists(): shutil.rmtree(stage)
    for option in OPTIONS:
        folder=stage/option
        folder.mkdir(parents=True)
        for state in ("open","closed","assembled","inlet"):
            scale,target,orbit=(1.65,".5,.40,.34","151,20,3,.5,.40,.34") if state in ("open","closed") else (
                (2.70,".5,1,.5","151,20,4,.5,1,.5") if state=="assembled" else
                (1.75,".5,.5,1.98","58,28,4,.5,.5,1.98"))
            render_state(root,game,folder,state,compile_shape(sample(state,option)),scale,target,orbit=orbit)
    comparison_sheet(stage,"hatches.png",[[("A   Side-hinged door",OPTIONS[0],"open","isometric.png"),
                                          ("Closed service hatch",OPTIONS[0],"closed","isometric.png")],
                                         [("Boiler on the grate",OPTIONS[0],"assembled","isometric.png"),
                                          ("Cylinder with a copper pipe",OPTIONS[0],"inlet","isometric.png")]])
    (stage/".gearwright-review.json").write_bytes(json_bytes({"version":1,"source":"graphics/review/boiler_service.py",
        "managedPath":(REVIEW/"current").as_posix(),"candidates":list(OPTIONS),"animations":[],
        "decision":{"status":"approved","selected":"a-side-hinge","runtimePromotion":True}}))
    if old.exists(): shutil.rmtree(old)
    if current.exists(): current.rename(old)
    try: stage.rename(current)
    except OSError:
        if old.exists(): old.rename(current)
        raise
    if old.exists(): shutil.rmtree(old)


if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("--vintage-story",required=True,type=Path)
    build(Path.cwd(),p.parse_args().vintage_story)
