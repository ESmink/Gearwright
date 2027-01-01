"""Export matched-gain before/after WAV reels from the preserved local baseline.

Run with --capture before a rebuild, then without arguments after the build.
The fixed generated/workshop-audio-review/current folder holds both versions
at matching playback gains and the timeline. Only --inspect levels raw inputs.
"""

import argparse
from pathlib import Path
import json
import shutil
import wave
import zipfile
import hashlib

import av
import numpy as np

from machine_sound_assets import ROOT, RATE, OUTPUT, WORKSHOP, soften

REVIEW = ROOT / 'generated/workshop-audio-review/current'
REELS = {
    'workshop': [(name, 0, seconds, 1 if name == 'rift-breach' else
                  .20 if name in ('wash-stroke', 'vat-stir', 'comparator-drive') else .34)
                 for name, seconds in WORKSHOP.items()],
    'heat': [('hearth', 17, 5, .5), ('steam-drive', 17, 5, .5)],
    'mechanisms': [('sender-work', 0, 1.6, .34), ('receiver-work', 0, 1.6, .34),
                   ('router-turn', 0, 1, .34), ('outlet-arrival', 0, .9, .34),
                   ('router-prepare', 0, .4, .34),
                   ('pressure-creak1', 0, 1.8, .16), ('pump-valve', 0, .14, .20),
                   ('ratchet-pawl', 0, .1, .12), ('ratchet-engage', 0, .4, .17)],
    'survey': [('cartography-arm', 0, .12, .34), ('cartography-cam', 0, .1, .34),
               ('cartography-clutch', 0, .09, .34), ('cartography-stamp', 0, .2, .34),
               ('worldspike-selector', 0, .18, .25), ('worldspike-hoist', 0, .32, .34),
               ('worldspike-release', 0, .65, .34), ('worldspike-impact', 0, 1.8, .55)],
    'air': [('airflow', 17, 5, .4), ('bellows', 17, 5, .5)],
    'water': [('water-pipe', 17, 3, .5), ('water-outlet', 17, 3, .5),
              ('water-sprinkler', 17, 3, .5), ('water-irrigator', 17, 3, .5)],
    'bearings': [('flywheel', 17, 4, .32), ('pump-mechanism', 17, 4, .36),
                 ('transmission-bearing', 17, 4, .16)]}


def profile(assets):
    import machine_sound_assets as base
    import cartography_sound_assets as table
    import worldspike_sound_assets as spike

    bank = base.Bank(assets)
    for i, name in enumerate(base.LOOPS + base.EVENT_ASSETS):
        if name in base.LOOPS:
            continue
        seed = 8100 + base.ACCEPTED_SEED_ORDER.index(name) if name in base.ACCEPTED_SEED_ORDER else 8200 + i
        report(name, base.make_event(name, seed, bank))
    for family in (table, spike):
        for name, (cue, variant) in family.ASSETS.items():
            report(name, family.make_cue(cue, variant, bank))


def report(name, values):
    import machine_sound_assets as base
    stats = base.waveform_profile(values)
    before = REVIEW / 'before/machines' / (name + '.ogg')
    old = base.tone_share(excerpt(before, 0, len(values) / RATE)) if before.is_file() else 0
    hz = np.fft.rfftfreq(len(values), 1/RATE)
    power = abs(np.fft.rfft(values)) ** 2
    print(f'{name:24s} tone {old:.3f} -> {stats["toneShare"]:.3f}  flat {stats["midbandFlatness"]:.2f}  '
          f'peak50 {stats["peak50msRms"]:.2f}  low {power[hz < 500].sum()/power.sum():.2f}'
          f'  dynamics {stats["envelopeVariation"]:.3f}')


def excerpt(path: Path, start: float, seconds: float) -> np.ndarray:
    parts = []
    count = 0
    with av.open(str(path)) as container:
        for frame in container.decode(audio=0):
            parts.append(frame.to_ndarray().reshape(-1))
            count += len(parts[-1])
            if count >= round((start + seconds) * RATE):
                break
    clip = np.concatenate(parts)[round(start * RATE):round((start + seconds) * RATE)].copy()
    # Some historical short cues lost their final codec block. Keep reel
    # positions equal with silence rather than inventing the missing tail.
    return np.pad(clip, (0, max(0, round(seconds * RATE) - len(clip))))


def write(path, parts):
    with wave.open(str(path), 'wb') as output:
        output.setnchannels(1)
        output.setsampwidth(2)
        output.setframerate(RATE)
        output.writeframes((np.concatenate(parts).clip(-1, 1) * 32767).astype('<i2').tobytes())


def inspect(assets, references):
    from water_sound_sources import decode

    parts = []
    for ref in references:
        clip = decode(assets / 'survival/sounds' / (ref + '.ogg'))
        levels = np.sqrt(np.mean(np.pad(clip, (0, -len(clip) % 1200)).reshape(-1, 1200) ** 2, axis=1))
        active = np.flatnonzero(levels > .09 * levels.max())
        print(f'{ref:32s} {len(clip)/RATE:6.2f}s   active {active[0]/20:.2f}-{(active[-1]+1)/20:.2f}'
              f'   loudest {levels.argmax()/20:.2f}   '
              + ''.join(' .:-=+*#%@'[int(9 * x)] for x in (levels/levels.max())[:60]))
        parts.extend((soften(clip[:RATE*2].copy(), .001, .025) * (.7 / abs(clip).max()), np.zeros(7200)))
    write(REVIEW / 'sources.wav', parts)


def compare_package(package):
    """Compare decoded samples, ignoring randomized Ogg container serial numbers."""
    def sample_hash(stream):
        digest = hashlib.sha256()
        with av.open(stream) as container:
            for frame in container.decode(audio=0):
                digest.update(frame.to_ndarray().tobytes())
        return digest.digest()

    with zipfile.ZipFile(package) as archive:
        changed = []
        for cue in sorted(OUTPUT.glob('*.ogg')):
            name = 'assets/gearwright/sounds/machines/' + cue.name
            if name not in archive.namelist():
                changed.append(cue.name)
                continue
            with archive.open(name) as prior:
                if sample_hash(prior) != sample_hash(str(cue)):
                    changed.append(cue.name)
        print('Changed recordings', changed)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--compare-package', type=Path, help='Compare decoded waveforms against an earlier package')
    parser.add_argument('--breach', action='store_true', help='Audition the four decoded rupture warnings at game gain')
    parser.add_argument('--capture', action='store_true', help='Save the current machine assets once before a remaster')
    parser.add_argument('--inspect', type=Path, help='Installed assets directory for a source audition')
    parser.add_argument('--profile', type=Path, help='Compare dry cue spectra before encoding')
    parser.add_argument('references', nargs='*')
    args = parser.parse_args()
    REVIEW.mkdir(parents=True, exist_ok=True)
    if args.compare_package:
        compare_package(args.compare_package)
        return
    if args.breach:
        write(REVIEW / 'breach.wav', [part for suffix in ('', '-2', '-3', '-4')
              for part in (excerpt(OUTPUT / f'rift-breach{suffix}.ogg', 0, WORKSHOP['rift-breach']), np.zeros(RATE//4))])
        return
    if args.profile:
        profile(args.profile)
        return
    if args.inspect:
        inspect(args.inspect, args.references)
        return
    if args.capture:
        shutil.copytree(OUTPUT, REVIEW / 'before/machines')
    timeline = {}
    for reel, clips in REELS.items():
        for version, directory in (('before', REVIEW / 'before/machines'), ('after', OUTPUT)):
            if version == 'before' and reel in ('workshop', 'heat'):
                continue
            if args.capture and version == 'after':
                continue
            parts, entries, cursor = [], [], 0
            for name, start, seconds, gain in clips:
                clip = excerpt(directory / (name + '.ogg'), start, seconds)
                if seconds > 2:
                    soften(clip, .02, .035)
                clip *= gain
                entries.append({'cue': name, 'start': round(cursor / RATE, 3),
                                'seconds': seconds, 'sourceOffset': start, 'playbackGain': gain})
                pause = np.zeros(round(.45 * RATE))
                parts.extend((clip, pause))
                cursor += len(clip) + len(pause)
            filename = f'{reel}-{version}.wav'
            write(REVIEW / filename, parts)
            timeline[filename] = entries
            print(f'{filename}: {cursor / RATE:.1f}s')
    (REVIEW / 'timeline.json').write_text(json.dumps(timeline, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
