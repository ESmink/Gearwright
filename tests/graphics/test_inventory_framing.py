"""Inventory views need to fit when stationary and when spun in the handbook."""
from pathlib import Path
import sys
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/"tools/graphics"))

from audit_inventory import SLOT, geometry, machines, measure


class InventoryFramingTests(unittest.TestCase):
    def test_all_multiblocks_have_a_centered_and_readable_inventory_view(self):
        names = set()
        for name,base,transform in machines(all_sizes=True):
            with self.subTest(machine=name):
                names.add(name)
                _,_,points = geometry(base)
                pivot = np.array([transform["origin"][k] for k in "xyz"])
                center = (points.min(axis=0)+points.max(axis=0))*.5
                np.testing.assert_allclose(pivot,center,atol=.015)
                slots = measure(points,transform)
                # Screen-space bounding box, in UI pixels at the standard scale.
                self.assertLess(float(np.abs(slots[0,0]).max()),.6)
                self.assertGreater(float(slots[0,1].max()),SLOT*.68)
                self.assertLess(float(slots[:,2].max()),SLOT/2-2)
        self.assertTrue({"roller","belt","opening-bloomery","steamengine","large-flywheel",
                         "crucible-furnace","rift-generator","creative-rift","ground-surveyor","cartography-table",
                         "jonas-comparator","process-vat","shaking-table","rift-stabilizer",
                         "small-flywheel"}.issubset(names))
