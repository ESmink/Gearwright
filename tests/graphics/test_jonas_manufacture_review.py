import json
import copy
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT/"tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models import jonas_manufacture as runtime
from graphics.review import jonas_manufacture as jonas
from graphics.review.lateral_drive_clearance import intersects, posed_boxes


class JonasManufactureReviewTests(unittest.TestCase):
    def test_comparator_scale_has_a_solid_back_and_distinct_overlapping_faces(self):
        for state in ("empty", "oscillator", "gearbox"):
            shape = compile_shape(runtime.model(state)[0])
            face = next(el for el in shape["elements"] if el["name"] == "phase-scale")
            parts = {child["name"]: child for child in face["children"]}
            previous = None
            for index in range(-8, 9):
                rim = parts[f"phase-scale-brass-rim-{index}"]
                tile = parts[f"phase-scale-porcelain-tile-{index}"]
                tick = parts[f"phase-scale-tick-{index}"]
                self.assertLess(tick["from"][2], tile["from"][2])
                self.assertGreater(tick["to"][2], tile["from"][2])
                self.assertLess(tile["from"][2], rim["from"][2])
                self.assertLess(rim["from"][2], tile["to"][2])
                self.assertLess(tile["to"][2], rim["to"][2])
                depths = (rim["to"][2], rim["from"][2], tile["from"][2])
                if previous:
                    for a, b in zip(previous, depths, strict=True):
                        self.assertGreater(abs(a - b), .01)
                previous = depths

    def test_native_spindle_uses_an_unrotated_pivot_and_preserves_the_shape_at_rest(self):
        gear = {"name":"tested-gear", "from":[2.1, 3.2, 1.4], "to":[3.5, 6.0, 3.8],
                "rotationOrigin":[2.75, 4.0, 2.0], "rotationZ":30,
                "children":[{"name":"tooth", "from":[0, .5, 0], "to":[.6, .9, .8]}]}
        before = {"elements":[gear], "animations":[{"quantityframes":1, "keyframes":[]}]}
        after = copy.deepcopy(before)
        jonas.spindle_pivots(after["elements"], {"tested-gear"})
        sleeve = after["elements"][0]
        self.assertEqual("sample-tested-gear", sleeve["name"])
        self.assertEqual(sleeve["from"], sleeve["rotationOrigin"])
        self.assertEqual(sleeve["to"], sleeve["rotationOrigin"])
        for original, wrapped in zip(posed_boxes(before, 0), posed_boxes(after, 0), strict=True):
            self.assertEqual(original[0], wrapped[0])
            self.assertLess(abs(original[2]-wrapped[2]).max(), 1.e-10)
            self.assertLess(abs(original[3]-wrapped[3]).max(), 1.e-10)

    def test_empty_vise_is_already_open_and_only_the_reduction_runs(self):
        doc = compile_shape(runtime.model("empty")[0])
        keys = doc["animations"][0]["keyframes"]
        live = {"gear-axis-0-rotor", "compound-rotor", "gear-axis-1-rotor"}
        for key in keys:
            for name, pose in key["elements"].items():
                if name not in live:
                    self.assertEqual(keys[0]["elements"][name], pose)
            self.assertEqual(0, key["elements"]["front-jaw"]["offsetZ"])
            self.assertEqual(0, key["elements"]["back-jaw"]["offsetZ"])
        for name in live:
            self.assertNotEqual(keys[0]["elements"][name], keys[1]["elements"][name])

    def test_friction_wheels_and_brake_dog_turn_with_their_shafts(self):
        doc = compile_shape(runtime.model("gearbox")[0])
        def find(parts, name):
            for part in parts:
                if part["name"] == name:
                    return part
                found = find(part.get("children", []), name)
                if found:
                    return found
        for shaft in ("output-quill", "brake-shaft-rotor"):
            rotor = find(doc["elements"], shaft)
            self.assertTrue(any(p["name"].startswith(shaft+"-tyre") for p in rotor["children"]))
        self.assertTrue(any(p["name"].startswith("brake-shaft-rotor-driving-dog") for p in rotor["children"]))

    def test_jaws_lock_before_spinning_and_release_after_the_weight_returns(self):
        for state in ("oscillator", "gearbox"):
            turns = 18 if state == "gearbox" else 12
            doc, _, _ = jonas.mechanism(state)
            frames = doc["animations"][0]["keyframes"]
            self.assertEqual(list(range(97)), [key["frame"] for key in frames])
            for frame in frames:
                n, pose = frame["frame"], frame["elements"]
                angle = pose["gear-axis-0-rotor"]["rotationZ"]
                self.assertAlmostEqual(360*turns*n/96,angle)
                expected = 360*turns*max(0,min(74,n-12))/(96*4)
                self.assertAlmostEqual(expected,pose["output-quill"]["rotationZ"])
                self.assertAlmostEqual(-angle/2, pose["compound-rotor"]["rotationZ"])
                self.assertAlmostEqual(angle/4, pose["gear-axis-1-rotor"]["rotationZ"])
                self.assertAlmostEqual(pose["output-clutch"]["offsetZ"],pose["selector"]["offsetX"])
                self.assertAlmostEqual(pose["output-quill"]["rotationZ"],pose["output-clutch"]["rotationZ"])
                if 12 <= n <= 86:
                    self.assertAlmostEqual(-1.035,pose["selector"]["offsetX"])
                self.assertAlmostEqual(-pose["front-jaw"]["offsetZ"], pose["back-jaw"]["offsetZ"])
                if 12 <= n <= 86:
                    self.assertEqual(0, pose["front-jaw"]["offsetZ"])
                else:
                    self.assertEqual(0, pose["reaction-frame"]["rotationX"])
                    self.assertGreater(pose["selector"]["offsetX"],-1.035)
                if 57 <= n <= 74:
                    self.assertAlmostEqual(pose["phase-scale-reference"]["rotationZ"],
                                           pose["phase-scale-work"]["rotationZ"])
            self.assertGreater(frames[38]["elements"]["reaction-frame"]["rotationX"], 12)

    def test_loaded_weight_and_link_clear_drawers_legs_ways_and_slotted_bed(self):
        doc, _, _ = jonas.mechanism("gearbox")
        for frame in (0, 22.5, 28, 33.5, 38, 42, 51, 74, 81.5, 96):
            boxes = posed_boxes(doc, frame)
            moving = [b for b in boxes if b[0].startswith(("reaction-frame-link", "reaction-frame-offset",
                      "reaction-frame-hanger", "reaction-frame-weight", "reaction-frame-keeper"))]
            fixed = [b for b in boxes if b[0].startswith(("drawer-", "pattern-chest", "chest-bottom",
                     "leg-", "shoe-", "stretcher", "top-", "apron-", "way-", "stop-"))]
            for part in moving:
                self.assertGreaterEqual(part[5][1], 0)
                for other in fixed:
                    if (part[6] > other[5]).all() and (other[6] > part[5]).all():
                        self.assertFalse(intersects(part, other), (frame, part[0], other[0]))

    def test_revision_only_replaces_the_managed_review(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(jonas, "render"):
            repo = Path(temp).resolve()
            current = jonas.build(repo, repo)
            (current/"old-preview").touch()
            self.assertEqual(current, jonas.build(repo, repo))
            self.assertFalse((current/"old-preview").exists())
            self.assertEqual([current], list(current.parent.iterdir()))
            self.assertFalse((repo/"assets").exists())
            manifest = json.loads((current/".gearwright-review.json").read_text())
            self.assertEqual([jonas.COMPARATOR], manifest["candidates"])
            self.assertEqual("prove", manifest["animations"][0])
            self.assertTrue(manifest["decision"]["runtimePromotion"])
