"""Clearance, shaft alignment and motion of the workshop reserve drives."""
import math
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT))
sys.path.insert(0,str(ROOT/"tools/graphics"))

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.geometry import bounds, triangles
from gearwright_graphics.compiler import compile_shape
from graphics.models.large_flywheel import build
from graphics.models.timber_drives import CIRCUIT, DISTANCE, JOURNAL, PULLEY, SLOPE, belt, guided, guided_skid, track
from graphics.review.roller_skid import FPS, INPUT, cycle


def walk(nodes):
    for node in nodes:
        yield node
        yield from walk(node.get("children",[]))


def parts(model):
    return {element["name"]: element for element in walk(model["elements"])}


class ShaftReserveTests(unittest.TestCase):
    def test_bell_brace_pins_intersect_the_front_yoke_and_the_bell_frame(self):
        for shape in build().outputs.values():
            mesh = triangles(compile_shape(shape))
            hanging = "hanging" in shape.id
            def extent(name):
                return bounds([t for t in mesh if t.name == name])
            def overlaps(left,right):
                lo,hi = extent(left)
                a,b = extent(right)
                self.assertTrue(all(lo<b) and all(hi>a),(left,right))
            overlaps("alarm-foot-strap","bed-yoke--1-tie--1" if hanging else "bed-yoke--1-brace-1")
            overlaps("alarm-heel-strap","alarm-crown" if hanging else "alarm-bridge")
            for joint in ("foot","heel"):
                overlaps(f"alarm-{joint}-strap",f"alarm-{joint}-pin")
                overlaps(f"alarm-{joint}-strap","alarm-support")
            self.assertLess(extent("alarm-support")[1][2]*16-8,-4.54)

    def test_roller_has_a_continuous_spindle_and_closed_metal_bands(self):
        model = parts(compile_shape(guided()))
        rod = model["carrier-roll-rod"]
        for direction in (-1,1):
            journal = model[f"carrier-roll-journal-{direction}"]
            self.assertLess(journal["from"][2],rod["to"][2])
            self.assertGreater(journal["to"][2],rod["from"][2])
            for section in (rod,journal):
                self.assertLessEqual(section["to"][2]-section["from"][2],16)
                self.assertEqual(len(section["faces"]),6)
            for side in (-1,1):
                for i in range(12):
                    facet = model[f"carrier-roll-spool-{direction}-ring-{side}-{i}"]
                    self.assertGreaterEqual(facet["to"][0]+1e-5,facet["to"][1]*math.tan(math.pi/12))
                    self.assertLessEqual(facet["from"][1],journal["to"][0])

    def test_wheel_is_centered_and_clears_the_frame_for_a_full_turn(self):
        for shape in build().outputs.values():
            wheel = compile_shape(shape)
            model = parts(wheel)
            self.assertEqual(model["rotor"]["rotationOrigin"],[8,8,8])
            self.assertEqual(model["rotor-shaft"]["from"][2],-8)
            self.assertEqual(model["rotor-shaft"]["to"][2],8)
            self.assertEqual(36,sum(name.startswith("rotor-tyre-") for name in model))
            self.assertEqual(6,sum(name.endswith("-root") for name in model))
            faces = triangles(wheel)
            lo,hi = bounds(faces)
            self.assertTrue(all(lo.round(10) >= [-2,-2,0]) and all(hi.round(10) <= [3,3,1]),(lo,hi))
            points = [tuple(p*16-8) for t in faces if t.name.startswith("rotor-") and t.name!="rotor-shaft"
                      for p in t.vertices]
            self.assertLess(max(math.hypot(x,y) for x,y,z in points),37.4)
            # The stationary yokes and their shoes must straddle the swept rim.
            nearest = min(abs(p[2]*16-8) for t in faces if t.name.startswith("bed-yoke-") for p in t.vertices)
            self.assertLess(max(abs(z) for x,y,z in points),nearest)

    def test_bell_hammer_lifts_once_and_the_outward_weight_misses_the_feeler(self):
        wheel = compile_shape(next(iter(build().outputs.values())))
        model = parts(wheel)
        clips = {a["code"]: a for a in wheel["animations"]}
        rocker = model["alarm-rocker"]
        gap = model["alarm-bell-3"]["from"][1] - rocker["from"][1] - model["alarm-rocker-head"]["to"][1]
        self.assertAlmostEqual(0,gap)
        for code in ("run","clear"):
            poses = [evaluate_animation(clips[code],f/2) for f in range(129)]
            self.assertEqual(360,poses[-1]["rotor"]["rotationZ"])
            angles = [p["alarm-rocker"]["rotationZ"] for p in poses]
            self.assertEqual(angles[0],angles[-1])
            if code=="run":
                self.assertEqual(1,angles[:-1].count(min(angles)))
                self.assertAlmostEqual(-9.1,min(angles))
                self.assertEqual(0,max(angles))
            else:
                self.assertEqual(set(angles),{0})
                radius = model["rotor-dog-weight"]["from"][1] + poses[0]["rotor-dog"]["offsetY"]
                edge = model["alarm-rocker-feeler"]["to"]
                self.assertGreater(radius,math.hypot(rocker["from"][0]+edge[0],rocker["from"][1]+edge[1]))

    def test_upper_roller_turns_twice_per_drum_revolution(self):
        machine = compile_shape(guided())
        nodes = parts(machine)
        self.assertEqual(nodes["front"]["rotationOrigin"],[8,8,8])
        self.assertEqual(nodes["rear"]["rotationOrigin"],[8,8,24])
        r = nodes["front-hide-0"]["to"][1]
        radius = nodes["carrier-roll-spool-1-tyre-0"]["to"][1]
        self.assertEqual(r,2*radius)
        self.assertAlmostEqual(nodes["carrier"]["rotationOrigin"][1]-8,r+radius)
        for f in range(32):
            pose = evaluate_animation(machine["animations"][0],f/2)
            self.assertEqual(-2*pose["front"]["rotationZ"],pose["carrier-roll"]["rotationZ"])

    def test_seated_skid_preserves_contact_through_a_failed_retry_and_pickup(self):
        clip = compile_shape(guided_skid(INPUT/FPS, cycle()))["animations"][0]
        poses = [key["elements"] for key in clip["keyframes"]]
        for pose in poses:
            self.assertEqual(pose["carrier"]["rotationY"], 0)
            self.assertEqual(pose["carrier"]["offsetY"], 0)
        def advance(frame, part):
            return poses[frame+1][part]["rotationZ"]-poses[frame][part]["rotationZ"]
        for frame in range(FPS, 5*FPS):
            self.assertEqual(advance(frame, "rear"), 0)
            self.assertGreater(advance(frame, "front"), 0)
            self.assertTrue(-2*advance(frame, "front") < advance(frame, "carrier-roll") < 0)
        self.assertLess(advance(105, "carrier-roll"), advance(85, "carrier-roll"))
        for part in ("front", "rear", "carrier-roll"):
            self.assertAlmostEqual(advance(0, part), advance(len(poses)-2, part), places=3)
            travel = poses[-1][part]["rotationZ"]-poses[0][part]["rotationZ"]
            self.assertAlmostEqual(math.remainder(travel, 360), 0, places=5)

    def test_guides_lift_the_two_ends_in_opposite_directions_on_a_speed_cutoff(self):
        machine = compile_shape(guided())
        model = parts(machine)
        self.assertLess(model["front-axle"]["to"][2]+8,24+model["rear-axle"]["from"][2])
        for frame in range(65):
            pose = evaluate_animation(machine["animations"][0],frame)
            yaw = math.radians(pose["carrier"]["rotationY"])
            height = pose["carrier"]["offsetY"]
            ends = [sign*JOURNAL*math.tan(yaw) for sign in (-1,1)]
            self.assertAlmostEqual(height,abs(ends[0])*SLOPE,places=5)
            if frame in range(17,48):
                self.assertEqual(pose["rear"]["rotationZ"],180)
                self.assertTrue(ends[0]<0<ends[1])
                self.assertLess(height+12.65+1.6,16)
            else:
                self.assertAlmostEqual(height,0)
                self.assertEqual(pose["front"]["rotationZ"]%360,pose["rear"]["rotationZ"]%360)
            if frame==32:
                self.assertGreater(height,1.25)
                self.assertLess(ends[1]+1.4,4.67)
        lo,hi = bounds(triangles(machine))
        self.assertTrue(all(lo.round(8)>=0) and all(hi.round(8)<=[1,1,2]),(lo,hi))

    def test_laces_travel_two_pulley_turns_without_leaving_the_hide(self):
        self.assertAlmostEqual(CIRCUIT,math.tau*PULLEY*2)
        doc = compile_shape(belt())
        lo,hi = bounds(triangles(doc))
        self.assertTrue(all(lo.round(8)>=0) and all(hi.round(8)<=[2,1,1]),(lo,hi))
        for i in range(256):
            x,y,a = track(CIRCUIT*i/256)
            self.assertAlmostEqual(PULLEY,math.hypot(x-min(DISTANCE,max(0,x)),y))
            for k in (0,1):
                lace = evaluate_animation(doc["animations"][0],i/4)[f"belt-lace-{k}"]
                x,y = lace["offsetX"],lace["offsetY"]
                self.assertLess(abs(math.hypot(x-min(DISTANCE,max(0,x)),y)-PULLEY),.03)
