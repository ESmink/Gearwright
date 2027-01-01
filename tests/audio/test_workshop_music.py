"""Playback asset shared by the client soundtrack and the Resonator."""
import json
from pathlib import Path
import unittest

import av
import numpy as np


ASSETS = Path(__file__).resolve().parents[2] / 'assets/gearwright'


def load(relative):
    return json.loads((ASSETS / relative).read_text(encoding='utf-8'))


class WorkshopMusicTests(unittest.TestCase):
    def test_single_track_matches_craftable_rackable_resonator_item(self):
        track, = load('music/musicconfig.json')['tracks']
        self.assertEqual(track['$type'], 'Gearwright.Audio.WorkshopMusicTrack, Gearwright')
        self.assertEqual(track['onPlayList'], 'survival|creative')
        self.assertEqual(track['minSunlight'], 0)
        self.assertEqual(track['file'], 'gearwright:the-last-turn')
        self.assertGreater(track['startPriority']['avg'], 1)
        self.assertLess(track['startPriority']['avg'], 2)

        item = load('itemtypes/tuningcylinder-lastturn.json')
        recipe = load('recipes/grid/tuningcylinder-lastturn.json')
        self.assertEqual(item['code'], 'tuningcylinder-lastturn')
        self.assertEqual(recipe['ingredientPattern'], 'P,B,P')
        self.assertEqual(recipe['ingredients']['P']['code'], 'game:paper-parchment')
        self.assertEqual(recipe['ingredients']['B']['code'], 'game:metalplate-brass')
        self.assertEqual(recipe['output'], {'type': 'item', 'code': 'gearwright:' + item['code']})
        self.assertEqual(item['maxstacksize'], 1)
        attrs = item['attributes']
        lang = load('lang/en.json')
        self.assertIn('The Last Turn', lang['item-' + item['code']])
        section, = attrs['handbook']['extraSections']
        self.assertIn('Resonator', lang[section['text'].removeprefix('gearwright:')])
        self.assertIs(attrs['isPlayableDisc'], True)
        self.assertIs(attrs['scrollrackable'], True)
        domain, stem = track['file'].split(':')
        self.assertEqual(attrs['musicTrack'], f'{domain}:music/{stem}.ogg')
        self.assertTrue((ASSETS / 'music' / (stem + '.ogg')).is_file())

    def test_instrumental_has_headroom_and_a_quiet_ending(self):
        with av.open(str(ASSETS / 'music/the-last-turn.ogg')) as container:
            stream = container.streams.audio[0]
            self.assertEqual(stream.codec_context.name, 'vorbis')
            self.assertEqual(stream.layout.name, 'stereo')
            rate = stream.rate
            song = np.concatenate([frame.to_ndarray() for frame in container.decode(audio=0)], axis=1)
        self.assertAlmostEqual(song.shape[1] / rate, 120, delta=.05)
        self.assertTrue(np.isfinite(song).all())
        self.assertLess(float(np.max(abs(song))), .97)
        rms = float(np.sqrt(np.mean(song ** 2)))
        self.assertTrue(.025 < rms < .16)
        self.assertLess(float(np.sqrt(np.mean(song[:, -rate // 10:] ** 2))), rms * .05)
        for start in range(0, 120, 10):
            window = song[:, rate*start:rate*(start+10)]
            self.assertGreater(float(np.sqrt(np.mean(window ** 2))), rms * .03)
