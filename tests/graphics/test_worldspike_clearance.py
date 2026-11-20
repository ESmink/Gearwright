import unittest

import numpy as np

from graphics.models.parts.worldspike import FRAME_COUNT, mechanism_audit, skeleton_shape, temporal_shape
from tools.graphics.audit_worldspike import competing_faces, intersections


class WorldspikeClearanceTests(unittest.TestCase):
    maxDiff = None

    def test_counterweights_drives_and_bands_clear_the_strike(self):
        frames = [*range(FRAME_COUNT), *np.arange(260.5, 300, 1)]
        collisions = intersections(temporal_shape(), frames)

        def carriage(name):
            return name.startswith(('ballast-crosshead', 'carrier-guide', 'central-striker')) or any(
                part in name for part in ('grounded-counterweight', 'weight-band', 'crosshead-arm', 'crosshead-foot'))

        def drive(name):
            return name.startswith(('sliding-input-pinion', 'working-temporal-gear', 'hoist-wheel',
                                    'input-journal', 'temporal-journal', 'power-input-shaft',
                                    'selector-fork', 'input-sliding-selector'))

        def forbidden(a, b):
            return ((carriage(a) and drive(b)) or (carriage(b) and drive(a))
                    or ('-band-plate-' in a and '-band-plate-' in b)
                    or (a.startswith('drum-') and '-band-end-key' not in a and '-band-plate-' in b)
                    or (a.startswith(('hoist-wheel-', 'pawl-arm', 'pawl-loaded-toe')) and b.startswith('thrust-crown'))
                    or ('-journal-' in a and b.endswith(('through-shaft', 'input-shaft', 'cross-pin')))
                    or ('-journal-' in b and a.endswith(('through-shaft', 'input-shaft', 'cross-pin'))))

        unwanted = {pair: result for pair, result in collisions.items() if forbidden(*pair)}
        self.assertEqual({}, unwanted)
        self.assertTrue(mechanism_audit()['passed'])

    def test_skeleton_and_winding_surfaces_do_not_compete(self):
        self.assertEqual({}, competing_faces(skeleton_shape(), [0]))
        frames = [*range(0, 261, 15), *range(261, 301, 2), 330]
        self.assertEqual({}, competing_faces(temporal_shape(), frames))


if __name__ == '__main__':
    unittest.main()
