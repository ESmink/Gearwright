"""Decoded Worldspike variation, finite edges and impact character."""
import itertools
from pathlib import Path
import sys
import unittest
import av
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/audio'))
import worldspike_sound_assets as sounds


def decode(name):
    with av.open(str(sounds.base.OUTPUT / (name + '.ogg'))) as container:
        return np.concatenate([f.to_ndarray().reshape(-1) for f in container.decode(audio=0)])


class WorldspikeSoundTests(unittest.TestCase):
    def test_decoded_catalogue_and_finite_edges(self):
        sounds.verify()
        for name, (cue, _) in sounds.ASSETS.items():
            with self.subTest(asset=name):
                samples = decode(name)
                self.assertEqual(len(samples), round(sounds.SECONDS[cue] * sounds.base.RATE))
                self.assertLess(abs(float(samples.mean())), .001)
                self.assertLess(max(abs(float(samples[0])), abs(float(samples[-1]))), .002)
                self.assertLess(sounds.base.waveform_profile(samples)['energyAbove6000Hz'], .003)

    def test_variants_change_material_detail(self):
        for cue in sounds.SECONDS:
            clips = [decode(cue + ('' if i == 0 else f'-{i + 1}')) for i in range(4)]
            for a, b in itertools.combinations(clips, 2):
                self.assertLess(abs(float(np.corrcoef(a, b)[0, 1])), .97)

    def test_impact_has_low_body_and_settles(self):
        for i in range(4):
            suffix = '' if i == 0 else f'-{i + 1}'
            impact = decode('worldspike-impact' + suffix)
            selector = decode('worldspike-selector' + suffix)
            power = np.abs(np.fft.rfft(impact)) ** 2
            frequencies = np.fft.rfftfreq(len(impact), 1 / sounds.base.RATE)
            self.assertGreater(float(power[frequencies < 500].sum() / power.sum()), .85)
            self.assertGreater(float(np.sum(impact**2) / np.sum(selector**2)), 12)
            self.assertLess(float(np.sum(impact[-round(.3*sounds.base.RATE):]**2) / np.sum(impact**2)), .01)
