"""Approved C gravity hearth. All outputs stay in the managed review folder."""
import argparse
import shutil
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.compiler import compile_shape, json_bytes
from gearwright_graphics.assets import AssetResolver, permissive_json
from gearwright_graphics.photoshoot import build_parser, run
from graphics.models.opening_bloomery import model
from graphics.review.steam_workshop import place_reference

REVIEW = Path("generated/opening-bloomery-review")
OPTION = "c-gravity-hearth"


def installation(data,game,full=False):
    place_reference(data,game,"metal/anvil/iron","anvil",[0,0,-16])
    if not full:
        return data
    for name,asset,x in (("frame","helvehammerbase",48),("helve","helvehammer",48),("toggle","toggle-inventory",32)):
        place_reference(data,game,"wood/mechanics/"+asset,name,[x,0,-16])
        ref = data["elements"][-1]
        ref.update(rotationOrigin=[x+8,0,-8],rotationY=-90 if name!="toggle" else 90)
        if name=="helve":
            elements = list(ref["children"])
            while elements:
                node=elements.pop()
                if node["name"]=="helve-hammer-pivot":
                    node["rotationX"]=-11
                elements.extend(node.get("children",[]))
    return data


def capture(repo, game, folder, state, data, *, orbit=None, scale=2.87, size="540x452",
            animation="transfer", frames="0", label=None):
    source = folder / (state+".shape.json")
    if data is not None:
        source.write_bytes(json_bytes(data))
    out = folder / ("fixed-render-"+(label or state))
    args = ["--model",str(source),"--vintage-story",str(game),"--mod",str(repo),
            "--size",size,"--strict-textures","--orthographic","--orthographic-scale",str(scale),
            "--light-direction",".65,.9,-1","--background","272D31","--output",str(out)]
    if orbit:
        args += ["--views","isometric","--orbit",orbit,"--animation",animation,"--frames",frames]
    else:
        args += ["--views","isometric,front,back,left,right,top","--camera-target",".50,.94,.73"]
    return run(build_parser().parse_args(args),repo)


def sheet(path, rows, width, height):
    page = Image.new("RGB",(len(rows[0])*width,len(rows)*(height+42)),"#272D31")
    draw = ImageDraw.Draw(page)
    for row, entries in enumerate(rows):
        for col, (label, source) in enumerate(entries):
            x,y = col*width,row*(height+42)
            draw.rectangle((x,y,x+width-1,y+41),fill="#1A2024")
            draw.text((x+16,y+10),label,fill="#F2D7A9",font=ImageFont.load_default(size=19))
            with Image.open(source) as original:
                tile = original.convert("RGB")
                tile.thumbnail((width,height),Image.Resampling.LANCZOS)
                page.paste(tile,(x+(width-tile.width)//2,y+42+(height-tile.height)//2))
    page.save(path)


def item(data, game, ingot):
    # Game geometry is used only in the local review. The mod renders the live stack.
    source = AssetResolver([game]).shape("game:item/"+("ingot" if ingot else "ironbloom"))
    ref = permissive_json(source.read(),source.logical)
    data["textures"].update(metal="game:block/metal/ingot/iron",ironbloom="game:item/resource/ironbloom")
    data["elements"].append({"name":"native-work","from":[0,10,-16],"to":[0,10,-16],
                             "rotationOrigin":[8,10,-8],"rotationY":90 if ingot else 0,
                             "children":ref["elements"]})
    return data


def render(repo, game, stage):
    folder = stage/OPTION
    folder.mkdir()
    stills = []
    for name, hot, frame in (("idle",False,16), ("firing",True,0), ("open",True,16)):
        data = compile_shape(model(hot))
        if name=="idle":
            capture(repo,game,folder,"assembly",data)
        out = capture(repo,game,folder,name,installation(data,game),orbit="222,18,8,.54,.93,.30",
                      frames=str(frame),scale=2.63)
        stills.append((name.capitalize(),out[0]))
    sheet(stage/"comparison.png",[stills],540,452)
    out = capture(repo,game,folder,"cutaway",compile_shape(model(True,True)),
                  orbit="259,13,8,.50,.98,.41",frames="0,16,48",scale=2.60)
    sheet(stage/"hearth.png",[list(zip(("Firing","Open","Rake extended"),out))],540,452)
    line = []
    for name,iron in (("bloom",False),("ingot",True)):
        data = item(installation(compile_shape(model(True)),game,full=True),game,iron)
        out = capture(repo,game,folder,name,data,size="890x476",orbit="208,22,8,1.73,.83,.14",frames="16",scale=3.60)
        line.append([(name.capitalize()+" on the vanilla anvil",out[0])])
    sheet(stage/"installation.png",line,890,476)


def build(repo, game):
    repo = repo.resolve()
    base = repo/REVIEW
    stage,current,old = (base/n for n in (".current-build","current",".current-old"))
    if any(p.resolve()!=base/p.name for p in (stage,current,old)):
        raise ValueError("Unexpected bloomery review destination")
    if old.exists() and not current.exists():
        old.rename(current)
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    render(repo,game,stage)
    (stage/".gearwright-review.json").write_bytes(json_bytes({
        "version":1,"source":"graphics/review/opening_bloomery.py",
        "managedPath":(REVIEW/"current").as_posix(),"candidates":[OPTION],
        "states":["assembly","idle","firing","open","cutaway","bloom","ingot"],"animations":["transfer"],
        "decision":{"status":"approved","candidate":"C","basis":"Compact gravity hearth with split doors","runtimePromotion":True}}))
    (stage/"README.md").write_text("""# Opening tier 3 bloomery

- `c-gravity-hearth` — Approved C. The paired iron doors open above a sloping hearth. The rake runs below the refractory floor.

Frame 0 is closed. Frame 16 is fully open and frame 48 extends the rake. The last two scenes show the installed game's items on a vanilla anvil. The game animates the real stacks independently.
""",encoding="utf-8")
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


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story",type=Path,required=True)
    build(Path.cwd(),parser.parse_args().vintage_story)
