"""Check the material bindings used by live meshes and inventory variants."""
import json
from pathlib import Path
import unittest

ASSETS = Path(__file__).resolve().parents[2]/"assets/gearwright"
SHAPES = ASSETS/"shapes"
# A block's atlas is independent of the shape's own texture declarations.
# Keep split meshes here too, including the second halves of multiblocks.
OWNERS = {
    "cartography-table-*": "cartography-table",
    "creative-fluid-pump": "creative-fluid-pump",
    "tower": "crucible-furnace", "fire": "crucible-furnace", "open-tap": "crucible-furnace",
    "gutter*": "casting-channel", "fork*": "casting-channel", "pool": "casting-channel",
    "stream": "casting-channel", "mold-lip": "casting-channel", "mold-stream": "casting-channel",
    "fluid-pipe-*": "fluid-pipe-copper", "sprinkler-*": "fluid-pipe-copper",
    "ground-surveyor": "ground-surveyor", "worldspike-*": "ground-surveyor-oriented",
    "irrigator-pipe-*": "irrigator-pipe-bronze", "comparator-*": "jonas-comparator",
    "burner-*": "liquid-fuel-burner", "bloomery-*": "opening-bloomery",
    "overrunning-transmission-*": "overrunning-transmission",
    "passive-fluid-pump*": "passive-fluid-pump", "pipe-support-*": "fluid-pipe-copper",
    "pneumatic-router": "pneumatic-router", "pneumatic-smart-receiver*": "pneumatic-smart-receiver",
    "pneumatic-sender*": "pneumatic-sender", "pneumatic-receiver*": "pneumatic-receiver",
    "pneumatic-accumulator": "pneumatic-accumulator", "pneumatic-straight*": "pneumatic-tube",
    "pneumatic-elbow*": "pneumatic-tube", "process-vat*": "process-vat",
    "lateral-crank-*": "lateral-crank", "reciprocating-pump-*": "reciprocating-pump",
    "generator": "rift-generator", "wreck": "rift-generator",
    "running": "rift-stabilizer", "stabilizer": "rift-stabilizer",
    "shaking-table-*": "shaking-table", "small-flywheel-*": "small-flywheel",
    "large-flywheel-*": "large-flywheel",
    "guided-roller": "timber-drive", "leather-belts": "timber-drive",
    "hearth-*": "steamfirebox", "cylinder-*": "steamcylinder", "shaft-*": "steamshaft",
    "engine-receiver": "steamreceiver", "engine": "steamengine", "engine-inline": "steamengine",
    "radiator": "steamradiator", "hotplate*": "steamhotplate", "kettle-*": "steamkettle",
    "fitting-*": "steamkettle", "equalizer": "steamkettle", "gauge-pointer": "steamkettle",
}


def walk(elements):
    for part in elements:
        yield part
        yield from walk(part.get("children",()))


def bindings():
    result = {}
    files = list((SHAPES/"block").rglob("*.json"))
    for pattern, block in OWNERS.items():
        matches = [f for f in files if f.match(pattern+".json")]
        if not matches:
            raise ValueError(f"No meshes for {pattern}")
        table = result.setdefault(block,{})
        for path in matches:
            shape = json.loads(path.read_text(encoding="utf-8-sig"))
            keys = {face["texture"].lstrip("#") for part in walk(shape["elements"])
                    for face in part.get("faces",{}).values() if face.get("enabled",True)}
            for alias in sorted(keys):
                source = shape["textures"][alias]
                if table.setdefault(alias,source) != source:
                    raise ValueError(f"Conflicting {block} binding for {alias} in {path.name}")
    return result


class WorkshopFinishTests(unittest.TestCase):
    def test_all_gutter_layouts_draw_each_corner_once(self):
        def pieces(name):
            return json.loads((SHAPES/"block/foundry"/(name+".json")).read_text())["elements"]
        cap=pieces("gutter-cap")[0]
        arms=[p for p in pieces("gutter-arm")[0]["children"] if "cheek" in p["name"]]
        for layout in range(16):
            faces=[]
            for side in range(4):
                active=bool(layout & (1<<side))
                for part in arms if active else [cap]:
                    offset=0 if active else 8
                    x,z=part["from"][0]-offset,part["from"][2]-offset
                    u,v=part["to"][0]-offset,part["to"][2]-offset
                    for _ in range(side):
                        x,z,u,v=-v,x,-z,u
                    for a,b,c,d in faces:
                        self.assertTrue(min(c,u)-max(a,x)<1e-6 or min(d,v)-max(b,z)<1e-6, layout)
                    faces.append((x,z,u,v))
            for i in (-2.55,2.55):
                for j in (-2.55,2.55):
                    self.assertEqual(1,sum(x<i<u and z<j<v for x,z,u,v in faces),layout)

    def test_used_shape_textures_match_assembled_block_atlases(self):
        for block, materials in bindings().items():
            atlas = json.loads((ASSETS/"blocktypes"/(block+".json")).read_text(encoding="utf-8-sig"))["textures"]
            for alias, source in materials.items():
                with self.subTest(block=block, alias=alias):
                    binding = atlas.get(alias,{}).get("base")
                    if (block,alias) == ("small-flywheel","stone"):
                        self.assertIn("{rock}",binding)
                        binding = binding.replace("{rock}","granite")
                    self.assertEqual(source, binding)

    def test_recipe_outputs_are_shipped(self):
        for material in ("oiled-timber","planed-timber","worked-copper","forged-iron","brushed-brass","kiln-brick"):
            self.assertTrue((ASSETS/"textures"/"block"/(material+".png")).is_file())

    def test_brick_courses_cross_the_door_openings_at_the_same_height(self):
        for name in ("foundry/tower", "steam/hearth-inventory", "steam/burner-inventory"):
            shape = json.loads((SHAPES / "block" / (name + ".json")).read_text())
            pieces = [p for p in walk(shape["elements"]) if p.get("faces", {}).get("north", {}).get("texture") == "#brick"]
            self.assertGreater(len(pieces), 3)
            for part in pieces:
                for side in ("north", "east", "south", "west"):
                    face = part["faces"][side]
                    self.assertEqual(0, face.get("rotation", 0))
                    self.assertTrue(all(0 <= value <= 16 for value in face["uv"]))
                    self.assertEqual(face["uv"][1::2], part["faces"]["north"]["uv"][1::2])
            if name == "foundry/tower":
                uv = {p["name"]: p["faces"]["north"]["uv"] for p in pieces}
                self.assertEqual(uv["lintel"][3], uv["jamb-0"][1])
                self.assertEqual(uv["jamb-0"][3], uv["front-sill"][1])

    def test_inlaid_sectors_stay_on_the_ring_and_leave_the_wreck_gap(self):
        for name in ("generator","wreck"):
            data = json.loads((SHAPES/"block/rift"/(name+".json")).read_text())
            rotor = next(e for e in data["elements"] if e["name"]=="copper-rotor")
            sectors = [part for part in rotor["children"] if part["name"].startswith("copper-rotor-facing-")]
            indices = {int(part["name"].split("-")[-1]) for part in sectors}
            self.assertEqual(set(range(32)) - ({6,7,8,9} if name=="wreck" else set()), indices)
            self.assertEqual(8 if name=="generator" else 7,
                             sum(e["name"].endswith("-index") for e in walk(sectors)))

    def test_mounted_sprinkler_has_a_continuous_spindle_and_four_open_nozzles(self):
        def parts(name):
            data = json.loads((SHAPES/"block"/("sprinkler-"+name+".json")).read_text())
            return {e["name"]:e for e in walk(data["elements"])}
        body,rotor = parts("body"), parts("rotor")
        self.assertEqual(body["rotor-pin"]["from"][1],rotor["rotor-hub"]["to"][1])
        self.assertEqual(4,sum(key.endswith("-orifice") for key in rotor))
        for side in ("left-yoke","right-yoke"):
            self.assertLess(body[side]["from"][1],body["distributor"]["to"][1])
            self.assertGreater(body[side]["to"][1],body["inlet-collar"]["from"][1])


if __name__=="__main__":
    print(json.dumps(bindings(),indent=2))
