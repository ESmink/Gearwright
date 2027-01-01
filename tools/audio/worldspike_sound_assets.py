"""Finite Worldspike cues. Does not modify other machine recordings."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import tempfile
import numpy as np
import machine_sound_assets as base

MANIFEST = Path(__file__).with_name('worldspike-sounds.manifest.json')
SECONDS = {'worldspike-selector': .18, 'worldspike-hoist': .32,
           'worldspike-release': .65, 'worldspike-impact': 1.8}
ASSETS = {cue + ('' if n == 0 else f'-{n+1}'): (cue,n)
          for cue in SECONDS for n in range(4)}


def builder_digest():
    return hashlib.sha256((Path(__file__).read_text(encoding='utf-8') + base.builder_digest()).encode()).hexdigest()


def make_cue(cue, variant, bank):
    take = base.Performance(bank, 711026 + 7919*list(SECONDS).index(cue) + variant*101)
    rng = take.rng
    values = np.zeros(round(SECONDS[cue]*base.RATE))
    def hit(material, time, gain, seconds=.09):
        base.add(values,take.contact(material, gain,seconds),round(time*base.RATE))
    if cue == 'worldspike-selector':
        hit('leather',.018,.13,.07)
        hit('brass',.029,.085,.065)
        hit('wood',.052,.07,.08)
        hit('iron',.072,.025,.055)
    elif cue == 'worldspike-hoist':
        # An iron cog loads its maple felloe. The bronze screw nut carries
        # the steady ram load between these intermittent seating sounds.
        hit('wood',.018,.11,.13)
        hit('iron',.031,.056,.078)
        base.add(values,take.motion(.16, 'brass',.12),round(.06*base.RATE))
        hit('wood',.203,.027,.095)
    elif cue == 'worldspike-release':
        hit('leather',.018,.13,.1)
        hit('wood',.067,.095,.11)
        # The lever eases both bronze nut halves off the loaded screw at
        # 0.33 s. The unloaded cam reaches the end of its throw at 0.53 s.
        base.add(values,take.motion(.26, 'brass',.16),round(.075*base.RATE))
        hit('brass',.333,.09,.10)
        base.add(values, bank.catch('return', variant, .13, .022), round(.308 * base.RATE))
        hit('iron',.525,.08,.085)
        base.add(values, bank.catch('throw', variant, .105, .02), round(.518 * base.RATE))
        hit('wood',.541,.075,.10)
    elif cue == 'worldspike-impact':
        hit('iron',.025,.19,.13)
        hit('wood',.036,.29,.19)
        hit('leather',.04,.24,.18)
        base.add(values, take.cut('stone', .43, .052, (.38, .56), (0, .012)), round(.035 * base.RATE))
        base.add(values, take.cut('shell', .36, .061, (.41, .56), (0, .012)), round(.029 * base.RATE))
        # Broadband low ground body, quickly damped, then irregular rubble
        # and frame settling. No oscillator or sustained pitched resonance.
        t = np.arange(round(1.4*base.RATE))/base.RATE
        body = base.noise(1.4,rng,32,210)*np.exp(-t/.21)*.24
        base.add(values,base.soften(body,.018,.18),round(.03*base.RATE))
        for time,gain in ((.15,.10),(.27,.075),(.43,.05),(.69,.035),(.96,.022), (1.27,.012)):
            hit('wood',time+rng.uniform(-.009,.009),gain,.17)
            hit('leather',time+.025,gain*.65,.12)
            chips = take.cut('grit', .21, gain * .26, (.46, .71), (0, .072))
            base.add(values, chips, round((time + rng.uniform(.002, .05)) * base.RATE))
    else:
        raise ValueError(cue)
    targets = {'worldspike-selector': .029, 'worldspike-hoist': .022,
               'worldspike-release': .025, 'worldspike-impact': .056}
    values = base.finish(values, targets[cue], .60 if cue == 'worldspike-impact' else .26)
    base.soften(values,.012,.05)
    correction = np.sin(np.linspace(0,np.pi,len(values)))**2
    values -= correction * values.sum()/correction.sum()
    return values


def verify():
    manifest=json.loads(MANIFEST.read_text(encoding='utf-8'))
    if manifest['schemaVersion']!=1 or manifest['builderSha256']!=builder_digest():
        raise ValueError('Worldspike audio source changed; rebuild its finite cues')
    if set(manifest['files'])!={name+'.ogg' for name in ASSETS}:
        raise ValueError('Unexpected Worldspike sound catalogue')
    for name,(cue,_) in ASSETS.items():
        path=base.OUTPUT/(name+'.ogg'); entry=manifest['files'][path.name]
        if base.digest(path)!=entry['sha256'] or base.ogg_info(path)!=entry['format']:
            raise ValueError('Worldspike sound differs from manifest: '+path.name)
        if abs(entry['format']['seconds']-SECONDS[cue])>.0001:
            raise ValueError('Incorrect duration: '+path.name)
        stats=base.decoded_checks(path,False)
        if stats['decodedPeak']>.8 or stats['decodedRms']>.12:
            raise ValueError('Worldspike recording exceeds headroom: '+path.name)
    print(f'Verified {len(ASSETS)} Worldspike sound variants.')


def build(game_assets):
    bank = base.Bank(game_assets)
    encoders=base.vorbis_encoders()
    if not encoders:
        raise RuntimeError('A PyAV Vorbis encoder is required')
    manifest={'schemaVersion':1,'builderSha256':builder_digest(),
              'source':'Gearwright composition using original Sound contacts and processed Vintage Story recordings.',
                'materialSources': bank.provenance,
              'playback':'Finite cues; hoist follows authoritative displacement and stops on stall. No looping bed.',
              'files':{}}
    with tempfile.TemporaryDirectory(prefix='gearwright-worldspike-audio-') as temporary:
        for name,(cue,variant) in ASSETS.items():
            path=Path(temporary)/(name+'.ogg')
            base.encode(path,make_cue(cue, variant, bank),encoders[0])
            stats=base.decoded_checks(path,False)
            manifest['files'][path.name]={'kind':'informational','sha256':base.digest(path),
                'format':base.ogg_info(path),**stats}
            print(f'{name}: peak {stats["decodedPeak"]:.3f}, RMS {stats["decodedRms"]:.3f}')
        base.OUTPUT.mkdir(parents=True,exist_ok=True)
        for name in manifest['files']:
            (base.OUTPUT/name).write_bytes((Path(temporary)/name).read_bytes())
    MANIFEST.write_text(json.dumps(manifest,indent=2)+'\n',encoding='utf-8')
    verify()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--game-assets', type=Path)
    parser.add_argument('--build',action='store_true')
    parser.add_argument('--verify',action='store_true')
    args = parser.parse_args()
    if args.build:
        if not args.game_assets:
            parser.error('--build requires --game-assets')
        build(args.game_assets)
    else:
        verify()
