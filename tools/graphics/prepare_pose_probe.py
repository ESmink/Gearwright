"""Export CPU cuboid poses for comparison with the installed game SDK.

This diagnoses transform parity, not animation blending or in-game rendering.
Run with PYTHONPATH=tools/graphics, then pass the result to the contract runner's
--model-pose-probe option. Probe files belong in ignored generated/ directories.
"""
from __future__ import annotations

import argparse
import itertools
import json
from pathlib import Path

import numpy as np

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.geometry import _matrix


def sample(shape, animation, frame):
    pose = evaluate_animation(animation, frame)
    corners = {}

    def visit(elements, parent):
        for element in elements:
            start, end = (np.asarray(element[key], dtype=float) / 16 for key in ('from', 'to'))
            transform = parent @ _matrix(dict(element, **pose.get(element['name'], {})))
            if np.all(end > start) and element.get('faces'):
                corners[element['name']] = [
                    (transform @ np.r_[start + (end - start) * bits, 1])[:3].tolist()
                    for bits in itertools.product((0, 1), repeat=3)
                ]
            child = np.eye(4)
            child[:3, 3] = start
            visit(element.get('children', []), transform @ child)

    visit(shape['elements'], np.eye(4))
    return {'frame': frame, 'pose': pose, 'corners': corners}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--model', type=Path, required=True)
    parser.add_argument('--animation', required=True)
    parser.add_argument('--frames', default='0,29.5,59.5,89.5,119')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--contact-element', help='Stamp sole cuboid to check against the runtime map plane')
    parser.add_argument('--contact-frame', type=float)
    parser.add_argument('--target-u', type=float)
    parser.add_argument('--target-v', type=float)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    output = args.output.resolve()
    if not output.is_relative_to((root / 'generated').resolve()):
        parser.error('probe output must be inside generated/')
    shape = json.loads(args.model.read_text(encoding='utf-8'))
    animations = [entry for entry in shape.get('animations', []) if entry['code'] == args.animation]
    if len(animations) != 1:
        parser.error('animation must resolve to exactly one entry')
    frames = [float(value) for value in args.frames.split(',')]
    if not frames or len(frames) > 512 or not all(np.isfinite(frames)):
        parser.error('supply 1..512 finite frames')
    result = {'schemaVersion': 1, 'animationVersion': animations[0].get('version', 0),
              'shape': shape, 'samples': [sample(shape, animations[0], frame) for frame in frames]}
    contact = (args.contact_element, args.contact_frame, args.target_u, args.target_v)
    if any(value is not None for value in contact):
        if any(value is None for value in contact):
            parser.error('contact element/frame and both target coordinates are required together')
        if not 0 <= args.target_u <= 1 or not 0 <= args.target_v <= 1 or args.contact_frame not in frames:
            parser.error('contact target must be on the paper and its frame must be sampled')
        result['contact'] = {'element': args.contact_element, 'frame': args.contact_frame,
                             'u': args.target_u, 'v': args.target_v}
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(result, separators=(',', ':'), allow_nan=False), encoding='utf-8')
    print(f'Prepared {len(frames)} CPU poses for native SDK comparison.')


if __name__ == '__main__':
    main()
