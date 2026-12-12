import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools/graphics"))

from gearwright_graphics.compiler import compile_shape
from graphics.models.liquid_fuel_burner import ENDS, piece


def cuboids(name):
    return {element["name"]: element for element in compile_shape(piece(name))["elements"]}


class BurnerTests(unittest.TestCase):
    def test_all_rail_ends_match_the_next_tile_in_both_states(self):
        for state in ("lit", "cold"):
            for name, (front, back) in ENDS.items():
                boxes = cuboids(f"{name}-{state}")
                for x in (5, 11):
                    rail = boxes[f"rail-{x}"]
                    self.assertEqual(rail["from"], [x-.82, 11.84, 1.55 if front else 0])
                    self.assertEqual(rail["to"], [x+.82, 12.66, 14.45 if back else 16])
                    for side in (-1, 1):
                        lip = boxes[f"rail-lip-{x}-{side}"]
                        self.assertEqual([lip["from"][2], lip["to"][2]], [rail["from"][2], rail["to"][2]])

    def test_lit_ports_have_a_clear_view_from_above_with_a_deck_below(self):
        for name, (front, back) in ENDS.items():
            base = cuboids("base" if name == "single" else "base-" + name)
            rails = cuboids(name + "-lit")
            deck = rails["refractory-deck"]
            self.assertGreater((deck["to"][0]-deck["from"][0])*(deck["to"][2]-deck["from"][2]), .97*16*16)
            bars = [e for k, e in base.items() if "grate-" in k]
            self.assertEqual(len(bars), 7)
            self.assertEqual("front-seat" in base, front)
            self.assertEqual("rear-seat" in base, back)
            flames = [e for k, e in rails.items() if k.startswith("tip-")]
            self.assertTrue(flames)
            for flame in flames:
                self.assertGreater(flame["to"][1], 15)
                self.assertLess(flame["to"][1], 16)
                self.assertTrue(all(b["to"][0] < flame["from"][0] or b["from"][0] > flame["to"][0] for b in bars))
            self.assertFalse(any(k.startswith(("flame-", "tip-")) for k in cuboids(name + "-cold")))
