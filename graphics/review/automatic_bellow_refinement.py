"""Reproduce approved A with leather-safe travel; this builder writes review files only."""
from __future__ import annotations

import argparse
from collections import OrderedDict
import copy
from dataclasses import replace
import math
from pathlib import Path
import shutil

import numpy as np

from gearwright_graphics.animation import apply_animation
from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.geometry import triangles
from gearwright_graphics.model import ElementRef, Keyframe, ModelPackage
from graphics.models.large_bellows import mechanism
from graphics.models.parts.reciprocating_drive import rebuild_crank
from graphics.review.large_bellows import (
    add_chamber_pose, finish_animation, import_bellows, read_source, reservoir_cycle,
)
from graphics.review.lateral_drive_clearance import intersects, posed_boxes
from graphics.review.lateral_motion_system import _crank_state, _pivot

REVIEW_ROOT = Path('generated/automatic-bellow-refinement-review/current')
DESCRIPTIONS = OrderedDict((
    ('a-forged-draw-straps', 'Approved A: broad forged draw straps, forked board shoes and bronze eyes, with the upper folds kept within native travel.'),
))
STATES = ('top-connected', 'bottom-connected')
from graphics.models.parts.large_bellows_motion import (
    top_state as pose, bottom_state as bottom_pose, lift_length as link_length,
    lower_link_length, LOWER_ANCHOR,
)


def candidate_shape(document, candidate, state):
    if candidate not in DESCRIPTIONS or state not in STATES:
        raise ValueError('Unknown automatic bellow candidate or connection state')
    top = state == 'top-connected'
    shape = mechanism(top)
    shape.id = candidate + '-' + state
    import_bellows(document, shape, exclude=('LINKAGE-1d',))
    crank = _crank_state(through=True, throw=3)
    rebuild_crank(crank, through=True)
    for texture in crank.textures.values():
        shape.texture(texture.key, texture.location, size=texture.size)
    mount = _pivot(shape, 'gw-shaft-mount', (24, 24 if top else -8, 8), rotation=(0, 90, 0))
    for element in crank.elements:
        shape.elements.append(replace(element, parent=element.parent or mount.name))
        shape._refs[element.name] = ElementRef(shape.id, element.name)
    frames = []
    reservoir, intake, _, _ = reservoir_cycle([bottom_pose(p)[-1] for p in range(361)])
    def bar(a, b):
        return {'offsetX': (a[0] + b[0]) / 2, 'offsetY': (a[1] + b[1]) / 2,
                'rotationZ': math.degrees(math.atan2(a[0] - b[0], b[1] - a[1]))}
    for phase in range(361):
        journal, input_pin, output, pin, angle, value = (pose if top else bottom_pose)(phase)
        fill = value if top else reservoir[phase]
        values = OrderedDict((
            ('gw-crank-phase', {'rotationX': phase, 'rotShortestDistanceX': False}),
            ('gw-bellows-rod', bar(journal, input_pin)),
            ('gw-bellows-rocker', {'rotationZ': angle}),
            ('gw-bellows-plate-pin', {'offsetX': pin[0], 'offsetY': pin[1],
                                      'rotationZ': 11.5 * fill if top else value}),
        ))
        for side in ('front', 'back'):
            values['gw-bellows-lift-' + side] = bar(pin, output) if top else bar(output, pin)
        add_chamber_pose(values, set(shape._refs), -12 + 10.5 * fill if top else value,
                         fill,
                         fill < pose(phase - .1)[-1] if top else intake[phase])
        frames.append(Keyframe(phase, values))
    return finish_animation(shape, frames)


def polygon_overlap(a, b):
    """Positive-area overlap of convex polygons in a common 2D plane."""
    for polygon in (a, b):
        for i in range(len(polygon)):
            edge = polygon[(i + 1) % len(polygon)] - polygon[i]
            normal = np.array((-edge[1], edge[0]))
            length = np.linalg.norm(normal)
            if length < 1e-10:
                continue
            normal /= length
            p, q = a @ normal, b @ normal
            if min(p.max(), q.max()) - max(p.min(), q.min()) <= 1e-7:
                return False
    return True


def surface_contacts(compiled, phase, surfaces=None):
    """Same-facing coplanar faces involving an added bellows fitting.

    Opposite-facing butt joints are internal contacts, not competing visible
    surfaces. Native/native and crank/crank contacts are outside this change.
    """
    if surfaces is None:
        surfaces = triangles(apply_animation(compiled, 'shaft-bellows', phase))
    vertices = np.array([t.vertices for t in surfaces])
    normals = np.array([t.normal for t in surfaces])
    lows, highs = vertices.min(axis=1), vertices.max(axis=1)
    contacts = set()
    for i, face in enumerate(surfaces):
        if not face.name.startswith('gw-bellows-'):
            continue
        possible = np.where((normals @ face.normal > 1 - 1e-8) &
            np.all(np.minimum(highs, highs[i]) >= np.maximum(lows, lows[i]) - 1e-7, axis=1))[0]
        axes = [j for j in range(3) if j != int(np.argmax(np.abs(face.normal)))]
        for j in possible:
            other = surfaces[j]
            if other.name == face.name or (other.name.startswith('gw-bellows-') and j <= i):
                continue
            pair = tuple(sorted((face.name, other.name)))
            if pair in contacts or np.max(np.abs((other.vertices - face.vertices[0]) @ face.normal)) > 1e-7:
                continue
            if polygon_overlap(face.vertices[:, axes], other.vertices[:, axes]):
                contacts.add(pair)
    return sorted(contacts)


def mark_anchors(document, candidate):
    document = copy.deepcopy(document)
    def visit(elements):
        for element in elements:
            center = {'TopPlate-PIVOT': (14.8095, 2.5, 7),
                      'BottomPlatePIVOT': (LOWER_ANCHOR[0], LOWER_ANCHOR[1] + 1, 7)}.get(element['name'])
            if center:
                element.setdefault('children', []).append({
                    'name': element['name'] + '-attachment-probe',
                    'from': [v - .01 for v in center], 'to': [v + .01 for v in center], 'faces': {}})
            visit(element.get('children', []))
    visit(document['elements'])
    return document


def leather_overlap(shape, phase, compiled=None, surfaces=None):
    """Side-view overlap of adjacent native folds at sections along the bag.

    Check the actual leather triangles, including the rear sections where
    excessive hinge separation first opens a visible slot. Negative values
    are gaps, in model units. Synthetic fixtures without leather return None.
    """
    parents = {e.name: e.parent for e in shape.elements}
    roots = {'Fold4-PIVOT-top': 4, 'Fold5-PIVOT-top': 5, 'Fold6-PIVOT-top': 6}
    owners = {}
    for name in parents:
        ancestor = name
        while ancestor and ancestor not in roots:
            ancestor = parents.get(ancestor)
        if ancestor:
            owners[name] = roots[ancestor]
    if compiled is None:
        compiled = compile_shape(shape)
    if surfaces is None:
        surfaces = triangles(apply_animation(compiled, 'shaft-bellows', phase))
    leather = [(owners[t.name], t.vertices * 16) for t in surfaces if t.name in owners and t.texture == 'leather']
    if not leather:
        return None
    vertices = np.array([entry[1] for entry in leather])
    a, b = vertices.reshape(-1, 3), np.roll(vertices, -1, axis=1).reshape(-1, 3)
    groups = np.repeat([entry[0] for entry in leather], 3)
    sides = np.repeat(vertices[:, :, 2].mean(axis=1) >= 8, 3)
    dx = b[:, 0] - a[:, 0]
    overlaps = []
    for x in np.arange(8, 28.1, 1):
        fraction = np.divide(x - a[:, 0], dx, out=np.full_like(dx, -1), where=np.abs(dx) > 1e-10)
        ys = a[:, 1] + fraction * (b[:, 1] - a[:, 1])
        for side in (0, 1):
            crossing = (sides == side) & (fraction >= 0) & (fraction <= 1)
            sections = {group: ys[crossing & (groups == group)] for group in (4, 5, 6)}
            for low, high in ((4, 5), (5, 6)):
                if len(sections[low]) and len(sections[high]):
                    overlaps.append(max(sections[low]) - min(sections[high]))
    return min(overlaps) if overlaps else None


def audit(shape, step=5):
    compiled = compile_shape(shape)
    visible = {e.name for e in shape.elements if any(f.enabled for f in e.faces.values())}
    moving = set()
    parents = {e.name: e.parent for e in shape.elements}
    roots = {'gw-bellows-rod', 'gw-bellows-rocker', 'gw-bellows-plate-pin',
             'gw-bellows-lift-front', 'gw-bellows-lift-back'}
    for name in visible:
        ancestor = name
        while ancestor:
            if ancestor in roots:
                moving.add(name)
                break
            ancestor = parents.get(ancestor)
    collisions, contacts, leather_gaps = {}, {}, []
    minimum_overlap = None
    for phase in range(0, 361, step):
        all_boxes = posed_boxes(compiled, phase)
        anchor = 'TopPlate-PIVOT' if shape.id.endswith('top-connected') else 'BottomPlatePIVOT'
        probe = next((b for b in all_boxes if b[0] == anchor + '-attachment-probe'), None)
        if probe is not None:
            pin = next(b for b in all_boxes if b[0] == 'gw-bellows-pin')
            np.testing.assert_allclose(probe[2], pin[2], atol=1e-9,
                err_msg=f'{shape.id}: fitting detached from native board at {phase} degrees')
        boxes = [b for b in all_boxes if b[0] in visible]
        lows, highs = np.array([b[5] for b in boxes]), np.array([b[6] for b in boxes])
        for first in (b for b in boxes if b[0] in moving):
            possible = np.where(np.all(np.minimum(highs, first[6]) - np.maximum(lows, first[5]) > 1e-8, axis=1))[0]
            for index in possible:
                second = boxes[index]
                # Assembly joints within a rigid part are intentional. Check
                # different moving assemblies, the body and the added frame.
                def owner(name):
                    while name not in roots and parents.get(name):
                        name = parents[name]
                    return name
                if first[0] == second[0] or owner(first[0]) == owner(second[0]):
                    continue
                # Pins enter their seats; shoe feet fasten to the upper board.
                if first[0].startswith(('gw-bellows-rocker-pin-', 'gw-bellows-pin')):
                    continue
                if first[0].startswith('gw-bellows-shoe-foot-') and second[0].startswith(('TopPlate', 'BottomPlate')):
                    continue
                pair = tuple(sorted((first[0], second[0])))
                if pair not in collisions and intersects(first, second):
                    collisions[pair] = phase
        surfaces = triangles(apply_animation(compiled, 'shaft-bellows', phase))
        overlap = leather_overlap(shape, phase, compiled, surfaces)
        if overlap is not None:
            minimum_overlap = overlap if minimum_overlap is None else min(minimum_overlap, overlap)
            if overlap < 0:
                leather_gaps.append({'phase': phase, 'gapModelUnits': -overlap})
        for pair in surface_contacts(compiled, phase, surfaces):
            contacts.setdefault(pair, phase)
    return {'sampleDegrees': step, 'nativeBoardAttachmentChecked': probe is not None,
            'minimumLeatherOverlapModelUnits': minimum_overlap, 'leatherGaps': leather_gaps,
            'collisions': [dict(first=a, second=b, phase=p) for (a, b), p in collisions.items()],
            'coplanarFaces': [dict(first=a, second=b, phase=p) for (a, b), p in contacts.items()]}


def travel(candidate):
    values = [pose(p) for p in range(361)]
    fills = [v[-1] for v in values]
    return {'upperDegrees': (max(fills) - min(fills)) * 11.5,
            'lowerDegrees': (max(fills) - min(fills)) * 10.5,
            'pinTravelModelUnits': max(v[3][1] for v in values) - min(v[3][1] for v in values),
            'closedPhase': min(range(361), key=lambda p: fills[p]),
            'openPhase': max(range(361), key=lambda p: fills[p])}


def build_review(root, document, *, step=5):
    root = Path(root).resolve()
    managed = (root / REVIEW_ROOT).resolve()
    staging, backup = managed.with_name('.current-build'), managed.with_name('.current-old')
    for path in (managed, staging, backup):
        path.relative_to((root / 'generated').resolve())
    for path in (staging, backup):
        if path.exists():
            shutil.rmtree(path)
    package = ModelPackage('automatic_bellow_refinement_review')
    reports = {}
    for candidate in DESCRIPTIONS:
        for state in STATES:
            shape = candidate_shape(mark_anchors(document, candidate), candidate, state)
            package.shape(shape, f'{staging.relative_to(root).as_posix()}/{candidate}/{state}.shape.json')
            reports[candidate + '/' + state] = audit(shape, step)
            report = reports[candidate + '/' + state]
            print(f'{candidate}/{state}: {len(report["collisions"])} collisions, '
                  f'{len(report["coplanarFaces"])} coplanar face pairs', flush=True)
    build_package(package, root, write=True)
    (staging / 'clearance.json').write_bytes(json_bytes(reports))
    motion = {candidate: travel(candidate) for candidate in DESCRIPTIONS}
    (staging / '.gearwright-review.json').write_bytes(json_bytes({
        'version': 1, 'source': 'graphics/review/automatic_bellow_refinement.py',
        'managedPath': REVIEW_ROOT.as_posix(), 'purpose': 'Stronger upper draw and separated connection fitting faces',
        'candidates': list(DESCRIPTIONS), 'states': list(STATES), 'animations': ['shaft-bellows'],
        'briefs': dict(DESCRIPTIONS), 'motion': motion,
        'decision': {'status': 'approved', 'runtimePromotion': True,
                     'approvedCandidate': 'a-forged-draw-straps', 'pendingCandidates': [],
                     'approvedReference': (REVIEW_ROOT / 'a-forged-draw-straps/top-connected.shape.json').as_posix(),
                     'approval': 'Maintainer selected A, requiring reduced travel to prevent leather gaps before frame 50.'},
    }))
    (staging / 'README.md').write_text('\n'.join([
        '# Automatic Bellow refinement', '',
        *[f'- `{key}` - {value}' for key, value in DESCRIPTIONS.items()], '',
        'Approved A uses a 3.3-unit upper output radius and the native maximum fold opening. '
        'The upper folds share the larger opening; the lower chamber uses more of its existing travel. '
        'All links retain fixed lengths and close at every crank angle.', '',
        'The lower attachment moves the board pin forward and below the original rib. '
        'Its 3.8-unit rocker output and revised constant link length keep the board within '
        'its existing -12 to -1.5 degree envelope. Forked shoes replace the embedded clevis plates. '
        'Upper bearing seats project beyond the posts and pin ends; lower hangers are inset from '
        'the base surfaces so none of these joints shares an outward face.', '',
        *[f'{key}: upper {v["upperDegrees"]:.2f} degrees, lower {v["lowerDegrees"]:.2f} degrees, '
          f'board pin vertical travel {v["pinTravelModelUnits"]:.2f}/16 blocks.' for key, v in motion.items()], '',
        'Load path: compact iron straps pull through bronze eyes into forked board shoes. '
        'Iron keeps the slender draw member stiff; bronze carries pin wear. The frame stays oak.', '',
        'The surface audit includes the added fittings against the installed body and one another. '
        'Same-facing positive-area overlaps are reported separately from collision checks. '
        'Opposite-facing butt joints, pins entering seats and board shoe mounting contact are intentional.', '',
        'A is approved and promoted with the requested travel correction. Upper leather motion stays '
        'within the native range. Server pumping and client motion use the same link dimensions; '
        'air supplied per turn retains its released calibration. The native body and saved data are unchanged.', '',
    ]), encoding='utf-8')
    if managed.exists():
        managed.replace(backup)
    staging.replace(managed)
    if backup.exists():
        shutil.rmtree(backup)
    if any(report['collisions'] or report['coplanarFaces'] or report.get('leatherGaps')
           for report in reports.values()):
        raise ValueError('Refined bellows clearance failed; inspect the managed clearance.json')
    return managed


def render_review(root, game, managed):
    from gearwright_graphics.photoshoot import build_parser, run
    from PIL import Image, ImageDraw, ImageFont
    candidate = 'a-forged-draw-straps'
    phases = (0, 25, 49, 176, 353)
    for state in STATES:
        args = ['--vintage-story', str(game), '--mod', str(root),
            '--model', str(managed / candidate / (state + '.shape.json')),
            '--strict-textures', '--views', 'front-right,front,back,left,right,top,bottom',
            '--lighting', 'flat', '--light-direction', '.6,.7,-1', '--size', '640x640',
            '--orthographic', '--orthographic-scale', '3.3' if state == 'top-connected' else '3.8',
            '--camera-target', '.95,1.02,.5' if state == 'top-connected' else '.95,.3,.5',
            '--animation', 'shaft-bellows', '--frames', ','.join(map(str, phases)),
            '--output', str(managed / candidate / state / 'renders')]
        run(build_parser().parse_args(args), root)
    sheet = Image.new('RGB', (1920, 688), (20, 23, 28))
    draw = ImageDraw.Draw(sheet)
    for column, phase in enumerate((0, 25, 49)):
        x = column * 640
        draw.text((x + 16, 12), f'APPROVED A | FRAME {phase}',
                  font=ImageFont.load_default(size=23), fill=(235, 224, 205))
        with Image.open(managed / candidate / 'top-connected' / f'renders/front-right-shaft-bellows-{phase}.png') as photo:
            sheet.paste(photo.convert('RGB'), (x, 48))
    sheet.save(managed / 'approved.png')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.cwd())
    parser.add_argument('--vintage-story', type=Path, required=True)
    parser.add_argument('--step', type=int, choices=(1, 5, 30), default=5)
    parser.add_argument('--render', action='store_true')
    parser.add_argument('--inspect', action='store_true')
    args = parser.parse_args()
    if args.inspect:
        shape = candidate_shape(read_source(args.vintage_story), 'a-forged-draw-straps', 'top-connected')
        for frame in (0, 25, 49, 176, 353):
            print(frame, 'minimum native leather overlap:', leather_overlap(shape, frame))
        return
    managed = build_review(args.root, read_source(args.vintage_story), step=args.step)
    if args.render:
        render_review(args.root, args.vintage_story, managed)
    print(managed.relative_to(args.root.resolve()).as_posix())


if __name__ == '__main__':
    main()
