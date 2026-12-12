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
        self.assertAlmostEqual(rift.PITCH+rift.PINION,math.dist(wheel,pinion))
        track = rift.PITCH-.46
        for side in (-1,1):
            roller = nodes[f"support-roller-{side}"]["rotationOrigin"][:2]
            self.assertAlmostEqual(track+track/8,math.dist(wheel,roller),places=4)
        for name, count in (("copper-rotor",32),("input-pinion",8)):
            self.assertEqual(count,sum(key.startswith(name+"-tooth-") for key in nodes))
        for frame in shape["animations"][0]["keyframes"]:
            pose = frame["elements"]
            turn = pose["copper-rotor"]["rotationZ"]
            self.assertEqual(-4*turn,pose["input-pinion"]["rotationZ"])
            self.assertEqual(-8*turn,pose["support-roller-1"]["rotationZ"])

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
