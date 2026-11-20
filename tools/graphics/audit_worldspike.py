"""Report Worldspike cuboid intersections at rest and through the strike."""
from argparse import ArgumentParser
from collections import defaultdict
from pathlib import Path
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from gearwright_graphics.compiler import compile_shape
from graphics.models.parts.worldspike import ANIMATION_CODE, FRAME_COUNT, skeleton_shape, temporal_shape
from graphics.review.cartography_astra import posed_boxes
from graphics.review.cartography_astra_arm import pair_penetrations


def _compiled(shape):
    compiled = compile_shape(shape)
    if not compiled.get('animations'):
        compiled['animations'] = [{'code': ANIMATION_CODE, 'quantityframes': 1, 'keyframes': []}]
    return compiled


def intersections(shape, frames):
    compiled = _compiled(shape)
    contacts = defaultdict(lambda: (0.0, 0.0))
    for frame in frames:
        boxes = posed_boxes(compiled, frame, ANIMATION_CODE)
        low = np.array([box[5] for box in boxes])
        high = np.array([box[6] for box in boxes])
        overlap = np.minimum(high[:, None], high) - np.maximum(low[:, None], low)
        pairs = list(zip(*np.where(np.triu(np.all(overlap > 1e-8, axis=-1), 1))))
        for (i, j), depth in zip(pairs, pair_penetrations(boxes, pairs)):
            if depth <= 1e-5:
                continue
            pair = tuple(sorted((boxes[i][0], boxes[j][0])))
            if depth > contacts[pair][0]:
                contacts[pair] = (float(depth), float(frame))
    return dict(contacts)


def competing_faces(shape, frames):
    """Find positive-area overlaps of coplanar, same-facing cuboid faces."""
    compiled = _compiled(shape)
    contacts = {}
    for frame in frames:
        boxes = posed_boxes(compiled, frame, ANIMATION_CODE)
        low = np.array([box[5] for box in boxes])
        high = np.array([box[6] for box in boxes])
        overlap = np.minimum(high[:, None], high) - np.maximum(low[:, None], low)
        pairs = np.where(np.triu(np.sum(overlap > 1e-7, axis=-1) >= 2, 1) & np.all(overlap >= -1e-7, axis=-1))
        for i, j in zip(*pairs):
            a, b = boxes[i], boxes[j]
            key = tuple(sorted((a[0], b[0])))
            if key in contacts:
                continue
            axes_a, axes_b = a[3].T, b[3].T
            for ia, ib in zip(*np.where(np.abs(axes_a @ axes_b.T) > 1 - 1e-9)):
                delta = b[2] - a[2]
                if not any(abs(delta @ (sign * axes_a[ia]) + b[4][ib] - a[4][ia]) < 1e-7 for sign in (-1, 1)):
                    continue
                axes = np.concatenate((np.delete(axes_a, ia, axis=0), np.delete(axes_b, ib, axis=0)))
                width = np.abs(axes @ a[3]) @ a[4] + np.abs(axes @ b[3]) @ b[4] - np.abs(axes @ delta)
                if np.all(width > 1e-7):
                    contacts[key] = float(frame)
                    break
    return contacts


if __name__ == '__main__':
    parser = ArgumentParser(description=__doc__)
    parser.add_argument('--step', type=float, default=1)
    parser.add_argument('--skeleton', action='store_true')
    parser.add_argument('--faces', action='store_true')
    args = parser.parse_args()
    frames = [0] if args.skeleton else np.arange(0, FRAME_COUNT - .5, args.step)
    shape = skeleton_shape() if args.skeleton else temporal_shape()
    if args.faces:
        for (first, second), frame in sorted(competing_faces(shape, frames).items()):
            print(f'{frame:5.1f}  {first}  |  {second}')
    else:
        for (first, second), (depth, frame) in sorted(intersections(shape, frames).items(), key=lambda entry: (-entry[1][0], entry[0])):
            print(f'{depth:6.3f}  {frame:5.1f}  {first}  |  {second}')
