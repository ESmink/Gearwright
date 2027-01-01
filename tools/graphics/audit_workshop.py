"""Contact sheets of shipped shapes, including separate moving and inventory meshes."""
from __future__ import annotations

import argparse
from concurrent.futures import ProcessPoolExecutor
from html import escape
import json
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.geometry import bounds, triangles
from gearwright_graphics.photoshoot import build_parser, run


ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "generated/photoshoot/whole-workshop"
VIEWS = ("isometric", "front", "back", "left", "right", "top")
PAPER = "#222930"
INK = "#f4e8d2"


def inspect(job):
    family, path, game = job
    data = json.loads((ROOT/path).read_text(encoding="utf-8-sig"))
    mesh = triangles(data)
    if not mesh:
        if Path(path).stem != "gearwright-empty":
            raise ValueError(f"No visible geometry in {path}")
        return {"shape": path, "family": family, "faces": 0, "warnings": []}
    lo, hi = bounds(mesh)
    scale = max(.13, np.linalg.norm(hi-lo)*1.04)
    folder = OUT/family/Path(path).stem
    options = ["--model", path, "--vintage-story", str(game), "--mod", str(ROOT),
               "--orthographic", "--orthographic-scale", str(scale), "--size", "208x208",
               "--background", "303841", "--light-direction", ".48,.93,-.72",
               "--output", str(folder)]
    # Keep unresolved faces visible in this diagnostic. Never substitute a
    # material in an audit. The finished gallery checks textures strictly.
    run(build_parser().parse_args([*options, "--views", ",".join(VIEWS)]), ROOT)
    info = json.loads((folder/"manifest.json").read_text())
    clips = []
    for animation in data.get("animations", []):
        end = animation["quantityframes"]-1
        code = animation["code"]
        clips.append(code)
        run(build_parser().parse_args([*options, "--views", "isometric", "--animation", code,
            "--frames", ",".join(str(end*i/4) for i in range(5)), "--contact-sheet",
            "--output", str(folder/code)]), ROOT)
    return {"shape": path, "family": family, "faces": len(mesh)//2,
            "bounds": [lo.round(4).tolist(), hi.round(4).tolist()], "animations": clips,
            "warnings": info["warnings"]}


def sheets(rows, family):
    title = ImageFont.load_default(size=20)
    caption = ImageFont.load_default(size=15)
    for start in range(0, len(rows), 7):
        batch = rows[start:start+7]
        sheet = Image.new("RGB", (1304, 76+248*len(batch)), PAPER)
        draw = ImageDraw.Draw(sheet)
        draw.text((16,12), family.replace("_"," ").title(), font=title, fill=INK)
        for i, view in enumerate(VIEWS):
            draw.text((16+214*i,44), view.title(), font=caption, fill="#94cabd")
        for index, row in enumerate(batch):
            name = Path(row["shape"]).stem
            y = 74+248*index
            note = "   ".join(row["warnings"]) or ("   ".join(row.get("animations", [])) if row["faces"] else "Empty placeholder")
            draw.text((16, y), name+"    "+note, font=caption, fill="#ffaa77" if row["warnings"] else INK)
            if not row["faces"]:
                continue
            for i, view in enumerate(VIEWS):
                with Image.open(OUT/family/name/(view+".png")) as photo:
                    sheet.paste(photo,(16+214*i,y+24))
        sheet.save(OUT/f"{family}-{1+start//7}.png")


def overview(rows):
    caption = ImageFont.load_default(size=13)
    for start in range(0, len(rows), 42):
        batch = rows[start:start+42]
        sheet = Image.new("RGB", (6*207, ((len(batch)+5)//6)*226), PAPER)
        draw = ImageDraw.Draw(sheet)
        for i,row in enumerate(batch):
            name = Path(row["shape"]).stem
            x, y = 207*(i%6),226*(i//6)
            if row["faces"]:
                with Image.open(OUT/row["family"]/name/"isometric.png") as photo:
                    sheet.paste(photo.resize((199,199),Image.Resampling.LANCZOS),(x+4,y))
            label = name.replace("overrunning-transmission-", "clutch-").replace("reciprocating-pump-", "pump-")
            font = caption if draw.textlength(label, font=caption) < 198 else ImageFont.load_default(size=11)
            draw.text((x+5,y+201), label, font=font, fill="#ffaa77" if row["warnings"] else INK)
        sheet.save(OUT/f"overview-{1+start//42}.png")


def gallery(rows):
    """Local index of diagnostics, regenerated beside the contact sheets."""
    groups = {}
    for row in rows:
        groups.setdefault(row["family"], []).append(row)
    clips = sum(len(r.get("animations", ())) for r in rows)
    issues = sum(bool(r["warnings"]) for r in rows)
    page = ['''<!doctype html><meta charset="utf-8"><title>Gearwright model review</title>
<style>body{background:#1b2228;color:#f5ebd9;max-width:1220px;margin:3rem auto;padding:0 2rem;
font:17px/1.5 system-ui}h1{font:2.4em Georgia;margin:0}summary{cursor:pointer;font-size:1.25em}
details{padding:1em 0;border-top:1px solid #53656f}small,a{color:#97d4c7}
a{margin-right:1em;display:inline-block}p{max-width:76ch}img{width:100%;display:block}
strong{color:#ffaa77}nav{margin:1em 0 2em}</style><h1>Gearwright model review</h1>''',
            f"<p>{len(groups)} families · {len(rows)} shapes · {clips} clips · {issues} shapes with warnings</p>",
            "<p>Open a family for six angles and links to five poses per clip. "
            "Separate moving parts, liquids and fittings appear on their own. "
            "These CPU views omit live effects and lighting.</p><nav>"]
    for i in range((len(rows)+41)//42):
        page.append(f'<a href="overview-{i+1}.png">Sheet {i+1}</a>')
    page.append("</nav>")
    if (OUT / "compare.html").is_file():
        page.append('<nav><a href="compare.html">Open the finished workshop gallery →</a></nav>')
    for family, group in groups.items():
        title = escape(family.replace("_"," ").title())
        page.append(f'<details id="{family}"><summary>{title} <small> · {len(group)}</small></summary>')
        for row in group:
            name = Path(row["shape"]).stem
            for warning in row["warnings"]:
                page.append(f'<strong>{escape(name)} · {escape(warning)}</strong>')
            for clip in row.get("animations", ()):
                page.append(f'<a href="{family}/{name}/{clip}/contact-sheet.png">{name} · {clip}</a>')
        for i in range((len(group)+6)//7):
            page.append(f'<img loading="lazy" src="{family}-{i+1}.png" alt="{title} group {i+1}">')
        page.append("</details>")
    (OUT/"index.html").write_text("\n".join(page), encoding="utf-8")


def compare():
    """Keep the original review URL usable after the decisions have been made."""
    target = "../../workshop-finishes-review/current/index.html"
    if not (OUT / target).is_file():
        raise ValueError("Build the workshop finishes gallery before linking the review")
    (OUT / "compare.html").write_text(
        f'<!doctype html><meta charset="utf-8"><title>Gearwright</title>'
        f'<meta http-equiv="refresh" content="0;url={target}">'
        f'<a href="{target}">Open the finished workshop gallery</a>', encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inventory", required=True, type=Path)
    parser.add_argument("--vintage-story", required=True, type=Path)
    parser.add_argument("--jobs", type=int, default=3)
    parser.add_argument("--refresh", action="append", help="Repeat to replace individual audited families")
    parser.add_argument("--compare", action="store_true", help="Link the finished gallery from the original review URL")
    args = parser.parse_args()
    families = json.loads(args.inventory.read_text(encoding="utf-8-sig"))["packages"]
    jobs = [(p["package"],path,args.vintage_story) for p in families for path in p["outputs"]]
    paths = [path for _,path,_ in jobs]
    actual = {p.relative_to(ROOT).as_posix() for p in (ROOT/"assets/gearwright/shapes").rglob("*.json")}
    if set(paths)!=actual or len(paths)!=len(actual):
        raise ValueError("Inventory and shipped shapes must match one to one")
    if args.refresh and set(args.refresh)-{p["package"] for p in families}:
        raise ValueError("Unknown model family")
    OUT.mkdir(parents=True,exist_ok=True)
    report = OUT/"audit.json"
    if args.compare:
        rows = json.loads(report.read_text())
        if set(r["shape"] for r in rows)!=actual:
            raise ValueError("Rebuild the diagnostic sheets before comparing")
        compare()
        gallery(rows)
        return
    previous = {r["shape"]:r for r in json.loads(report.read_text())} if args.refresh else {}
    with ProcessPoolExecutor(max_workers=args.jobs) as pool:
        results = pool.map(inspect,[job for job in jobs if not args.refresh or job[0] in args.refresh])
        for row in results:
            previous[row["shape"]] = row
            print(row["shape"], *row["warnings"], flush=True)
    rows = [previous[path] for path in paths]
    for family in families:
        sheets([previous[path] for path in family["outputs"]],family["package"])
    overview(rows)
    gallery(rows)
    report.write_text(json.dumps(rows,indent=2)+"\n")
    print(len(rows), "shapes,", sum(len(row.get("animations",[])) for row in rows), "clips,",
          sum(bool(row["warnings"]) for row in rows), "shapes with warnings")


if __name__ == "__main__":
    main()
