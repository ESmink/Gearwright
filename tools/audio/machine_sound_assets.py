"""Reproducible machine sounds: original layers and inspected Vintage Story recordings."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import struct
import tempfile

import numpy as np

from workshop_foley import Bank, Performance, band, level


ROOT = Path(__file__).resolve().parents[2]
RATE = 24000
DURATION = 240
OUTPUT = ROOT / 'assets/gearwright/sounds/machines'
MANIFEST = Path(__file__).with_name('machine-sounds.manifest.json')
ACCEPTED_LOOPS = ('airflow', 'bellows', 'water-pipe', 'water-outlet', 'water-sprinkler', 'water-irrigator')
ACCEPTED_EVENTS = ('sender-work', 'receiver-work', 'router-turn', 'pressure-creak1', 'pressure-creak2', 'pressure-creak3',
                   'router-prepare', 'outlet-arrival')
ACCEPTED_VARIED = ('sender-work', 'receiver-work', 'router-turn', 'router-prepare')
CONTACTS = ('pump-valve', 'ratchet-pawl', 'ratchet-engage')
WORKSHOP = {'wash-stroke': .28, 'vat-stir': .42, 'comparator-drive': .19, 'comparator-brake': .35,
            'bloom-door': .37, 'bloom-rake': .36, 'cast-gate': .25, 'cast-drop': .32,
            'cast-pour': .83, 'burner-light': .78, 'rift-open': .85, 'rift-breach': 1.65}
LOOPS = ACCEPTED_LOOPS + ('flywheel', 'pump-mechanism', 'transmission-bearing', 'hearth', 'steam-drive')
STROKES = {'flywheel-hub': .21, 'bellows-link': .25, 'piston-return': .31}
BASE_EVENTS = ACCEPTED_EVENTS + CONTACTS + tuple(WORKSHOP)
EVENTS = BASE_EVENTS + tuple(STROKES)
WORK_SECONDS = {**WORKSHOP, **STROKES, 'sender-work': 1.6, 'receiver-work': 1.6, 'router-turn': 1., 'router-prepare': .4,
                'outlet-arrival': .9, 'pump-valve': .14, 'ratchet-pawl': .10, 'ratchet-engage': .40}
VARIED_WORK = ACCEPTED_VARIED + CONTACTS + tuple(WORKSHOP) + tuple(STROKES)
WORK_VARIATIONS = 4


def recordings(family):
    return tuple(family) + tuple(f'{base}-{i}' for base in family if base in VARIED_WORK
                                 for i in range(2, WORK_VARIATIONS + 1))


# Append new families after the existing variations to preserve recording seeds.
EVENT_ASSETS = recordings(BASE_EVENTS) + recordings(STROKES)
ACCEPTED_SEED_ORDER = ACCEPTED_LOOPS + ACCEPTED_EVENTS + tuple(
    f'{name}-{variant}' for name in ACCEPTED_VARIED for variant in range(2, WORK_VARIATIONS + 1))


def event_kind(name: str) -> str:
    return name.rsplit('-', 1)[0] if name not in EVENTS else name


def vorbis_encoders() -> list[str]:
    import av
    available = []
    for name in ("libvorbis", "vorbis"):
        if name not in av.codecs_available:
            continue
        try:
            av.Codec(name, "w")
        except av.codec.codec.UnknownCodecError:
            continue
        available.append(name)
    return available


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def builder_digest() -> str:
    # Source checkouts may use CRLF or LF; both represent the same generator.
    sources = (Path(__file__), Path(__file__).with_name('water_sound_sources.py'),
               Path(__file__).with_name('workshop_foley.py'))
    return hashlib.sha256('\n'.join(path.read_text(encoding='utf-8') for path in sources).encode('utf-8')).hexdigest()


def noise(seconds: float, rng: np.random.Generator, low: float, high: float) -> np.ndarray:
    count = round(seconds * RATE)
    frequencies = np.fft.rfftfreq(count, 1 / RATE)
    response = (1 - np.exp(-(frequencies / low) ** 2)) / np.sqrt(1 + (frequencies / high) ** 8)
    values = np.fft.irfft(np.fft.rfft(rng.normal(size=count)) * response, n=count)
    return values / max(float(np.sqrt(np.mean(values ** 2))), 1e-9)


def drift(count: int, rng: np.random.Generator, knots: int, low: float, high: float) -> np.ndarray:
    values = rng.uniform(low, high, knots)
    return np.interp(np.arange(count), np.linspace(0, count, knots + 1), np.r_[values, values[0]])


def soften(values: np.ndarray, attack: float = .012, release: float = .05) -> np.ndarray:
    for seconds, front in ((attack, True), (release, False)):
        count = min(round(seconds * RATE), len(values) // 2)
        ramp = np.sin(np.linspace(0, np.pi / 2, count)) ** 2
        if front:
            values[:count] *= ramp
        else:
            values[-count:] *= ramp[::-1]
    return values


def add(values: np.ndarray, event: np.ndarray, offset: int, *, wrap: bool = False) -> None:
    # Only continuous beds may wrap. A late work contact must never appear
    # before its mechanism moves at the beginning of the recording.
    if wrap:
        offset %= len(values)
        size = min(len(event), len(values) - offset)
        values[offset:offset + size] += event[:size]
        if size < len(event):
            add(values, event[size:], 0, wrap=True)
    else:
        start, end = max(0, offset), min(len(values), offset + len(event))
        if end > start:
            values[start:end] += event[start - offset:end - offset]


def frame_stop(values: np.ndarray, take: Performance, time: float, gain: float) -> None:
    """Loaded wood frame, fitting contact, then a softer settling rebound."""
    add(values, take.contact('wood', gain, .09), round(time * RATE))
    add(values, take.contact('iron', gain * .22, .055), round((time + .007) * RATE))
    add(values, take.contact('wood', gain * .18, .045), round((time + .033) * RATE))


def gear_contacts(values: np.ndarray, take: Performance, start: float, end: float,
                  teeth: int, gain: float, eased: bool = True) -> None:
    # Teeth are spaced in angular/tray displacement. Invert the model's smooth
    # stroke so contacts accelerate and decelerate with the actual mechanism.
    rng = take.rng
    positions = (np.arange(teeth) + rng.uniform(.25, .7)) / teeth
    if eased:
        curve = np.linspace(0, 1, 2001)
        positions = np.interp(positions, curve * curve * (3 - 2 * curve), curve)
    for index, position in enumerate(positions):
        time = np.clip(start + (end - start) * position + rng.uniform(-.003, .003), start, end - .025)
        pulse = take.contact('iron', gain * rng.uniform(.65, 1))
        pulse += take.contact('brass', gain * rng.uniform(.25, .45))
        add(values, pulse, round(time * RATE))
        # Rolling tooth faces end in a distinct contact. They remain well
        # below the contact, leaving space between teeth and frame stops.
        add(values, take.motion(.038, 'brass', gain * .5), round((time - .016) * RATE))
        # Backlash and a loose frame give occasional secondary contacts.
        if index % 3 == 1:
            add(values, take.contact('wood', gain * .20, .055), round((time + .017) * RATE))


def flex(values, take, start, end, gain):
    """Fitting under strain with uneven slips, pressure and relaxation gaps."""
    rng = take.rng
    offset = start + rng.uniform(.002, .012)
    while offset + .045 < end:
        duration = min(end - offset, rng.uniform(.065, .21))
        bend = take.cut('strain', duration, gain * rng.uniform(.17, .32), (.49, .72), (.58, 1.29),
                        (.008, .028))
        bend += take.motion(duration, 'iron', gain * 4)
        add(values, bend, round(offset * RATE))
        offset += duration + rng.uniform(.018, .10)


def air_breath(seconds, take, gain=1):
    """A low-pressure swell with a moving bellows throat and valve edge."""
    rng = take.rng
    t = np.linspace(0, 1, round(seconds * RATE))
    body = noise(seconds, rng, 70, rng.uniform(270, 430))
    body *= drift(len(t), rng, max(5, round(seconds * 10)), .65, 1.12)
    texture = np.zeros_like(body)
    at = 0
    while at < len(t):
        span = min(seconds, rng.uniform(.45, 1.15))
        clip = take.cut('air', span, 1., (.54, .85), edges=(.085, .125))
        n = min(len(clip), len(t) - at)
        texture[at:at+n] += clip[:n]
        at += round(len(clip) * .68)
    breath = (.60 * body + .43 * texture) * np.sin(np.pi * t ** rng.uniform(.65, 1.25)) ** 1.5
    if seconds < .6:
        # A brief valve opening cuts through the low body of a parcel launch.
        breath += take.cut('expel', seconds, .19, (.47, .63), (.09, .32), (.018, .075))
    return soften(breath * gain, .025, .055)


def finish(values: np.ndarray, target: float, ceiling: float) -> np.ndarray:
    values -= values.mean()
    values *= target / max(float(np.sqrt(np.mean(values ** 2))), 1e-9)
    # Sparse details must not force the whole bed down to an inaudible level.
    # This soft knee leaves normal samples untouched and contains rare peaks.
    knee = ceiling * .68
    magnitude = np.abs(values)
    over = magnitude > knee
    values[over] = np.sign(values[over]) * (knee + (ceiling - knee) *
        np.tanh((magnitude[over] - knee) / (ceiling - knee)))
    return values


def dry_ratchet_contact(seconds, take, heavy=False):
    """Brief dry pawl edge, followed by pressure against the backing plate."""
    t = np.arange(round(seconds * RATE)) / RATE
    click = take.cut('train', seconds, .7, (.65, .90), edges=(.0015, .008))
    seat = take.cut('switch', seconds, .55, (.57, .81), (0, .009), (.0015, .01))
    if heavy:
        seat += take.cut('slide', seconds, .32, (.50, .72), (0, .01))
    return soften((click + seat) * np.exp(-t / (.023 if heavy else .005)), .0018, .01)


def irrigator_layers(rng: np.random.Generator, sources: list[np.ndarray]) -> tuple[np.ndarray, np.ndarray]:
    """An uninterrupted wet body with independent, rare, quieter pour accents."""
    watering, pouring = sources
    body, weights, accents = (np.zeros(DURATION * RATE) for _ in range(3))
    offset = 0.
    while offset < DURATION:
        seconds = rng.uniform(1.8, 3.4)
        count = min(round(seconds * RATE), len(watering) - 1)
        start = int(rng.integers(0, len(watering) - count))
        clip = watering[start:start + count].copy()
        clip /= max(1, float(np.sqrt(np.mean(clip ** 2))))
        envelope = np.sin(np.linspace(0, np.pi, count)) ** 2
        add(body, clip * envelope, round(offset * RATE), wrap=True)
        add(weights, envelope ** 2, round(offset * RATE), wrap=True)
        offset += seconds * rng.uniform(.42, .58)
    # Overlap compensation avoids a new swell/dip at every excerpt boundary.
    body /= np.sqrt(np.maximum(weights, 1e-9))
    body *= drift(len(body), rng, 61, .70, 1.05)
    body = finish(body, .043, .25)

    offset = rng.uniform(6, 12)
    while offset < DURATION:
        count = min(round(rng.uniform(.22, .48) * RATE), len(pouring) - 1)
        start = int(rng.integers(0, len(pouring) - count))
        clip = pouring[start:start + count].copy()
        clip *= np.sin(np.linspace(0, np.pi, count)) ** 1.5
        clip = soften(finish(clip, rng.uniform(.008, .012), .065), .025, .055)
        add(accents, clip, round(offset * RATE))
        offset += rng.uniform(7, 14)
    # Do not normalize this sparse layer across its long silent intervals:
    # that would undo the reduction in pour level when fewer pours are added.
    return body, accents


def make_irrigation(name: str, rng: np.random.Generator, sources: list[np.ndarray]) -> np.ndarray:
    """Compose wet detail from changing recorded segments, never pitched bubbles.

    Different excerpts, lengths, overlaps and impact groupings create four
    minutes of content. No short bed is repeated with just gain/pitch jitter.
    """
    if name == 'water-irrigator':
        body, accents = irrigator_layers(rng, sources)
        return body + accents
    values = np.zeros(DURATION * RATE)
    watering, pouring = sources

    def excerpt(source, seconds):
        count = min(round(seconds * RATE), len(source) - 1)
        start = int(rng.integers(0, len(source) - count))
        clip = source[start:start + count].copy()
        # A short pour impact must not dominate the entire quieter composition.
        clip /= max(1, float(np.sqrt(np.mean(clip ** 2))))
        return soften(clip, .012, .028)

    # Keep the accepted sprinkler composition and its random sequence intact.
    for lane in range(2):
        offset = rng.uniform(0, .4)
        while offset < DURATION:
            seconds = rng.uniform(.32, .95)
            clip = excerpt(watering, seconds)
            clip *= np.sin(np.linspace(0, np.pi, len(clip))) ** .8
            add(values, clip * rng.uniform(.10, .24), round(offset * RATE), wrap=True)
            offset += seconds * rng.uniform(.65, .95)
    # Smaller, overlapping wet impacts break up the stream without a hiss bed.
    offset = 0.
    while offset < DURATION:
        seconds = rng.uniform(.018, .06)
        clip = excerpt(pouring, seconds)
        clip *= np.sin(np.linspace(0, np.pi, len(clip))) ** 1.5
        add(values, clip * rng.uniform(.025, .08), round(offset * RATE), wrap=True)
        offset += rng.uniform(.025, .10)
    values *= drift(len(values), rng, 103, .55, 1.05)
    return finish(values, .050, .35)


def recorded_bed(take, source, span, speed, density):
    """Overlap independently selected passages around the full loop, including the seam."""
    values = np.zeros(DURATION * RATE)
    offset = 0.
    while offset < DURATION:
        seconds = take.rng.uniform(*span)
        grain = take.cut(source, seconds, take.rng.uniform(.65, 1.1), speed)
        grain *= np.sin(np.linspace(0, np.pi, len(grain))) ** 1.35
        add(values, grain, round(offset * RATE), wrap=True)
        offset += seconds * take.rng.uniform(*density)
    return level(values, 1.)


def make_loop(name, seed, bank, water_sources):
    take = Performance(bank, seed)
    rng = take.rng
    if name in ('water-sprinkler', 'water-irrigator'):
        # Preserve the accepted irrigation arrangement, including pour spacing.
        # Tuck the upper spray edge back slightly at the same close listening level.
        values = make_irrigation(name, rng, water_sources)
        return level(.78 * values + .22 * band(values, 115, 1900), np.sqrt(np.mean(values ** 2)))
    if name in ('water-pipe', 'water-outlet'):
        pipe = name == 'water-pipe'
        values = recorded_bed(take, 'stream', (1.4, 3.8), (.72, 1.02), (.32, .55))
        values += recorded_bed(take, 'wash', (.4, 1.6), (.73, 1.07), (.5, .86)) * (.29 if pipe else .87)
        if pipe:
            values = band(values, 410, 1550)
        else:
            offset = 0.
            while offset < DURATION:
                splash = take.cut('splash', rng.uniform(.14, .48), rng.uniform(.18, .56),
                                  (.78, 1), (.10, .47), (.04, .09))
                add(values, splash, round(offset * RATE), wrap=True)
                offset += rng.uniform(.61, 2.45)
        values *= drift(len(values), rng, 119, .55, 1.1)
        return finish(values, .05 if pipe else .052, .38)
    if name == 'hearth':
        values = recorded_bed(take, 'fire', (1.7, 4.1), (.62, .91), (.35, .61))
        values += recorded_bed(take, 'ember', (.5, 2.7), (.63, .97), (.65, 1.4)) * .34
        values *= drift(len(values), rng, 83, .46, 1.05)
        return finish(values, .043, .30)
    values = np.zeros(DURATION * RATE)
    offset = 0.
    while offset < DURATION:
        if name in ('airflow', 'bellows', 'steam-drive'):
            bellows = name == 'bellows'
            seconds = rng.uniform(.7, 1.45) if bellows else rng.uniform(1.3, 3.8)
            breath = air_breath(seconds, take, rng.uniform(.38, .74))
            add(values, breath, round(offset * RATE), wrap=True)
            if bellows or name == 'steam-drive':
                span = min(seconds * .57, .81)
                for at, source, gain in ((.01, 'fold', .063), (.51, 'expel', .096)):
                    jet = take.cut(source, span, gain, (.56, .82), (.04, .14), (.055, .13))
                    add(values, jet, round((offset + at * seconds) * RATE), wrap=True)
            if bellows:
                # The moving link now supplies its own timed frame contact.
                add(values, take.motion(seconds * .68, 'leather', 5.2), round(offset * RATE), wrap=True)
            offset += seconds * rng.uniform(.52, .78)
        else:
            # Bearings have no metronome. Live shaft travel supplies recurrent contacts.
            duration = rng.uniform(.28, .85)
            if name == 'transmission-bearing':
                surface = take.motion(duration, 'iron', .7) + take.motion(duration, 'leather', .6)
                gap = rng.uniform(.15, .41)
            elif name == 'flywheel':
                surface = take.motion(duration, 'wood', .8) + take.motion(duration, 'iron', .35)
                gap = rng.uniform(-.13, .08)
            elif name == 'pump-mechanism':
                surface = take.motion(duration, 'leather', 1.) + take.motion(duration, 'iron', .35)
                surface += take.motion(duration, 'wood', .22)
                gap = rng.uniform(-.18, .045)
            else:
                raise ValueError(name)
            # Take only the rolling part of the bearing. Restrain isolated
            # impacts so a recorded knock cannot compete with live contacts.
            surface = band(np.tanh(surface / .016), 95, 1050 if name == 'pump-mechanism' else 760)
            rim = noise(duration, rng, 75, rng.uniform(340, 580))
            rim *= np.sin(np.linspace(0, np.pi, len(rim))) ** 1.25
            rim *= drift(len(rim), rng, 8, .45, 1)
            if name == 'transmission-bearing':
                gesture = surface + rim * .85
            else:
                # Blend different portions of the rolling teeth into the bearing.
                # Keep the timber stops out of this bed, on live shaft motion.
                roll = bank.gear('roll', rng.integers(4), .68, 1)
                step = rng.uniform(.47, .76)
                start = rng.uniform(0, len(roll) - len(surface) * step)
                grit = np.interp(start + np.arange(len(surface)) * step, np.arange(len(roll)), roll)
                grit *= np.sin(np.linspace(0, np.pi, len(grit))) ** 1.3
                gesture = surface * .67 + rim * .35 + np.tanh(grit) * (.8 if name == 'flywheel' else .54)
            soften(gesture, .034, .065)
            add(values, gesture * rng.uniform(.64, 1), round(offset * RATE), wrap=True)
            offset += duration + gap
    target = {'airflow': .080, 'bellows': .094, 'steam-drive': .043, 'transmission-bearing': .028,
              'flywheel': .055, 'pump-mechanism': .052}[name]
    return finish(values, target, min(.49, target * 8))


def workshop_event(name, take, values, seat):
    """Finite contacts. Recurring strokes are scheduled from motion by the client."""
    rng = take.rng

    def put(at, clip):
        add(values, clip, round(at * RATE))

    def hit(at, material, gain, seconds=.09):
        put(at, take.contact(material, gain, seconds))

    if name == 'wash-stroke':
        hit(.012, 'wood', .29)
        put(.031, take.cut('grit', .12, .044, (.53, .78), (0, .04)))
        put(.043, take.cut('wash', .215, .065, edges=(.02, .08)))
        hit(.054, 'iron', .088)
    elif name == 'vat-stir':
        put(.018, take.cut('splash', .38, .046, (.53, .81), (.10, .38), (.055, .13)))
        put(.046, take.cut('wash', .31, .058, (.54, .75), edges=(.032, .10)))
        put(.063, take.cut('stream', .31, .045, (.58, .77), edges=(.048, .11)))
        hit(.106, 'wood', .095)
    elif name == 'comparator-drive':
        put(.016, take.cut('train', .117, .041, (.74, .96), edges=(.009, .055)))
        hit(.025, 'brass', .36)
        hit(.109, 'wood', .085, .063)
    elif name == 'comparator-brake':
        put(.012, take.motion(.19, 'leather', 2.8))
        hit(.117, 'iron', .42, .13)
        seat(.109, 'throw', .14, .079)
        frame_stop(values, take, .161, .28)
    elif name == 'bloom-door':
        put(.018, take.cut('wheel', .31, .06, (.39, .60), edges=(.018, .06)))
        put(.148, take.cut('slide', .18, .065, (.42, .6), (0, .015)))
        hit(.207, 'iron', .28)
        seat(.186, 'bolt', .16, .089)
    elif name == 'bloom-rake':
        put(.012, take.cut('train', .29, .046, (.38, .58), edges=(.018, .048)))
        put(.041, take.cut('stone', .21, .044, (.40, .65), (0, .033)))
        hit(.203, 'iron', .32)
    elif name == 'cast-gate':
        put(.012, take.cut('slide', .135, .062, (.56, .85), (.005, .045)))
        hit(.081, 'brass', .31)
        seat(.074, 'latch', .11, .069)
        hit(.102, 'wood', .16)
    elif name == 'cast-drop':
        put(.015, take.cut('shell', .24, .071, (.64, .87), (0, .013)))
        hit(.096, 'iron', .24)
        seat(.088, 'return', .15, .051)
        hit(.167, 'wood', .11)
    elif name == 'cast-pour':
        put(.018, take.cut('pour', .74, .073, (.54, .82), (.15, .45), (.048, .17)))
        put(.102, take.cut('fire', .68, .032, edges=(.067, .15)))
    elif name == 'burner-light':
        put(.032, air_breath(.46, take, .21))
        put(.076, take.cut('fire', .66, .067, edges=(.032, .19)))
        put(.136, take.cut('ember', .49, .028, edges=(.032, .14)))
    elif name == 'rift-open':
        put(.013, take.cut('wheel', .42, .046, (.36, .57), edges=(.038, .09)))
        put(.037, air_breath(.69, take, .19)[::-1])
        hit(.46, 'iron', .38, .15)
        put(.48, take.cut('expel', .32, .064, (.37, .49), (.11, .38), (.03, .12)))
    elif name == 'rift-breach':
        put(.02, take.cut('shell', .62, .134, (.50, .64), (0, .009)))
        put(.031, take.cut('stone', .43, .105, (.37, .52), (0, .03)))
        put(.058, air_breath(1.36, take, .23))
        for at in (.16, .30, .58, .77, 1.1, 1.36):
            put(at + rng.uniform(-.03, .03), take.cut('grit', .18, .12 * np.exp(-2 * at),
                                                       (.44, .77), (0, .07)))
            hit(at, 'iron', .37 * np.exp(-2 * at), .19)
    else:
        raise ValueError(name)
    # A ruptured ring must cut through the whole workshop at the game's
    # normal warning volume. Keep the attack and the debris timing intact.
    if name == 'rift-breach':
        return soften(finish(values, .195, .72), .012, .032)
    return soften(finish(values, .052, .48), .012, .032)


def make_event(name: str, seed: int, bank: Bank) -> np.ndarray:
    variant = 0 if name in EVENTS else int(name.rsplit('-', 1)[1]) - 1
    name = event_kind(name)
    take = Performance(bank, seed)
    rng = take.rng
    seconds = 1.8 if name.startswith('pressure-creak') else WORK_SECONDS[name]
    values = np.zeros(round(seconds * RATE))

    def seat(at, group, duration, gain):
        add(values, bank.catch(group, variant, duration, gain), round(at * RATE))

    def gear(at, group, duration, gain):
        add(values, bank.gear(group, variant, duration, gain), round(at * RATE))

    if name in STROKES:
        if name == 'flywheel-hub':
            gear(.002, 'load', .20, .068)
            gear(.016, 'roll', .18, .030)
            add(values, take.motion(.19, 'wood', 1.7), 0)
        elif name == 'bellows-link':
            gear(.004, 'release', .23, .052)
            add(values, take.contact('leather', .24, .16), round(.022 * RATE))
            add(values, take.cut('fold', .22, .051, (.56, .82), (.04, .14), (.015, .07)), 0)
        else:
            gear(.012, 'roll', .19, .046)
            seat(.005, 'bolt', .144, .068)
            add(values, air_breath(.28, take, .22), round(.018 * RATE))
        values = soften(finish(values, .082, .49), .009, .032)
        # Correct the small DC shift from soft limiting an asymmetric impact,
        # tapering the correction so both ends remain silent.
        window = soften(np.ones_like(values), .009, .032)
        return values - window * (values.sum() / window.sum())
    if name in WORKSHOP:
        return workshop_event(name, take, values, seat)
    if name == 'pump-valve':
        add(values, take.contact('brass', .19, .10), round(.008 * RATE))
        seat(.012, 'latch', .075, .053)
        gear(.004, 'load', .079, .062)
        add(values, take.contact('leather', .16, .10), round(.019 * RATE))
        add(values, take.contact('wood', .05, .065), round(.046 * RATE))
        add(values, take.motion(.075, 'leather', .40), round(.03 * RATE))
    elif name == 'ratchet-pawl':
        # Three aligned pawls land as a single dry tick, not a ringing rattle.
        for delay, gain in ((.030, .18), (.0315, .10), (.033, .08)):
            add(values, dry_ratchet_contact(.025, take) * gain, round(delay * RATE))
    elif name == 'ratchet-engage':
        add(values, dry_ratchet_contact(.14, take, True) * .3, round(.023 * RATE))
        add(values, dry_ratchet_contact(.04, take) * .09, round(.037 * RATE))
        add(values, dry_ratchet_contact(.07, take, True) * .035, round(.093 * RATE))
    elif name.startswith('pressure-creak'):
        # Loaded wall/fitting strain in two uneven phrases with an audible
        # relaxation gap, rather than evenly spaced pitched chirps.
        for start, duration, strength in ((.04, .58, .19), (.85, .77, .15)):
            flex(values, take, start, start + duration, strength)
            add(values, take.motion(duration, 'iron', .65), round(start * RATE))
            add(values, take.motion(duration, 'wood', .80), round(start * RATE))
        frame_stop(values, take, .65, .11)
        frame_stop(values, take, 1.65, .09)
    elif name == 'sender-work':
        # Approved rack lift: frames 0..150, air launch 180..240,
        # then empty tray return 250..360. Full cycle is 1.6 seconds.
        # 6.2-unit rack travel / (pi * .4 module) is roughly five contacts.
        gear_contacts(values, take, .02, 150 / 360 * seconds, 5, .24)
        gear(.03, 'roll', .59, .052)
        gear(.618, 'load', .156, .069)
        add(values, take.motion(.56, 'iron', .7), round(.045 * RATE))
        add(values, take.motion(.56, 'wood', .5), round(.045 * RATE))
        flex(values, take, .12, .58, .035)
        frame_stop(values, take, .66, .22)
        seat(.65, 'throw', .12, .044)
        add(values, air_breath(60 / 360 * seconds, take, .24), round(180 / 360 * seconds * RATE))
        gear_contacts(values, take, 250 / 360 * seconds, 1.50, 5, .15)
        gear(1.13, 'roll', .37, .027)
        add(values, take.motion(.34, 'iron', .36), round(1.14 * RATE))
        frame_stop(values, take, 1.535, .18)
        seat(1.514, 'return', .08, .022)
    elif name == 'receiver-work':
        # Cam opens the weighted gate through frame 110. Cargo arrives at
        # 115..145, falls at 145..190, and leather rollers feed it from 190.
        gear_contacts(values, take, .01, 1.50, 14, .09, False)
        gear(.047, 'roll', .42, .036)
        gear(.802, 'release', .27, .066)
        gear(.98, 'roll', .49, .028)
        flex(values, take, .03, 110 / 360 * seconds, .07)
        add(values, take.motion(.40, 'iron', .50), round(.05 * RATE))
        add(values, take.contact('iron', .12), round(.48 * RATE))
        seat(.46, 'return', .11, .028)
        add(values, air_breath(30 / 360 * seconds, take, .12), round(115 / 360 * seconds * RATE))
        frame_stop(values, take, 190 / 360 * seconds, .26)
        add(values, take.motion(.65, 'leather', 1.25), round(.86 * RATE))
        for time in (.90, 1.08, 1.25, 1.43):
            add(values, take.contact('leather', rng.uniform(.12, .19), .12), round(time * RATE))
        flex(values, take, 235 / 360 * seconds, 1.50, .065)
        frame_stop(values, take, 1.535, .20)
        seat(1.521, 'throw', .075, .038)
    elif name == 'router-turn':
        # One-second transit: catch, gate down, indexed carriage turn,
        # gate up, air launch. Same boundaries as PneumaticRouterMotion.
        catch = (.5 + 1.95 / 16) / 2
        close, launch = catch + .1, 1 - catch
        opening = launch - .1
        add(values, air_breath(catch, take, .11), 0)
        frame_stop(values, take, catch - .065, .20)
        flex(values, take, catch, close, .08)
        seat(close - .037, 'throw', .09, .033)
        add(values, take.contact('iron', .13, .05), round((close - .045) * RATE))
        gear_contacts(values, take, close, opening - .025, 4, .16)
        gear(close, 'roll', opening - close, .066)
        gear(opening - .035, 'release', .105, .053)
        add(values, take.motion(opening - close, 'brass', .60), round(close * RATE))
        add(values, take.contact('brass', .15, .05), round((opening - .035) * RATE))
        flex(values, take, opening, launch, .07)
        seat(launch - .07, 'return', .115, .025)
        add(values, air_breath(1 - launch, take, .16), round(launch * RATE))
    elif name == 'router-prepare':
        add(values, take.contact('iron', .10, .045), round(.025 * RATE))
        seat(.018, 'latch', .083, .027)
        gear_contacts(values, take, .1, .275, 4, .13)
        gear(.095, 'roll', .18, .042)
        gear(.234, 'load', .145, .046)
        add(values, take.motion(.175, 'brass', .55), round(.1 * RATE))
        add(values, take.contact('brass', .12, .05), round(.265 * RATE))
        flex(values, take, .31, .4, .06)
    else:
        # An ordinary tube has no powered gate or tray: parcel slides into
        # the outlet chest and settles, rather than sounding like a receiver.
        add(values, air_breath(.55, take, .06), 0)
        add(values, take.motion(.39, 'wood', .60), round(.10 * RATE))
        for offset, strength in ((.49, .25), (.63, .12), (.74, .045)):
            frame_stop(values, take, offset, strength)
    if name in ('ratchet-pawl', 'ratchet-engage'):
        return soften(finish(values, .029 if name == 'ratchet-pawl' else .032, .27), .003, .012)
    values = soften(values, .012, .032)
    target = .085 if name == 'pump-valve' else .082 if name in ACCEPTED_VARIED else .067
    return soften(finish(values, target, .55), .004, .012)


def ogg_info(path: Path) -> dict:
    data = path.read_bytes()
    offset, final_granule, packet = 0, 0, bytearray()
    identification = None
    while offset < len(data):
        if data[offset:offset + 4] != b'OggS' or offset + 27 > len(data):
            raise ValueError(f'Invalid Ogg page: {path.name}')
        segments = data[offset + 26]
        sizes = data[offset + 27:offset + 27 + segments]
        body = offset + 27 + segments
        end = body + sum(sizes)
        if end > len(data):
            raise ValueError(f'Truncated Ogg page: {path.name}')
        granule = struct.unpack_from('<q', data, offset + 6)[0]
        if granule >= 0:
            final_granule = granule
        for size in sizes:
            packet.extend(data[body:body + size])
            body += size
            if size < 255:
                if identification is None:
                    identification = bytes(packet)
                packet.clear()
        offset = end
    if identification is None or identification[:7] != b'\x01vorbis':
        raise ValueError(f'Expected Vorbis identification packet: {path.name}')
    channels = identification[11]
    rate = struct.unpack_from('<I', identification, 12)[0]
    return {'sampleRate': rate, 'channels': channels, 'seconds': round(final_granule / rate, 4)}


def encode(path: Path, values: np.ndarray, codec: str) -> None:
    import av
    # Put the preroll on an earlier page for short cues. A single EOS data
    # page makes FFmpeg infer the wrong initial granule and lose/extend the
    # final 256 samples depending on the last Vorbis block size.
    options = {'page_duration': '20000'} if len(values) <= RATE * 2 else {}
    with av.open(str(path), mode='w', format='ogg', options=options) as container:
        stream = container.add_stream(codec, rate=RATE)
        stream.layout = 'mono'
        stream.bit_rate = 64000
        stream.metadata['title'] = 'Gearwright ' + path.stem
        if codec == 'vorbis':
            stream.codec_context.options = {'strict': 'experimental'}
        for offset in range(0, len(values), 4096):
            frame = av.AudioFrame.from_ndarray(values[offset:offset + 4096].astype(np.float32).reshape(1, -1), format='fltp', layout='mono')
            frame.sample_rate = RATE
            frame.pts = offset
            for packet in stream.encode(frame):
                container.mux(packet)
        for packet in stream.encode(None):
            container.mux(packet)


def tone_share(values):
    """Energy-weighted share in the strongest mid/high bin per 40 ms frame.

    Moving whistles escape whole-file spectra. Follow the strongest bin even
    when it changes between frames. Ignore low impact and air pressure.
    """
    frames = np.lib.stride_tricks.sliding_window_view(values, RATE // 25)[::RATE // 50]
    window = np.hanning(RATE // 25)
    peaks = total = 0.
    for offset in range(0, len(frames), 512):
        power = abs(np.fft.rfft(frames[offset:offset+512] * window)) ** 2
        peaks += power[:, 10:].max(axis=1).sum()
        total += power.sum()
    return float(peaks / max(total, 1e-12))


def waveform_profile(values: np.ndarray) -> dict:
    frequencies = np.fft.rfftfreq(len(values), 1 / RATE)
    power = np.abs(np.fft.rfft(values)) ** 2
    middle = power[(frequencies >= 200) & (frequencies <= 1800)]
    block = RATE // 20
    windows = values[:len(values) // block * block].reshape(-1, block)
    envelope = np.sqrt(np.mean(windows ** 2, axis=1))
    return {
        'toneShare': round(tone_share(values), 6),
        'energyAbove1800Hz': round(float(power[frequencies > 1800].sum() / max(power.sum(), 1e-12)), 6),
        'midbandFlatness': round(float(np.exp(np.mean(np.log(middle + 1e-12))) / max(middle.mean(), 1e-12)), 6),
        'envelopeVariation': round(float(envelope.std() / max(envelope.mean(), 1e-12)), 6),
        'energyAbove6000Hz': round(float(power[frequencies > 6000].sum() / max(power.sum(), 1e-12)), 6),
        'peak50msRms': round(float(envelope.max()), 6),
    }


def check_character(name: str, profile: dict) -> None:
    if name == 'airflow' and (profile['energyAbove1800Hz'] > .01 or profile['envelopeVariation'] < .3):
        raise ValueError('Airflow needs quiet high frequencies and evolving breath pressure, rather than steady static')
    # Real metal and grit have much broader spectra than a bank of oscillators.
    # Check sustained rubbing by its lack of dynamics and tonal pips separately.
    if event_kind(name) in VARIED_WORK and profile['midbandFlatness'] > .35 and profile['envelopeVariation'] < .12:
        raise ValueError(f'Missing contact dynamics: {name}')
    if profile['toneShare'] > .18:
        raise ValueError(f'Excessive narrow-band ringing: {name}')
    if profile['energyAbove6000Hz'] > .015:
        raise ValueError(f'Excessive bright hiss or sharp contact energy: {name}')
    if profile['peak50msRms'] > (.43 if event_kind(name) == 'rift-breach' else .30):
        raise ValueError(f'Excessive short-term loudness: {name}')


def decoded_checks(path: Path, loop: bool) -> dict:
    import av
    with av.open(str(path)) as container:
        values = np.concatenate([frame.to_ndarray().reshape(-1) for frame in container.decode(audio=0)])
    expected = round(ogg_info(path)['seconds'] * RATE)
    if len(values) != expected:
        raise ValueError(f'Decoded sample count differs from declared mechanism duration: {path.name}')
    if not np.isfinite(values).all() or np.max(np.abs(values)) >= .95:
        raise ValueError(f'Invalid or clipped decoded sound: {path.name}')
    if loop:
        seam = float(abs(values[0] - values[-1]))
        normal = float(np.quantile(np.abs(np.diff(values)), .999))
        if seam > normal:
            raise ValueError(f'Loop seam exceeds normal adjacent sample movement: {path.name}')
    elif max(abs(float(values[0])), abs(float(values[-1]))) > .002:
        raise ValueError(f'Work recording has a truncated or abrupt edge: {path.name}')
    profile = waveform_profile(values)
    check_character(path.stem, profile)
    return {'decodedPeak': round(float(np.max(np.abs(values))), 6),
            'decodedRms': round(float(np.sqrt(np.mean(values ** 2))), 6), 'character': profile}


def verify(*, decode: bool = False) -> None:
    manifest = json.loads(MANIFEST.read_text(encoding='utf-8'))
    if manifest['schemaVersion'] != 1 or manifest['builderSha256'] != builder_digest():
        raise ValueError('Machine audio generator changed; rebuild the sound assets')
    expected = {name + '.ogg' for name in LOOPS + EVENT_ASSETS}
    if set(manifest['files']) != expected:
        raise ValueError('Machine audio manifest does not contain the expected assets')
    for name, entry in manifest['files'].items():
        path = OUTPUT / name
        info = ogg_info(path)
        if digest(path) != entry['sha256'] or info != entry['format']:
            raise ValueError(f'Machine sound differs from its verified manifest: {name}')
        if info['channels'] != 1 or info['sampleRate'] != RATE:
            raise ValueError(f'Machine sound must be mono at the declared rate: {name}')
        if name[:-4] in LOOPS and info['seconds'] < 180:
            raise ValueError(f'Constant sound content is shorter than three minutes: {name}')
        base = event_kind(name[:-4])
        if base in WORK_SECONDS and abs(info['seconds'] - WORK_SECONDS[base]) > .01:
            raise ValueError(f'Work sound does not match its mechanism duration: {name}')
        check_character(name[:-4], entry['character'])
        if decode:
            decoded_checks(path, name[:-4] in LOOPS)
    print(f'Verified {len(LOOPS)} four-minute loops and {len(EVENT_ASSETS)} work/contact recordings, including four variations per moving mechanism.')


def build(game_assets: Path) -> None:
    from water_sound_sources import load
    water_sources, water_provenance = load(game_assets)
    bank = Bank(game_assets)
    codecs = vorbis_encoders()
    if not codecs:
        raise RuntimeError('PyAV has no available Vorbis encoder; no audio assets were written')
    OUTPUT.mkdir(parents=True, exist_ok=True)
    manifest = {'schemaVersion': 1, 'builderSha256': builder_digest(),
                'provenance': 'Gearwright compositions using original Sound contacts, pressure layers and processed Vintage Story recordings.',
                'irrigationSources': water_provenance, 'materialSources': bank.provenance,
                'files': {}}
    # Complete encoding and signal checks before replacing any runtime file.
    # An unavailable encoder or failed audit leaves the installed sources intact.
    staging_root = ROOT / 'generated/machine-sound-build'
    staging_root.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=staging_root) as temporary:
        staging = Path(temporary)
        for index, name in enumerate(LOOPS + EVENT_ASSETS):
            loop = name in LOOPS
            # Keep catalogue seeds stable when adding unrelated machinery.
            seed = 8100 + ACCEPTED_SEED_ORDER.index(name) if name in ACCEPTED_SEED_ORDER else 8200 + index
            values = make_loop(name, seed, bank, water_sources) if loop else make_event(name, seed, bank)
            path = staging / (name + '.ogg')
            encode(path, values, codecs[0])
            stats = decoded_checks(path, loop)
            base = event_kind(name)
            constant = loop or base in STROKES or base in ('pump-valve', 'ratchet-pawl', 'wash-stroke', 'vat-stir', 'comparator-drive')
            kind = 'warning' if base == 'rift-breach' else 'constant' if constant else 'informational'
            manifest['files'][path.name] = {'kind': kind,
                'sha256': digest(path), 'format': ogg_info(path), **stats}
            print(f'{path.name}: {manifest["files"][path.name]["format"]["seconds"]:.2f}s, peak {stats["decodedPeak"]:.3f}, '
                  f'flatness {stats["character"]["midbandFlatness"]:.3f}, envelope variation {stats["character"]["envelopeVariation"]:.3f}',
                  flush=True)
        for name in manifest['files']:
            (staging / name).replace(OUTPUT / name)
        MANIFEST.write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    verify()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inspect-codecs", action="store_true")
    parser.add_argument('--build', action='store_true')
    parser.add_argument('--game-assets', type=Path, help='Installed Vintage Story assets directory; required when building')
    parser.add_argument('--verify', action='store_true')
    parser.add_argument('--decode', action='store_true', help='Decode and audit every asset during verification')
    args = parser.parse_args()
    if args.inspect_codecs:
        print(json.dumps({"vorbisEncoders": vorbis_encoders()}))
    elif args.verify:
        verify(decode=args.decode)
    elif args.build:
        if args.game_assets is None:
            parser.error('--build requires --game-assets')
        build(args.game_assets)
    else:
        parser.print_help()


if __name__ == "__main__":
    main()
