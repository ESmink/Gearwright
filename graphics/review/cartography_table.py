"""Coordinate the review-only cartography-table design tournament."""
from __future__ import annotations

import argparse
import hashlib
import importlib
import json
import math
from pathlib import Path
import shutil

import numpy as np

from gearwright_graphics.animation import evaluate_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.geometry import _matrix
from gearwright_graphics.model import ModelPackage

REVIEW_ROOT = Path('generated/cartography-table-review')
ENTRANTS = {
    'a-drafting': 'graphics.review.cartography_drafting',
    'b-triangulator': 'graphics.review.cartography_triangulator',
    'c-atlas': 'graphics.review.cartography_atlas',
    'd-wayfinder': 'graphics.review.cartography_wayfinder',
}
# The final shortlist is set after judging; CLI entrants allow internal evidence
# without exposing eliminated shapes in the final review catalog.
FINALISTS = ('a-drafting', 'd-wayfinder')


def entrant(candidate):
    return importlib.import_module(ENTRANTS[candidate])


def posed_boxes(compiled, frame):
    """World-space OBBs, owned by their nearest animated ancestor."""
    animation = next(a for a in compiled['animations'] if a['code'] == 'survey')
    poses = evaluate_animation(animation, frame)
    targets = {name for key in animation['keyframes'] for name in key['elements']}
    boxes = []

    def visit(elements, parent, owner):
        for element in elements:
            start = np.asarray(element['from'], dtype=float) / 16
            end = np.asarray(element['to'], dtype=float) / 16
            name = element['name']
            current_owner = name if name in targets else owner
            matrix = parent @ _matrix(dict(element, **poses.get(name, {})))
            half = (end - start) / 2
            if np.all(half > 0) and element.get('faces'):
                center = (matrix @ np.r_[(start + end) / 2, 1])[:3]
                axes = matrix[:3, :3]
                extent = np.abs(axes) @ half
                boxes.append((name, current_owner, center, axes, half, center - extent, center + extent))
            child = np.eye(4)
            child[:3, 3] = start
            visit(element.get('children', []), matrix @ child, current_owner)

    visit(compiled['elements'], np.eye(4), '__static__')
    return boxes


def intersects(a, b):
    delta = b[2] - a[2]
    directions = list(a[3].T) + list(b[3].T)
    directions += [np.cross(x, y) for x in a[3].T for y in b[3].T]
    for direction in directions:
        length = np.linalg.norm(direction)
        if length < 1e-8:
            continue
        direction = direction / length
        reach = np.abs(direction @ a[3]) @ a[4] + np.abs(direction @ b[3]) @ b[4]
        if reach - abs(delta @ direction) <= 1e-8:
            return False
    return True


def audit(candidate, *, step=15):
    module = entrant(candidate)
    compiled = compile_shape(module.candidate_shape())
    animation = next(a for a in compiled['animations'] if a['code'] == 'survey')
    quantity = animation['quantityframes']
    # Include keyframe boundaries, fractional midpoints, and both sides of wrap.
    keys = sorted(float(k['frame']) for k in animation['keyframes'])
    frames = sorted(set([*range(0, quantity, step), *keys,
        *((a + b) / 2 for a, b in zip(keys, keys[1:])), quantity - .001, 0]))
    allowed = {frozenset(pair) for pair in module.METADATA.get('intentionalContacts', [])}
    names = {b[0] for b in posed_boxes(compiled, 0)}
    for pair in allowed:
        if len(pair) != 2 or not pair.issubset(names):
            raise ValueError(f'{candidate}: bearing exception must name two actual cuboids: {sorted(pair)}')
    collisions = {}
    minimum, maximum = np.full(3, np.inf), np.full(3, -np.inf)
    for frame in frames:
        boxes = posed_boxes(compiled, frame)
        lows, highs = np.array([b[5] for b in boxes]), np.array([b[6] for b in boxes])
        owners = np.array([b[1] for b in boxes])
        minimum, maximum = np.minimum(minimum, lows.min(0)), np.maximum(maximum, highs.max(0))
        for i, box in enumerate(boxes):
            possible = np.where(np.all(np.minimum(highs, box[6]) - np.maximum(lows, box[5]) > 1e-8, axis=1)
                & (owners != box[1]) & (np.arange(len(boxes)) > i))[0]
            for j in possible:
                pair = frozenset((box[0], boxes[j][0]))
                if pair not in allowed and pair not in collisions and intersects(box, boxes[j]):
                    collisions[pair] = frame
    first, last = posed_boxes(compiled, 0), posed_boxes(compiled, quantity - 1)
    loop_error = max(max(float(np.max(np.abs(a[2] - b[2]))),
        float(np.max(np.abs(a[3] - b[3])))) for a, b in zip(first, last))
    return {'sampleFrames': step, 'samples': len(frames), 'seconds': quantity / 30,
        'loopMaxPoseError': loop_error,
        'boundsUnits': [(minimum * 16).round(5).tolist(), (maximum * 16).round(5).tolist()],
        'intentionalContacts': [sorted(p) for p in sorted(allowed, key=lambda p: sorted(p))],
        'collisions': [{'parts': sorted(pair), 'frame': frame} for pair, frame in collisions.items()]}


def build_review(root, candidates=FINALISTS):
    root = Path(root).resolve()
    review = (root / REVIEW_ROOT).resolve()
    managed, staging, backup = (review / name for name in ('current', '.current-build', '.current-old'))
    for path in (review, managed, staging, backup):
        path.resolve().relative_to(root)
    review.mkdir(parents=True, exist_ok=True)
    for path in (staging, backup):
        if path.exists():
            shutil.rmtree(path)
    package = ModelPackage('cartography_table_review')
    descriptions, evidence = [], {}
    for candidate in candidates:
        module = entrant(candidate)
        package.shape(module.candidate_shape(), f'{REVIEW_ROOT.as_posix()}/.current-build/{candidate}/rest.shape.json')
        descriptions.append(f'- `{candidate}` - {module.METADATA["name"]}: {module.METADATA["concept"]}')
        source = Path(module.__file__).resolve()
        evidence[candidate] = {'source': source.relative_to(Path(__file__).resolve().parents[2]).as_posix(),
            'sha256': hashlib.sha256(source.read_bytes()).hexdigest(), 'metadata': module.METADATA,
            'clearance': audit(candidate)}
    build_package(package, root, write=True)
    (staging / '.gearwright-review.json').write_bytes(json_bytes({
        'version': 1, 'source': 'graphics/review/cartography_table.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current', 'candidates': list(candidates),
        'states': ['rest'], 'animations': ['survey'],
        'decision': {'status': 'awaiting-maintainer', 'runtimePromotion': False},
        'evidence': evidence,
    }))
    (staging / 'README.md').write_text('\n'.join(['# Cartography table finalists', '', *descriptions, '',
        'Temporal gear powered. Map-marker storage and sharing is the intended gameplay role; this package previews geometry and animation only.',
        'Select survey and Play animation in the reviewer. Animation uses 30 frames per second. All views use the same camera scale.',
        'Clipping reports sample every half second, keyframes, interval midpoints, and the loop boundary. They are diagnostics; Vintage Story remains authoritative.',
        'Maintainer choice is required before runtime implementation.', '']), encoding='utf-8')
    ledger = Path(__file__).with_name('cartography_tournament.json')
    if ledger.exists():
        shutil.copyfile(ledger, staging / 'tournament.json')
    if managed.exists():
        managed.replace(backup)
    staging.replace(managed)
    if backup.exists():
        shutil.rmtree(backup)
    return managed


def render_review(root, game, managed, candidates, *, motion=False):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image, ImageDraw, ImageFont
    parser = build_parser()
    font = ImageFont.load_default(size=20)
    width, height = 600, 600
    sheet = Image.new('RGB', (width * min(2, len(candidates)), (height + 55) * math.ceil(len(candidates) / 2)), (20, 23, 28))
    draw = ImageDraw.Draw(sheet)
    for index, candidate in enumerate(candidates):
        shape = managed / candidate / 'rest.shape.json'
        quantity = json.loads(shape.read_text())['animations'][0]['quantityframes']
        common = ['--vintage-story', str(game), '--mod', str(root), '--model', str(shape),
            '--strict-textures', '--orthographic', '--orthographic-scale', '3.0',
            '--camera-target', '1,1,.5', '--animation', 'survey', '--light-direction', '.6,.7,-1']
        stills = managed / candidate / 'stills'
        paths = run(parser.parse_args([*common, '--views', 'isometric,front,back,left,right,top',
            '--size', f'{width}x{height}', '--frames', '0', '--contact-sheet', '--output', str(stills)]), root)
        x, y = index % 2 * width, index // 2 * (height + 55)
        draw.text((x + 16, y + 16), entrant(candidate).METADATA['name'], font=font, fill=(236, 224, 205))
        with Image.open(paths[0]) as image:
            sheet.paste(image.convert('RGB'), (x, y + 55))
        phases = [0, quantity / 4, quantity / 2, 3 * quantity / 4, quantity - 1]
        run(parser.parse_args([*common, '--views', 'isometric', '--size', '480x480',
            '--frames', ','.join(f'{p:g}' for p in phases), '--contact-sheet',
            '--output', str(managed / candidate / 'phases')]), root)
        if motion:
            # Full duration at 2 fps; no time compression. Reviewer supplies 30 fps.
            frames = list(range(0, quantity, 15))
            files = run(parser.parse_args([*common, '--views', 'isometric', '--size', '420x420',
                '--frames', ','.join(map(str, frames)), '--output', str(managed / candidate / 'motion')]), root)
            images = []
            for file in files:
                with Image.open(file) as image:
                    images.append(image.convert('RGB'))
            images[0].save(managed / candidate / 'survey.gif', save_all=True, append_images=images[1:],
                duration=500, loop=0, optimize=False)
        print(f'Rendered {candidate}', flush=True)
    sheet.save(managed / 'comparison.png')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.cwd())
    parser.add_argument('--vintage-story', type=Path)
    parser.add_argument('--entrants', nargs='+', choices=tuple(ENTRANTS), default=FINALISTS)
    parser.add_argument('--render', action='store_true')
    parser.add_argument('--motion', action='store_true')
    parser.add_argument('--audit', action='store_true')
    parser.add_argument('--audit-step', type=int, choices=(1, 5, 15), default=15)
    parser.add_argument('--verify-previews', action='store_true')
    args = parser.parse_args()
    if args.verify_previews:
        from PIL import Image
        managed = args.root.resolve() / REVIEW_ROOT / 'current'
        for candidate in args.entrants:
            compiled = json.loads((managed / candidate / 'rest.shape.json').read_text())
            expected = compiled['animations'][0]['quantityframes'] / 30 * 1000
            with Image.open(managed / candidate / 'survey.gif') as preview:
                duration = 0
                for frame in range(preview.n_frames):
                    preview.seek(frame)
                    preview.load()
                    duration += preview.info.get('duration', 0)
                if abs(duration - expected) > 10:
                    raise ValueError(f'{candidate}: preview duration {duration} ms differs from {expected} ms')
                print(f'{candidate}: decoded {preview.n_frames} frames, {duration / 1000:g} seconds, actual pace')
        return
    if args.audit:
        for candidate in args.entrants:
            print(json.dumps({candidate: audit(candidate, step=args.audit_step)}, indent=2))
        return
    if (args.render or args.motion) and args.vintage_story is None:
        parser.error('--render/--motion requires --vintage-story')
    managed = build_review(args.root, args.entrants)
    if args.render or args.motion:
        render_review(args.root, args.vintage_story, managed, args.entrants, motion=args.motion)
    print(managed.relative_to(args.root.resolve()).as_posix())


if __name__ == '__main__':
    main()
