"""Material takes from Vintage Story and Gearwright's original workshop recordings."""

from __future__ import annotations

import hashlib
from pathlib import Path

import numpy as np

from water_sound_sources import RATE, decode

CATCHES = Path(__file__).with_name('sources') / 'workshop-catches.wav'
CATCH_GROUPS = ('throw', 'return', 'latch', 'bolt')
GEARS = CATCHES.with_name('mill-gears.wav')

# Source bands keep the weight of each material but roll off ringing treble.
# The cuts below are in seconds of the source, before speed changes.
SOURCES = {
    'train': ('effect/gearbox_turn', 105, 3650),
    'wheel': ('effect/planetary_gears', 85, 2700),
    'flank': ('effect/gears', 180, 3350),
    'shell': ('block/heavymetal-hit', 75, 2650),
    'slide': ('block/chute', 150, 3200),
    'switch': ('effect/woodswitch', 125, 3650),
    'block': ('block/wood-tool', 90, 2800),
    'frame': ('block/planks', 60, 1800),
    'hide': ('block/leather', 80, 2250),
    'press': ('held/bookclose1', 55, 1900),
    'paper': ('held/bookturn1', 280, 3700),
    'strain': ('block/woodcreak_1', 90, 3100),
    'fold': ('block/bellowslarge/bellowlarge-in1', 100, 2350),
    'expel': ('block/bellowslarge/bellowlarge-out1', 80, 2500),
    'air': ('effect/bellows', 65, 1400),
    'stone': ('effect/stonecrush', 95, 3200),
    'grit': ('block/gravel', 155, 3400),
    'stream': ('environment/creek', 320, 2600),
    'wash': ('block/waterwheel-water', 230, 3300),
    'splash': ('environment/smallsplash', 120, 3100),
    'fire': ('environment/fire', 65, 2150),
    'ember': ('environment/fireplace', 90, 2650),
    'pour': ('pourmetal', 100, 2900),
}


def band(values, low, high):
    hz = np.fft.rfftfreq(len(values), 1 / RATE)
    response = (1 - np.exp(-(hz / low) ** 2)) / np.sqrt(1 + (hz / high) ** 10)
    return np.fft.irfft(np.fft.rfft(values) * response, n=len(values))


class Bank:
    def __init__(self, assets: Path):
        self.clips = {}
        self.provenance = {}
        self.assets = assets

    def get(self, name):
        if name not in self.clips:
            source, low, high = SOURCES[name]
            ref = 'survival/sounds/' + source + '.ogg'
            path = self.assets / ref
            values = decode(path)
            if not np.isfinite(values).all() or np.max(abs(values)) < 1e-6:
                raise ValueError('Missing signal in ' + ref)
            self.provenance[name] = dict(reference=ref.replace('/', ':', 1),
                                         sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                                         seconds=round(len(values) / RATE, 4))
            self.clips[name] = band(values, low, high)
        return self.clips[name]

    def catch(self, group, variant, seconds, gain):
        """One of four independent 160 ms takes per action. Never loop a contact."""
        if 'catches' not in self.clips:
            samples = decode(CATCHES)
            self.clips['catches'] = samples.reshape(len(CATCH_GROUPS), 4, round(.16 * RATE))
            self.provenance['catches'] = dict(reference='gearwright:sources/workshop-catches.wav',
                sha256=hashlib.sha256(CATCHES.read_bytes()).hexdigest(), seconds=len(samples) / RATE)
        raw = self.clips['catches'][CATCH_GROUPS.index(group), variant]
        # Leave the irregular movement into the stop intact. Damp the low
        # ringing part of the longer bolt throws and soften the pawl edge.
        low, high = {'throw': (95, 3200), 'return': (140, 2650),
                     'latch': (190, 3500), 'bolt': (155, 2100)}[group]
        values = band(raw, low, high)[:round(seconds * RATE)]
        t = np.arange(len(values)) / RATE
        values *= np.minimum(1, t / .004) ** 2 * np.minimum(1, (seconds - t) / .025) ** 2
        values *= np.exp(-t / (.055 if group == 'bolt' else .095))
        return level(values, gain)

    def gear(self, group, variant, seconds, gain):
        """Four wooden loads, four returns, then four longer iron runs."""
        if 'gears' not in self.clips:
            samples = decode(GEARS)
            self.provenance['gears'] = dict(reference='gearwright:sources/mill-gears.wav',
                sha256=hashlib.sha256(GEARS.read_bytes()).hexdigest(), seconds=len(samples) / RATE)
            wood, iron = np.split(samples, [8 * round(.36 * RATE)])
            self.clips['gears'] = {'load': wood.reshape(8, -1)[:4], 'release': wood.reshape(8, -1)[4:],
                                   'roll': iron.reshape(4, round(.68 * RATE))}
        raw = self.clips['gears'][group][variant]
        # Preserve the uneven tooth spacing when fitting a movement to its phase.
        n = round(seconds * RATE)
        source = min(len(raw), round(n * 1.18))
        values = np.interp(np.linspace(0, source - 1, n), np.arange(source), raw[:source])
        values = band(values, 105, 2350 if group == 'roll' else 1850)
        edge = min(n // 3, round(.024 * RATE))
        values[:120] *= np.sin(np.linspace(0, np.pi / 2, 120)) ** 2
        values[-edge:] *= np.cos(np.linspace(0, np.pi / 2, edge)) ** 2
        return level(values, gain)


def level(values, target):
    return values * (target / max(1e-8, np.sqrt(np.mean(values ** 2))))


class Performance:
    def __init__(self, bank, seed):
        self.bank = bank
        self.rng = np.random.default_rng(seed)

    def cut(self, source, seconds, gain, speed=(.72, .98), region=None, edges=(.004, .014)):
        """Choose a fresh part of a recording, preserving its internal transients."""
        clip = self.bank.get(source)
        count = round(seconds * RATE)
        step = self.rng.uniform(*speed)
        end = len(clip) - 1 - (count - 1) * step
        first, last = (0, end) if region is None else (region[0] * RATE, min(region[1] * RATE, end))
        if last < first:
            raise ValueError(f'Cut exceeds the inspected source: {source}, {seconds}s')
        x = self.rng.uniform(first, last) + step * np.arange(count)
        index = x.astype(int)
        values = clip[index] + (clip[index + 1] - clip[index]) * (x - index)
        for edge, samples in zip(edges, (values, values[::-1])):
            n = min(round(edge * RATE), count // 2)
            samples[:n] *= np.sin(np.linspace(0, np.pi / 2, n)) ** 2
        return level(values, gain)

    def contact(self, material, strength=1., seconds=.085):
        # The leading face, supporting frame and reflected contact have
        # independent grain. No oscillators, slides in pitch or tuned modes.
        face, body, origin, weight = {
            'iron': ('train', 'shell', None, .48),
            'brass': ('flank', 'switch', None, .29),
            'wood': ('block', 'frame', (0, .018), .68),
            'leather': ('hide', 'press', (.012, .073), .76),
        }[material]
        impact = self.cut(face, seconds, 1, region=origin, edges=(.0018, .012))
        seat = self.cut(body, seconds, 1, (.63, .87), (.18, .24) if body == 'press' else (0, .009))
        t = np.arange(len(impact)) / RATE
        response = impact * np.exp(-t / self.rng.uniform(.012, .025))
        response += seat * weight * np.exp(-t / .036)
        return level(response, strength * .24)

    def motion(self, seconds, material, gain):
        """Irregular short, overlapping grains from the loaded surfaces."""
        source = {'iron': 'wheel', 'brass': 'train', 'wood': 'strain', 'leather': 'hide'}[material]
        values = np.zeros(round(seconds * RATE))
        offset = 0
        while offset < len(values):
            span = self.rng.uniform(.048, .135)
            grain = self.cut(source, span, self.rng.uniform(.55, 1), (.52, .83),
                             (0, .40) if source == 'strain' else None, (.021, .034))
            n = min(len(grain), len(values) - offset)
            values[offset:offset+n] += grain[:n]
            offset += round(len(grain) * self.rng.uniform(.55, 1.15))
        return level(values * np.sin(np.linspace(0, np.pi, len(values))) ** 1.4, gain * .016)
