"""Finite table contacts, source variation and quiet decoded material detail."""

import itertools
from pathlib import Path
import sys
import unittest

import av
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/audio'))
import cartography_sound_assets as sounds


def decode(name):
    with av.open(str(sounds.base.OUTPUT / (name + '.ogg'))) as container:
        return np.concatenate([frame.to_ndarray().reshape(-1) for frame in container.decode(audio=0)])


class CartographySoundTests(unittest.TestCase):
    def test_manifest_and_decoded_assets(self):
        sounds.verify()
        for name, (cue, _) in sounds.ASSETS.items():
            with self.subTest(cue=name):
                values = decode(name)
                self.assertEqual(len(values), round(sounds.SECONDS[cue] * sounds.base.RATE))
                self.assertLess(abs(float(values.mean())), .001)
                profile = sounds.base.waveform_profile(values)
                self.assertLess(profile['energyAbove6000Hz'], .003)
                self.assertLess(profile['peak50msRms'], .2)
                # Material detail must settle within the finite contact.
                tail = values[round(len(values) * .8):]
                self.assertLess(float(np.sum(tail ** 2) / np.sum(values ** 2)), .025)

    def test_contact_variation_changes_source_not_only_pitch(self):
        for cue in sounds.SECONDS:
            clips = [decode(cue + ('' if i == 0 else f'-{i + 1}')) for i in range(4)]
            for first, second in itertools.combinations(clips, 2):
                self.assertLess(abs(float(np.corrcoef(first, second)[0, 1])), .97)

    def test_stamp_is_a_damped_body_and_clutches_remain_small(self):
        for variant in range(4):
            stamp = sounds.make_cue('cartography-stamp', variant)
            clutch = sounds.make_cue('cartography-clutch', variant)
            self.assertGreater(float(np.sum(stamp ** 2)), float(np.sum(clutch ** 2)) * 3)
            power = abs(np.fft.rfft(stamp)) ** 2
            frequencies = np.fft.rfftfreq(len(stamp), 1 / sounds.base.RATE)
            self.assertGreater(float(power[frequencies < 500].sum() / power.sum()), .8)
