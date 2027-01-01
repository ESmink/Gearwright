import json
import math
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT/"tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models import opening_bloomery as runtime
from graphics.review import opening_bloomery as hearth


def nodes(elements):
    for item in elements:
        yield item
        yield from nodes(item.get("children", []))


class OpeningBloomeryTests(unittest.TestCase):
    def test_strap_stands_proud_of_posts_and_rear_collar_clears_the_upper_band(self):
        for hot in (False, True):
            parts = {p["name"]: p for p in compile_shape(runtime.model(hot))["elements"]}
            for z in ("2.38", "14.1"):
                left = parts[f"stile-{z}-0"]["from"][0]
                right = parts[f"stile-{z}-1"]["to"][0]
                self.assertLess(parts["strap-left"]["from"][0], left - .05)
                self.assertGreater(parts["strap-right"]["to"][0], right + .05)
            self.assertGreater(parts["fuel-collar"]["to"][2], parts["girdle-back"]["to"][2] + .05)

    def test_single_managed_review_and_no_runtime_files(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(hearth, "render"):
            repo = Path(temp).resolve()
            current = repo/"generated/opening-bloomery-review/current"
            hearth.build(repo, repo)
            (current/"obsolete").touch()
            hearth.build(repo, repo)
            self.assertEqual([current], list(current.parent.iterdir()))
            self.assertFalse((current/"obsolete").exists())
            self.assertFalse((repo/"assets").exists())
            manifest = json.loads((current/".gearwright-review.json").read_text())
            self.assertEqual(manifest["managedPath"], current.relative_to(repo).as_posix())
            self.assertTrue(manifest["decision"]["runtimePromotion"])

    def test_heat_only_lights_the_inner_faces_and_not_the_cold_grate(self):
        for hot in (True,False):
            shape = hearth.compile_shape(hearth.model(hot))
            parts = {e["name"]:e for e in nodes(shape["elements"])}
            self.assertEqual(hot,"coals-0" in parts)
            for name in ("left-tile","right-tile","chute-hot-floor","rear-tile","port-glow-0","left-slit"):
                self.assertEqual(hot,parts[name]["faces"]["north"].get("glow",0)>100)
            self.assertLess(parts["sole"]["to"][2],16)
            self.assertLess(parts["flue-lip-back"]["to"][1],32)
            self.assertNotIn("workpiece",parts)
            self.assertNotIn("ingot",shape["textures"])

    def test_idle_is_open_and_the_rake_stays_engaged(self):
        from graphics.models.opening_bloomery import PITCH, SPLIT
        shape = hearth.compile_shape(hearth.model())
        parts = {e["name"]:e for e in nodes(shape["elements"])}
        pin = parts["ram-bearing"]["from"][2]
        teeth = [n for name,n in parts.items() if name.startswith("ram-cog-")]
        frames = shape["animations"][0]["keyframes"]
        self.assertEqual(49,len(frames))
        for frame in frames:
            pose = frame["elements"]
            push = -pose["ram"]["offsetZ"]
            travel = pose["right"]["offsetX"]
            self.assertAlmostEqual(travel,-pose["left"]["offsetX"],places=4)
            self.assertAlmostEqual(travel,min(frame["frame"],16)*SPLIT/16,places=4)
            for gear,offset in (("gate-bearing-pinion",travel),("ram-bearing-drive",push)):
                self.assertAlmostEqual(offset,math.radians(pose[gear]["rotationZ"])*PITCH,places=4)
            self.assertLess(min(n["from"][2] for n in teeth)-push,pin)
            self.assertGreater(max(n["to"][2] for n in teeth)-push,pin)
            if frame["frame"]<=16:
                self.assertEqual(0,push)
        self.assertAlmostEqual(10.93,push)
