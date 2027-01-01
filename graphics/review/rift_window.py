"""Approved B ring, matching fork and fixed camera for the offscreen shader check."""
import argparse
from pathlib import Path

from gearwright_graphics.compiler import json_bytes
from graphics.models.rift_machinery import generator, new_model, stabilizer
from graphics.review.managed_package import prepare, publish
from graphics.review.rift_machinery import capture, vapor


REVIEW = Path("generated/rift-window-review")


def build(repo,game):
    stage,current,old = prepare(repo,REVIEW)
    folder = stage/"B"
    scene = new_model("B-shop")
    generator(scene,"idle")
    stabilizer(scene.joint("rear-stabilizer",(5,-2,20)))
    for i in range(11):
        scene.box(f"beam-{i}",(-6,i*4,41),(43,i*4+3.86,42),"oak")
    for x in (4,30):
        scene.box(f"post-{x}",(x,0,38),(x+2,44,41),"iron")
    scene.box("floor",(-5,-1,-5),(45,0,42),"stone")
    capture(repo,game,folder,"shop",scene,scale=2.19,target=(1,.95,.4),
            altitude=6,azimuth=172,size=(544,472))
    fork = new_model("B-fork")
    stabilizer(fork,animated=True)
    vapor(capture(repo,game,folder,"fork",fork,scale=1.75,target=(.5,.7,.5),size=(318,300)))
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/rift_window.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":["B"],"states":["shop","fork"],"animations":["run"],
        "decision":{"status":"approved","candidate":"B","runtimePromotion":True,
                    "basis":"Inlaid rotor, matching steam fork and luminous rust fracture"}}))
    publish(stage,current,old)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--vintage-story",type=Path,required=True)
    build(Path.cwd(),parser.parse_args().vintage_story)
