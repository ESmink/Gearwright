"""Signed input and sliding face clutch for the Clockmaker's Comparator. Review only."""
import argparse
import math
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont
import numpy as np

from gearwright_graphics.assets import AssetResolver
from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models import jonas_manufacture as bench
from graphics.review.jonas_manufacture import sample
from graphics.review.managed_package import prepare, publish
from graphics.review.lateral_drive_clearance import intersects, posed_boxes

REVIEW = Path("generated/comparator-input-review")
NAMES = {"B": "Compound reduction    4 : 1"}
COUNT = 64
NOTES = """# Comparator input

An eight-tooth pinion drives a sixteen-tooth wheel on the rear countershaft with the first
pair. Its second pinion drives the top shaft in the input direction at one
quarter speed. Each pair has its own pitch circle and tooth clearance.

The two gear pairs keep the axle and all reduction gears live. The bronze release fork slides
a keyed plate up to a replaceable timber friction face only while proving work.
The gap reopens at release. The demonstration pauses and reverses the driving
axle during the run. The job still counts absolute turns.

The input, countershaft and upper shaft run in two bronze bushes between iron
cheeks on the oak bearing seats. Retaining collars flank each bush pair. The
rear journal is supported from the rear cheeks on B. The free working spindle
pilots inside the live hub and has its own outer steady. The split fork rides
a guide parallel to the ways and engages the spool between thrust flanges.
The reaction brake stays on its original tailstock. Wood carries the bed and
sacrificial clutch face. Narrow teeth need metal to resist wear, with bronze
wheels against iron pinions and brass reserved for low-load handles and marks.
"""


def timing(i):
    # Signed, continuous travel, with a complete stop at the reversal.
    return 17*(min(i,25)-max(0,i-31))


def document(letter,game):
    package=bench.build()
    shape=next(value for path,value in package.outputs.items() if str(path).endswith("comparator-gearbox.json"))
    doc=compile_shape(shape)
    sample(doc,AssetResolver([game]),True,(17.55,14.30,8),(0,90,0))
    lower=next(p for p in doc["elements"] if p["name"]=="gear-axis-0")["children"][0]
    lower["children"].extend([
        {"name":name,"from":a,"to":b,"faces":{side:{"texture":"#"+mat,"uv":[0,0,6,1]}
         for side in ("north","south","west","east","up","down")}}
        for name,a,b,mat in (("shaft-reference",[-.88,-.88,-6],[.88,.88,0],"oak"),
                             ("shaft-line",[-.17,.88,-5.95],[.17,.95,0],"enamel"))])
    motion=doc["animations"][0]
    keys=motion["keyframes"]
    frames=[]
    ratio=.25
    for i in range(COUNT):
        angle=timing(i)
        work=(timing(min(52,max(12,i)))-timing(12))*ratio
        travel=bench.ramp(i,6,12)*(1-bench.ramp(i,52,58))
        phase=round(max(0,min(1,(i-1-min(6,max(0,i-25)))/54))*96)
        pose=keys[phase]["elements"].copy()
        pose["gear-axis-0-rotor"]={"rotationZ":angle}
        pose["gear-axis-1-rotor"]={"rotationZ":angle*ratio}
        pose["compound-rotor"]={"rotationZ":-angle*.5}
        pose["output-clutch"]={"rotationZ":work,"offsetZ":-1.035*travel}
        pose["output-quill"]={"rotationZ":work}
        pose["selector"]={"offsetX":-1.035*travel}
        pose["brake-shaft-rotor"]={"rotationZ":-work}
        for name in ("input-disc","output-disc","sample-GearLarger1","sample-GearLarger26","sample-GearLarger30"):
            pose[name]={"rotationY":work*(1 if name=="sample-GearLarger26" else -1)*bench.DISC_RATIO}
        frames.append({"frame":i,"elements":pose})
    motion.update(quantityframes=COUNT,keyframes=frames)
    return doc


def audit(letter,game):
    doc=document(letter,game)
    owners=("gear-axis-0","gear-axis-1","compound-rotor","output-clutch","selector-","output-quill","brake-shaft-rotor-tyre")
    collisions={}
    for frame in [*range(COUNT),7.5,10.5,11.5,52.5,54.5]+[12+i*.25 for i in range(24)]:
        boxes=posed_boxes(doc,frame)
        group=np.asarray([next((i for i,p in enumerate(owners) if b[0].startswith(p)),99) for b in boxes])
        lo=np.asarray([b[5] for b in boxes])
        hi=np.asarray([b[6] for b in boxes])
        gap=16*(min(b[5][0] for b in boxes if b[0].startswith("output-clutch-plate-"))-
                max(b[6][0] for b in boxes if b[0].startswith("gear-axis-1-rotor-lining-")))
        if abs(gap-1.035*(1-bench.ramp(frame,6,12)*(1-bench.ramp(frame,52,58))))>.025:
            print("unexpected face gap",frame,gap)
        for i in np.flatnonzero(group!=99):
            possible=np.flatnonzero((group>group[i]) & np.all(np.minimum(hi[i],hi)-np.maximum(lo[i],lo)>1e-8,axis=1))
            for j in possible:
                a,b=boxes[i],boxes[j]
                key=tuple(s.rsplit("-",1)[0] for s in (a[0],b[0]))
                if key not in collisions and intersects(a,b):
                    collisions[key]=(frame, (round(float(16*b[5][0]),3),round(float(16*b[6][0]),3)))
    print(letter,len(collisions),"contacts",flush=True)
    for key,(frame,extent) in collisions.items():
        print("  ",frame,*key,"X",extent)


def shoot(job):
    root,game,folder,mode,start,count=job
    view,size,scale={
        "detail":("245,12,9,.28,.753,.50","518x436",1.20),
        "bench":("210,16,9,.84,.80,.50","660x480",2.50),
        "clutch":("184,16,9,.567,.916,.47","518x436",1.08)
    }[mode]
    args=["--model",str(folder/"gearbox.shape.json"),"--mod",str(root),"--vintage-story",str(game),
          "--views","isometric","--orbit",view,"--strict-textures","--size",size,
          "--background","22292e","--light-direction=-.75,.85,-.63","--orthographic",
          "--orthographic-scale",str(scale),"--animation","prove",
          "--frames",",".join(str(n) for n in range(start,start+count)),"--output",str(folder/f"{mode}-{start}")]
    return run(build_parser().parse_args(args),root)


def panel(a,b,i):
    h=a.height
    sheet=Image.new("RGB",(1040,h+78),"#141b20")
    pen=ImageDraw.Draw(sheet)
    for n,(letter,img) in enumerate(zip(("B",""),(a,b))):
        x=n*522
        pen.text((x+14,9),"B     "+NAMES["B"] if letter else "Sliding face clutch",font=ImageFont.load_default(size=18),fill="#f7d399")
        sheet.paste(img,(x,39))
    label=next(title for last,title in [(6,"Input running   /   clutch open"),(12,"Clutch closing"),
        (25,"Proving the part"),(32,"Shaft stopped"),(53,"Reverse drive"),(59,"Clutch opening"),
        (64,"Input running   /   work released")] if i<last)
    pen.text((14,h+49),label,font=ImageFont.load_default(size=16),fill="#edf2ee")
    pen.line((525,h+58,1021,h+58),fill="#374047",width=3)
    pen.line((525,h+58,525+496*i/(COUNT-1),h+58),fill="#edb86f",width=3)
    return sheet


def build(repo,game,quick):
    stage,current,old=prepare(repo,REVIEW)
    (stage/"README.md").write_text(NOTES,encoding="utf-8")
    jobs=[]
    for letter in NAMES:
        folder=stage/letter
        folder.mkdir()
        (folder/"gearbox.shape.json").write_bytes(json_bytes(document(letter,game)))
        for view in ("bench",):
            jobs.append((repo,game,folder,view,0,1))
            jobs.append((repo,game,folder,view,19,1))
        for view in ("detail","clutch"):
            if quick:
                jobs.append((repo,game,folder,view,19,1))
            else:
                jobs.extend((repo,game,folder,view,n,8) for n in range(0,COUNT,8))
    clips={}
    with ProcessPoolExecutor(max_workers=4) as pool:
        for (_,_,folder,view,start,_),files in zip(jobs,pool.map(shoot,jobs)):
            for offset,path in enumerate(files):
                with Image.open(path) as src:
                    clips[folder.name,view,start+offset]=src.convert("RGB")
    frames=[panel(clips["B","detail",i],clips["B","clutch",i],i) for i in ([19] if quick else range(COUNT))]
    frames[0 if quick else 19].save(stage/"comparison.png")
    for letter in NAMES:
        clips[letter,"bench",19].save(stage/(letter+".png"))
    if quick:
        return
    frames[0].save(stage/"comparison.gif",save_all=True,append_images=frames[1:],duration=85,loop=0,disposal=2)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/comparator_input.py","managedPath":(REVIEW/"current").as_posix(),
        "candidates":list(NAMES),"animations":["prove"],"states":["gearbox"],
        "decision":{"status":"approved","selected":["B"],"runtimePromotion":True}}))
    publish(stage,current,old)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--vintage-story",type=Path,required=True)
    parser.add_argument("--quick",action="store_true")
    parser.add_argument("--audit",action="store_true")
    args=parser.parse_args()
    if args.audit:
        for letter in NAMES:
            audit(letter,args.vintage_story)
    else:
        build(Path.cwd(),args.vintage_story,args.quick)
