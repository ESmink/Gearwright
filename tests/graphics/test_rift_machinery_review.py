import json
import math
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT/"tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.review import rift_machinery as rift


def elements(tree):
    for element in tree:
        yield element
        yield from elements(element.get("children", []))


def ring(state):
    root = rift.new_model("ring")
    rift.generator(root, state, animated=state=="stable")
    return compile_shape(root.shape)


class RiftReviewTests(unittest.TestCase):
    def test_creative_rift_reuses_ring_in_pink_without_a_recipe_or_drops(self):
        assets = ROOT/"assets/gearwright"
        creative = json.loads((assets/"blocktypes/creative-rift.json").read_text())
        normal = json.loads((assets/"blocktypes/rift-generator.json").read_text())
        for key in ("shapeInventory", "shapeByType", "guiTransform", "behaviors", "creativeinventory"):
            self.assertEqual(creative[key], normal[key])
        self.assertEqual(creative["drops"], [])
        self.assertTrue(creative["attributes"]["handbook"]["include"])
        for metal in ("copper","plate","bronze"):
            self.assertEqual(creative["textures"][metal]["base"], "gearwright:block/creative-enamel")
        self.assertTrue((assets/"textures/block/creative-enamel.png").is_file())
        for recipe in (assets/"recipes").rglob("*.json"):
            self.assertNotIn("creative-rift", recipe.read_text(encoding="utf-8"), recipe)

    def test_stabilizer_steam_leaves_the_weather_alone(self):
        system = (ROOT/"code/Rifts/RiftWorkshopSystem.cs").read_text()
        self.assertNotIn("OnGetClimate", system)
        self.assertNotIn(".Rainfall", system)

    def test_block_atlas_bindings_cover_moving_and_static_shapes(self):
        assets = ROOT/"assets/gearwright"
        for block, shapes in (("generator", ("generator","wreck")), ("stabilizer", ("stabilizer","running"))):
            document = json.loads((assets/f"blocktypes/rift-{block}.json").read_text())
            for shape in shapes:
                model = json.loads((assets/f"shapes/block/rift/{shape}.json").read_text())
                for key, path in model["textures"].items():
                    self.assertEqual(document["textures"][key]["base"], path)

    def test_pinion_and_rollers_meet_the_ring_and_turn_at_their_contact_ratios(self):
        shape = ring("stable")
        nodes = {e["name"]: e for e in elements(shape["elements"])}
        wheel = nodes["copper-rotor"]["rotationOrigin"][:2]
        pinion = nodes["input-pinion"]["rotationOrigin"][:2]
        rear = nodes["rear-axle"]["rotationOrigin"]
        idler = nodes["left-idler"]["rotationOrigin"]
        self.assertEqual([8, 8], rear[:2])
        self.assertAlmostEqual(2*rift.PINION,math.dist(pinion,rear[:2]))
        self.assertAlmostEqual(rear[2], nodes["input-pinion"]["rotationOrigin"][2] +
                               nodes["input-pinion-transfer"]["rotationOrigin"][2])
        self.assertAlmostEqual(rift.PITCH+rift.PINION,math.dist(wheel,pinion))
        self.assertAlmostEqual(rift.PITCH+rift.PINION,math.dist(wheel,idler[:2]))
        self.assertLessEqual(idler[0]+math.hypot(rift.PINION+.34,.43),32)
        track = rift.PITCH-.46
        for side in (-1,1):
            roller = nodes[f"support-roller-{side}"]["rotationOrigin"][:2]
            self.assertAlmostEqual(track+track/8,math.dist(wheel,roller),places=4)
        for name, count in (("copper-rotor",32),("input-pinion",8),("rear-axle",8),
                            ("input-pinion-transfer",8),("left-idler",8)):
            self.assertEqual(count,sum(key.startswith(name+"-tooth-") for key in nodes))
        # A tooth centered on the line joining the shafts must face a gap.
        for first, a, count, second, b in (
                ("copper-rotor", wheel, 32, "input-pinion", pinion),
                ("copper-rotor", wheel, 32, "left-idler", idler),
                ("rear-axle", rear, 8, "input-pinion-transfer", pinion)):
            angle = math.degrees(math.atan2(a[0]-b[0], b[1]-a[1]))
            phase = (angle-nodes[first+"-tooth-0"].get("rotationZ",0))*count/360
            phase += (angle+180-nodes[second+"-tooth-0"].get("rotationZ",0))*8/360
            self.assertAlmostEqual(.5,phase%1)
        for frame in shape["animations"][0]["keyframes"]:
            pose = frame["elements"]
            turn = pose["copper-rotor"]["rotationZ"]
            self.assertEqual(4*turn,pose["rear-axle"]["rotationZ"])
            self.assertEqual(-4*turn,pose["input-pinion"]["rotationZ"])
            self.assertEqual(-4*turn,pose["left-idler"]["rotationZ"])
            self.assertEqual(-8*turn,pose["support-roller-1"]["rotationZ"])
            self.assertEqual(0,pose["dial-spindle"]["rotationZ"])

    def test_guides_straddle_the_ring_and_leave_running_clearance(self):
        nodes = {e["name"]:e for e in elements(ring("stable")["elements"])}
        wheel = nodes["copper-rotor"]["rotationOrigin"]
        front = wheel[2]+nodes["copper-rotor-facing-0-pin"]["from"][2]
        back = wheel[2]+nodes["copper-rotor-bearing-track-0"]["to"][2]
        for side in (-1, 1):
            for label in ("face","back"):
                key = f"guide-{side}-{label}"
                at = nodes[key]["from"]
                shoe = nodes[key+"-shoe"]
                gap = (front-at[2]-shoe["to"][2] if label == "face" else at[2]+shoe["from"][2]-back)
                self.assertGreater(gap, 0)
                self.assertLess(gap, .2)
                self.assertTrue(rift.PITCH-1.6 < math.dist(at[:2], wheel[:2]) < rift.PITCH-.46)
                self.assertAlmostEqual(2.88, at[1]+nodes[key+"-upright"]["from"][1])

    def test_aperture_is_clear_for_the_native_depth_and_color_pass(self):
        for state in ("idle","forming","stable","decaying","unstable","breached"):
            nodes = {e["name"] for e in elements(ring(state)["elements"])}
            self.assertNotIn("contained-aperture", nodes)
            self.assertFalse(any("violet-edge" in name for name in nodes))
            self.assertEqual(state=="breached","fallen-rim-section" in nodes)
            self.assertEqual(28 if state=="breached" else 32,sum(n.startswith("copper-rotor-tooth-") for n in nodes))

    def test_only_the_fork_and_its_outlets_rotate_under_steam(self):
        root = rift.new_model("tip-jets")
        rift.stabilizer(root, animated=True)
        shape = compile_shape(root.shape)
        nodes = {e["name"]:e for e in elements(shape["elements"])}
        self.assertIn("pipe-flange",nodes)
        self.assertIn("dial",nodes)
        moving = {e["name"] for e in elements(nodes["rotating-fork"]["children"])}
        self.assertNotIn("dial",moving)
        self.assertIn("rotating-fork-tip-1",moving)
        self.assertIn("rotating-fork-tangential-jet--1",moving)
        self.assertIn("rotating-fork-tangential-jet-1",moving)
        self.assertEqual({"rotating-fork"},set(shape["animations"][0]["keyframes"][-1]["elements"]))
