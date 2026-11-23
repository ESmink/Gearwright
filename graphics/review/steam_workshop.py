"""Build the steam workshop decision package using the installed game's materials."""

import argparse
from dataclasses import dataclass
from pathlib import Path
import shutil

from gearwright_graphics.assets import AssetResolver, permissive_json
from gearwright_graphics.compiler import compile_shape, json_bytes
from graphics.models.parts.steam_workshop import engine, fire_floor, heater, jacket, new_model, pot_station
from gearwright_graphics.photoshoot import build_parser, run
from PIL import Image, ImageDraw, ImageFont


REVIEW = Path("generated/steam-workshop-review")
KETTLE = "b-merged-copper-kettle"
EQUIPMENT = "shared-equipment"
# Width, depth, and boiler courses above the firebox floor.
BOILER_STATES = {"starter": (1,1,1), "assembly": (2,2,1), "cutaway": (2,2,1), "ports-swapped": (2,2,1),
                 "compact": (2,2,1), "long": (1,4,1), "tall": (2,2,2),
                 "ceramic-clad": (2,2,1), "riveted-iron": (2,2,1)}
EQUIPMENT_STATES = ("greenhouse-heater", "pot-station", "empty-pot-station",
                    "single-cylinder", "twin-cylinder", "cylinder-cutaway")


def kettle_rectangles(cells):
    """Merge complete rectangles at least two wide in both axes; leave strips as single kettles."""
    remaining = set(cells)
    while remaining:
        options = []
        for x, z in sorted(remaining):
            width = 0
            while (x+width,z) in remaining:
                width += 1
            depth = 1
            while width >= 2:
                if depth >= 2:
                    options.append((width*depth,min(width,depth),-x,-z,width,depth))
                row = 0
                while row < width and (x+row,z+depth) in remaining:
                    row += 1
                width, depth = row, depth+1
        if not options:
            for x, z in sorted(remaining):
                yield x,z,1,1
            return
        _, _, neg_x, neg_z, width, depth = max(options)
        x, z = -neg_x, -neg_z
        yield x,z,width,depth
        remaining.difference_update((x+i,z+j) for i in range(width) for j in range(depth))


def boiler(state):
    nx, nz, levels = BOILER_STATES[state]
    root = new_model("merged-kettle-"+state)
    cutaway = state == "cutaway"
    covered = {(x,z) for x in range(nx) for z in range(nz)}
    fire_floor(root, nx, nz, cutaway, covered)
    vessels = list(kettle_rectangles(covered))
    for i,(x,z,width,depth) in enumerate(vessels):
        vessel = root.joint(f"vessel-{x}-{z}", (x*16,0,z*16))
        ports = {}
        if i == 0:
            ports["north",0,0] = "steam" if state == "ports-swapped" else "water"
        if i == len(vessels)-1:
            face = "west" if nx == nz == 1 else "east" if width == 1 else "north"
            ports[face,0 if width == 1 else width-1,levels-1] = "water" if state == "ports-swapped" else "steam"
        jacket(vessel,width,depth,levels,cutaway,state,ports)
    if nx == 1:
        for z in range(1,nz):
            for y in (21,27):
                root.sleeve(f"equalizer-{z}-{y}", (8,y,16*z), "z", 1, 2.2, "copper", thickness=.35)
    return root.shape


@dataclass(frozen=True)
class Shell:
    banked_days: float
    thermal_mass: float
    work_cost: float
    pressure_kpa: float


SHELLS = {"copper": Shell(12,1,1,200), "ceramic-clad": Shell(18,2.5,.88,200),
          "riveted-iron": Shell(10,3,1.12,320)}


def boiler_performance(width, depth, layers, shell="copper", fill=1.0):
    """Review balance, in calendar hours and standard litres of steam."""
    if min(width,depth) < 1 or layers not in (1,2) or not 0 < fill <= 1:
        raise ValueError("Expected a kettle footprint, one or two courses and positive water fill")
    fireboxes = width*depth
    construction = SHELLS[shell]
    merged = min(width,depth) >= 2
    # Two-by-two is the first merged vessel. The proportion of exterior wall per
    # grate falls continuously as a merged rectangle grows in both directions.
    interior = 1-1/width-1/depth if merged else 0
    cold_hours = 2*(1+.5*interior) if merged else .6
    steam_rate = 100/(1+.20*interior) if merged else 125
    heat_cost = 1-.15*interior if merged else 1.28
    reserve = 60*(1+.4*interior) if merged else 25
    return {
        "fireboxes": fireboxes,
        "warmupHours": cold_hours*(.2*construction.thermal_mass+.8*layers*fill),
        "steamPerHour": steam_rate*fireboxes*(1-.25*(layers-1)),
        "workCost": heat_cost*(1-.2*(layers-1))*construction.work_cost,
        "reserveLitres": reserve*fireboxes*layers*construction.pressure_kpa/200,
        "workingGaugeKPa": construction.pressure_kpa,
        "bankedDays": construction.banked_days,
    }


# At Gearwright's standard gas volume, one litre of steam represents about 0.75 g of water.
# Calibrate normal draft to cold feed at 20 °C. Debit warming and evaporation independently.
KJ_PER_STANDARD_LITRE = .00075*(4.18*80+2257)


def firing_cost(profile, elapsed_hours, litre_degrees, evaporated_litres, lit_fireboxes):
    """Coal used during a modelled interval, given actual heat accepted by the water."""
    if min(elapsed_hours,litre_degrees,evaporated_litres,lit_fireboxes) < 0 or lit_fireboxes > profile["fireboxes"]:
        raise ValueError("Fuel accounting requires nonnegative time, heat and a valid lit firebox count")
    work_kj = 4.18*litre_degrees + 2257*evaporated_litres
    if not lit_fireboxes and work_kj:
        raise ValueError("An extinguished fire supplies no heat")
    ember_cost = lit_fireboxes*elapsed_hours/(24*profile["bankedDays"])
    return ember_cost + (5/12)/24 * work_kj/(100*KJ_PER_STANDARD_LITRE)*profile["workCost"]


def charge_life_at_draw(profile, useful_standard_litres_per_firebox_hour):
    """Days per coal when all grates are lit and continuously replenishing 20 °C water."""
    feed = useful_standard_litres_per_firebox_hour*profile["fireboxes"]*.00075
    cost = firing_cost(profile, 1, feed*80, feed, profile["fireboxes"])
    return profile["fireboxes"]/(24*cost)


def place_reference(scene, game, asset, name, position):
    source = AssetResolver([game]).shape("game:block/" + asset)
    reference = permissive_json(source.read(), source.logical)
    for key, location in reference["textures"].items():
        scene["textures"][key] = location if ":" in location else "game:" + location
    elements = list(reference["elements"])
    while elements:
        element = elements.pop()
        element["name"] = name+"-"+element["name"]
        elements.extend(element.get("children", []))
    scene["elements"].append({"name": name, "from": position, "to": position,
                              "children": reference["elements"]})


def render(root, game, folder, state, *, boiler_view=False, scale, target, motion=False):
    views = "isometric,front,back,left,right,top" if boiler_view or not motion else "isometric"
    options = ["--model", str(folder/(state+".shape.json")), "--vintage-story", str(game),
               "--mod", str(root), "--views", views, "--strict-textures", "--size", "420x392",
               "--background", "272D31", "--light-direction", ".75,.9,-1", "--orthographic",
               "--orthographic-scale", str(scale), "--camera-target", target,
               "--output", str(folder/("fixed-render-"+state))]
    if motion:
        options += ["--animation", "run", "--frames", "0,15,30,45,60"]
    run(build_parser().parse_args(options), root)


def comparison(staging, rows, filename):
    width, height = 420, 435
    sheet = Image.new("RGB", (width*len(rows[0]), height*len(rows)), "#272D31")
    draw = ImageDraw.Draw(sheet)
    for row, entries in enumerate(rows):
        for col, (label, source) in enumerate(entries):
            left, top = col*width, row*height
            draw.text((left+14, top+9), label, fill="#eee0c8", font=ImageFont.load_default(size=20))
            with Image.open(staging/source) as photo:
                sheet.paste(photo.convert("RGB"), (left, top+40))
    sheet.save(staging/filename)


BRIEF = """# Steam workshop review

Four boiler blocks arranged in a square merge into one upright kettle over the shared fire. A single-file row keeps its separate kettles. The three layouts shown use four lit fireboxes each. The hopper and elbow beside the firebox are the installed vanilla models.

## How the proposed machines would play

- Start with one firebox and one kettle directly above it. Add fireboxes beneath the kettles you want to heat. Four kettles in a line sit on four fireboxes. Adjacent fireboxes share their firebrick walls and fuel supply. A second course adds water and steam capacity.
- Kettles merge wherever there is a filled rectangle at least two blocks in both directions. The largest complete rectangle forms first. Spare cells remain separate. Completing a second parallel row turns a line of individual kettles into a shared vessel. Adjacent individual kettles communicate through short water and steam connections.
- Use a wrench on an exposed kettle face to cycle that face between plain casing, water intake and steam output. A single kettle can take water on one face and send steam out another. The bronze inlet has a check hinge. The copper steam outlet has a pressure dial.
- Set a vanilla hopper on a vanilla elbow chute beside the firebox. Aim its horizontal outlet into the firebox. The proposed side inventory accepts coal and charcoal and shares it among the grates. Each firebox heats only its attached boiler. A dry boiler or blocked outlet closes the draft. A banked fire pays a small ember cost and an extinguished fire uses zero fuel. Preserve partly burned charges on unload and restart.
- Fuel follows the heat the water actually takes. Warming a new litre uses fuel in proportion to its temperature rise. Boiling it adds the evaporation cost. Drawing stored steam spends the reserve, and the draft opens to replenish it. Hot water already in the vessel incurs no new warm-up charge. Filling a second boiler course increases the initial heat bill.
- One coal per two in-game days per lit firebox is the reference for a one-course, 2×2 bare copper kettle at rated output. At one quarter of that useful draw a charge lasts about 5.3 days. It lasts 12 days banked or about 1.1 days while delivering twice the reference heating work, for example during a cold-water refill. Each layout has a separate limit on sustained evaporation. Opening the draft cannot bypass that limit. These examples use a 24-hour game day.
- Feed steam to a radiator inside a greenhouse. The proposed cap is an extra 10 °C above the usual +5 °C. Crops, berry bushes, saplings, fruit trees and bee skeps should all use the room's heated temperature for their temperature-dependent behavior. Steam demand falls as the room warms. The room cools when the supply stops. Adjacent rooms stay independent.
- Build an engine with a cylinder, crank bed and shaft output. Place a second cylinder and crank beside the first and supply both with steam for more torque on the same shaft. The twin has a quarter-turn between crank pins. The animation shows one full revolution and a 5.2-unit piston stroke.
- Set an ordinary cooking pot on the steam hotplate. Use the usual campfire pot ingredients, recipes and serving sizes. Interrupted steam pauses heating. The station takes steam from the boiler.

## Materials and construction

Firebrick encloses the fuel bed and iron grates take the direct heat. The standard copper hopper and elbow deliver fuel to a cast mouth in the outer brickwork. The shared bed extends to the next grate when a row joins. Oak supports the engine bed and bronze carries its sliding contacts.

Copper plates join around the perimeter and turn inward at the shoulders. Continuous iron hoops carry the side load. An upright flue above each grate passes through the water, and the spaces around the flues join across block boundaries. A second course extends the same chamber and adds a reinforcing hoop along the course joint.

## Choosing proportions

The four separate kettles in a line can deliver 500 standard litres per game hour. Their small water charges come to the boil quickly, and their exposed walls cost more fuel for each litre of steam. The 2×2 merged kettle delivers 400 per hour and gets more steam from each piece of coal. The second course doubles reserve and reduces sustained output to 300. A lighter fill speeds its cold start while preserving that output ceiling.

For a workshop drawing 350 standard litres per hour, the tall copper kettle runs 50 litres short each hour. Its full 480-litre reserve covers 9.6 hours of that deficit. The square can supply the workshop continuously. Above 400 litres per hour only the shallow line can keep up with four fires. At a light steady load, the tall vessel uses less fuel for the heat it delivers.

## Choosing materials

Bare copper has a quick cold start. Refractory tiles and retaining rails on a copper shell make the ceramic-clad version heavier to heat. Its jacket reduces fuel cost under steady load and extends the banked burn. Riveted iron plates with external stays cost more fuel to warm and run, but their higher working pressure supports a larger steam reserve in the same footprint. Each shell can be built on any complete rectangular footprint. The materials sheet uses the same 2×2×2 assembly for all three.

On assembly or wrench inspection, the proposed readout shows the dimensions, fuel per two days, cold-start time, steady steam rate and reserve. A partial new row indicates how many firebox or boiler blocks are needed to join it. Show the projected gains and costs before the last block is placed so players can experiment with proportions.

On the engine the oscillating barrel turns on two bronze trunnions. Its port face alternates admission and exhaust. The piston rod bears directly on the crank pin. Two bearing stools support each crankshaft. The crank webs retain the pin, and a keyed rim carries the end crank through dead center. Iron carries the crank's bending load. Copper carries steam to the bronze sliding face. The heater uses copper tubes with iron fins. The stove heats a sealed copper jacket beneath an iron plate that supports the removable clay pot.

These are model candidates and proposed balance targets. Gameplay, recipes, multiplayer behavior and save contracts follow the model decision.
"""


def build_review(root, game):
    root = root.resolve()
    review = root/REVIEW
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
    folder = staging/KETTLE
    folder.mkdir(parents=True)
    balance = {}
    for state, (nx, nz, levels) in BOILER_STATES.items():
        scene = compile_shape(boiler(state))
        if state != "cutaway":
            place_reference(scene, game, "metal/chute/elbow", "vanilla-elbow", [nx*16,0,0])
            place_reference(scene, game, "metal/hopperh", "vanilla-hopper", [nx*16,16,0])
        (folder/(state+".shape.json")).write_bytes(json_bytes(scene))
        target = f"{(nx+.65)/2},{(1+levels)/2},{nz/2}"
        render(root, game, folder, state, boiler_view=True, scale=4.9 if state in ("long","compact","tall") else 3.75, target=target)
        shell = state if state in SHELLS else "copper"
        balance[state] = boiler_performance(nx,nz,levels,shell)
        print(f"Rendered merged kettle / {state}", flush=True)
    folder = staging/EQUIPMENT
    folder.mkdir()
    for state in EQUIPMENT_STATES:
        motion = state in ("single-cylinder", "twin-cylinder", "cylinder-cutaway")
        if motion:
            shape = compile_shape(engine(state))
            target, scale = ("1,.42,1", 2.85) if state == "twin-cylinder" else (".5,.42,1", 2.35)
        else:
            shape = compile_shape(heater() if state == "greenhouse-heater" else pot_station())
            if state == "pot-station":
                place_reference(shape, game, "clay/pot-closed", "vanilla-cooking-pot", [0,11.2,0])
            target, scale = ".5,.52,.5", 1.65
        (folder/(state+".shape.json")).write_bytes(json_bytes(shape))
        render(root, game, folder, state, target=target, scale=scale, motion=motion)
    comparison(staging, [[(label, f"{KETTLE}/fixed-render-{state}/isometric.png") for label, state in (
        ("Merged   2 by 2, one course","compact"), ("Separate   1 by 4, one course","long"),
        ("Tall   2 by 2, two courses","tall"))]], "boilers.png")
    comparison(staging, [[(label, f"{KETTLE}/fixed-render-{state}/isometric.png") for label, state in (
        ("Starter   one firebox, one kettle","starter"), ("Shared chamber","cutaway"),
        ("Wrench ports exchanged","ports-swapped"))]], "cutaways.png")
    comparison(staging, [[(label, f"{KETTLE}/fixed-render-{state}/isometric.png") for label, state in (
        ("Bare copper","assembly"), ("Ceramic-clad copper","ceramic-clad"),
        ("Riveted iron","riveted-iron"))]], "materials.png")
    comparison(staging, [[(label, f"{EQUIPMENT}/fixed-render-{state}/{image}") for label, state, image in (
        ("Greenhouse radiator", "greenhouse-heater", "isometric.png"),
        ("Steam cooking station", "pot-station", "isometric.png"),
        ("Two-cylinder engine", "twin-cylinder", "isometric-run-15.png"))]], "equipment.png")
    descriptions = {KETTLE: "Selected B kettle direction, revised with merged walls and shape-dependent capacity and output.",
                    EQUIPMENT: "Radiator, pot hotplate, and oscillating engine. Fit one or two cylinders."}
    stats = ["| Arrangement | Cold start (game h) | Sustained steam (standard L/game h) | Reserve (standard L) | Working pressure (kPa gauge) | Banked (days/coal) | At rated output (standard L/coal) |",
             "|---|---:|---:|---:|---:|---:|---:|"]
    for state in ("starter","compact","long","tall","ceramic-clad","riveted-iron"):
        p = balance[state]
        rate = p["steamPerHour"]/p["fireboxes"]
        yield_per_coal = 24*rate*charge_life_at_draw(p,rate)
        stats.append(f"| {state.title()} | {p['warmupHours']:.2f} | {p['steamPerHour']:.0f} | {p['reserveLitres']:.0f} | {p['workingGaugeKPa']} | {p['bankedDays']} | {yield_per_coal:,.0f} |")
    (staging/"README.md").write_text(BRIEF + "\n" + "\n".join(stats) + "\n\n" + "\n".join(
        f"- `{key}` — {line}" for key, line in descriptions.items()) + "\n", encoding="utf-8")
    (staging/".gearwright-review.json").write_bytes(json_bytes({
        "version": 1, "source": "graphics/review/steam_workshop.py", "managedPath": (REVIEW/"current").as_posix(),
        "candidates": list(descriptions), "states": {KETTLE: list(BOILER_STATES), EQUIPMENT: EQUIPMENT_STATES},
        "animations": ["run"], "balance": balance, "decision": {"status": "approved",
        "selectedDirection": "b-upright-kettles", "candidate": KETTLE, "runtimePromotion": True,
        "finishes": list(SHELLS), "revision": "One firebox can run one kettle. Fit the firebox to the kettle footprint."},
    }))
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
