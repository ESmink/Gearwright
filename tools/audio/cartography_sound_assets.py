"""Original finite Cartography Table contacts; never rebuilds accepted machine assets."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import tempfile

import numpy as np

import machine_sound_assets as base


ROOT = Path(__file__).resolve().parents[2]
MANIFEST = Path(__file__).with_name('cartography-sounds.manifest.json')
SECONDS = {'cartography-arm': .12, 'cartography-cam': .10,
           'cartography-clutch': .09, 'cartography-stamp': .20}
ASSETS = {cue + ('' if variant == 0 else f'-{variant + 1}'): (cue, variant)
          for cue in SECONDS for variant in range(4)}


def builder_digest():
    return hashlib.sha256('\n'.join(path.read_text(encoding='utf-8') for path in
        (Path(__file__), Path(base.__file__))).encode('utf-8')).hexdigest()


def make_cue(cue, variant):
    rng = np.random.default_rng(60403 + list(SECONDS).index(cue) * 97 + variant * 1301)
    values = np.zeros(round(SECONDS[cue] * base.RATE))

    def hit(material, time, gain, seconds=.065):
        base.add(values, base.contact(material, rng, gain, seconds), round(time * base.RATE))

    if cue == 'cartography-arm':
        # A loaded tooth seats, followed by softer opposing gear and bearing
        # contacts. Brief leather grain is below the dry material bodies.
        hit('iron', .006, .115, .055)
        hit('brass', .012, .065, .05)
        hit('wood', .024, .045)
        hit('leather', .041, .05, .055)
        base.add(values, base.surface_motion(.075, rng, 'leather', .16), round(.016 * base.RATE))
    elif cue == 'cartography-cam':
        hit('brass', .005, .085, .045)
        hit('leather', .013, .12, .055)
        hit('wood', .030, .055, .055)
        base.add(values, base.surface_motion(.06, rng, 'brass', .12), round(.014 * base.RATE))
    elif cue == 'cartography-clutch':
        hit('leather', .004, .14, .055)
        hit('iron', .007, .07, .045)
        hit('wood', .025, .04, .05)
    elif cue == 'cartography-stamp':
        # Compressed paper against the desk: one broad damped body, paper
        # fibres and a tiny wooden settling response; no metallic ring.
        hit('leather', .005, .26, .11)
        hit('wood', .008, .26, .12)
        t = np.arange(round(.08 * base.RATE)) / base.RATE
        paper = base.noise(.08, rng, 450, 1700) * np.exp(-t / .018) * .022
        base.add(values, base.soften(paper, .004, .018), round(.008 * base.RATE))
        hit('wood', .055, .035, .07)
        hit('leather', .080, .025, .065)
    else:
        raise ValueError(cue)
    # A damped response avoids squeak-like ringing while preserving the
    # separate small contacts. Every file has its own force/material seed.
    values -= values.mean()
    values = base.soften(values, .004, .014)
    # Vorbis has a short transform preroll: leave genuine silence before the
    # stamp's larger force so its pre-echo cannot touch the file boundary.
    if cue == 'cartography-stamp':
        padding = round(.014 * base.RATE)
        values = np.r_[np.zeros(padding), values[:-padding]]
        base.soften(values, .004, .020)
    correction = np.sin(np.linspace(0, np.pi, len(values))) ** 2
    values -= correction * (values.sum() / correction.sum())
    return values


def verify():
    manifest = json.loads(MANIFEST.read_text(encoding='utf-8'))
    if manifest['schemaVersion'] != 1 or manifest['builderSha256'] != builder_digest():
        raise ValueError('Cartography sound source or manifest version changed; rebuild its finite cues')
    if set(manifest['files']) != {name + '.ogg' for name in ASSETS}:
        raise ValueError('Cartography sound manifest has an unexpected asset catalogue')
    for name, (cue, _) in ASSETS.items():
        path = base.OUTPUT / (name + '.ogg')
        entry = manifest['files'][path.name]
        if base.digest(path) != entry['sha256'] or base.ogg_info(path) != entry['format']:
            raise ValueError(f'Cartography sound differs from its manifest: {path.name}')
        if abs(entry['format']['seconds'] - SECONDS[cue]) > .0001:
            raise ValueError(f'Incorrect finite contact duration: {path.name}')
        stats = base.decoded_checks(path, False)
        if stats['decodedPeak'] > .6 or stats['decodedRms'] > .1:
            raise ValueError(f'Cartography contact is too loud: {path.name}')
    print(f'Verified {len(ASSETS)} original Cartography Table contact variants.')


def build():
    encoders = base.vorbis_encoders()
    if not encoders:
        raise RuntimeError('A PyAV Vorbis encoder is required')
    manifest = {'schemaVersion': 1, 'builderSha256': builder_digest(),
                'source': 'Original Gearwright synthesis; no sampled recordings.',
                'playback': 'Finite contacts driven by authoritative rig displacement and boundary crossings; no loop.',
                'files': {}}
    with tempfile.TemporaryDirectory(prefix='gearwright-cartography-audio-') as temporary:
        for name, (cue, variant) in ASSETS.items():
            path = Path(temporary) / (name + '.ogg')
            base.encode(path, make_cue(cue, variant), encoders[0])
            stats = base.decoded_checks(path, False)
            manifest['files'][path.name] = {'kind': 'informational', 'sha256': base.digest(path),
                'format': base.ogg_info(path), **stats}
            print(f'{name}: peak {stats["decodedPeak"]:.3f}, RMS {stats["decodedRms"]:.3f}')
        base.OUTPUT.mkdir(parents=True, exist_ok=True)
        for name in manifest['files']:
            (base.OUTPUT / name).write_bytes((Path(temporary) / name).read_bytes())
    MANIFEST.write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    verify()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build', action='store_true')
    parser.add_argument('--verify', action='store_true')
    arguments = parser.parse_args()
    if arguments.build:
        build()
    else:
        verify()
