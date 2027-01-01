"""One original, damped bronze bell for the large flywheel governor."""
import argparse
import wave

import av
import numpy as np

from machine_sound_assets import RATE, ROOT, encode, ogg_info, vorbis_encoders, waveform_profile


BELL = ROOT / 'assets/gearwright/sounds/warning/flywheel-bell.ogg'
REVIEW = ROOT / 'generated/flywheel-bell'
SECONDS = 2.4


def strike():
    t = np.arange(round(SECONDS * RATE)) / RATE
    rng = np.random.default_rng(1263)
    # A single padded contact excites pairs of slightly split shell modes.
    # Higher modes die first. The lowest two carry across the workshop.
    pressure = np.zeros_like(t)
    for hz, weight, decay, split in (
            (213, .57, .54, 1.7), (423, 1., .57, 2.35), (512, .54, .39, 3.2),
            (638, .21, .29, 3.8), (860, .49, .31, 4.7), (1144, .27, .18, 5.3),
            (1598, .30, .15, 9.2), (1897, .21, .10, 8.6), (2776, .12, .063, 13.)):
        phase = rng.uniform(-np.pi, np.pi)
        pair = np.sin(2*np.pi*hz*t + phase) + .43*np.sin(2*np.pi*(hz+split)*t + phase + .6)
        pressure += weight*pair*np.exp(-t/decay)
    contact = np.convolve(rng.standard_normal(len(t)), np.hanning(12)/4, mode='same')
    pressure += 1.08*contact*np.exp(-t/.013)
    pressure += .41*np.sin(2*np.pi*137*t)*np.exp(-t/.035)
    pressure *= (1-np.exp(-t/.0025))**2 * np.clip((SECONDS-t)/.24, 0, 1)**2
    return .45*pressure/np.max(np.abs(pressure))


def verify(path):
    if ogg_info(path) != dict(channels=1, sampleRate=RATE, seconds=SECONDS):
        raise ValueError('Unexpected bell format or duration')
    with av.open(str(path)) as container:
        pressure = np.concatenate([f.to_ndarray().ravel() for f in container.decode(audio=0)])
    profile = waveform_profile(pressure)
    peak = np.max(np.abs(pressure))
    dominant = np.argmax(abs(np.fft.rfft(pressure)))*RATE/len(pressure)
    rms = lambda x: float(np.sqrt(np.mean(x*x)))
    tail = rms(pressure[round(1.3*RATE):round(1.6*RATE)])
    if not (len(pressure) == round(SECONDS*RATE) and .30 < peak < .52 and
            390 < dominant < 460 and profile['energyAbove1800Hz'] < .02 and
            rms(pressure[:RATE//60]) > .05 and .002 < tail < .024 and
            rms(pressure[-RATE//20:]) < .0003 and profile['peak50msRms'] < .21):
        raise ValueError(f'Unexpected bell contact, pitch or decay: {dominant}, {peak}, {tail}, {profile}')
    print(f'Flywheel bell: {dominant:.1f} Hz, peak {peak:.3f}, tail RMS {tail:.4f}, {profile}')
    return pressure


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build', action='store_true')
    parser.add_argument('--preview', action='store_true')
    args = parser.parse_args()
    if args.build:
        REVIEW.mkdir(parents=True, exist_ok=True)
        candidate = REVIEW / BELL.name
        encode(candidate, strike(), vorbis_encoders()[0])
        verify(candidate)
        BELL.parent.mkdir(parents=True, exist_ok=True)
        candidate.replace(BELL)
    decoded = verify(BELL)
    if args.preview:
        REVIEW.mkdir(parents=True, exist_ok=True)
        with wave.open(str(REVIEW / 'bell.wav'), 'wb') as out:
            out.setparams((1, 2, RATE, 0, 'NONE', ''))
            out.writeframes(np.rint(decoded*32767).astype('<i2').tobytes())
