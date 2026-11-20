"""Scanner candidate history and the selected Worldspike review package."""
from __future__ import annotations

import argparse
import hashlib
import math
from pathlib import Path
import shutil

from gearwright_graphics.compiler import build_package, compile_shape, json_bytes
from gearwright_graphics.model import ModelPackage, Shape

REVIEW_ROOT = Path('generated/ground-scanner-review')
STATES = ('skeleton', 'temporal-concept')
DESCRIPTIONS = {
    'a-faultbell': 'Faultbell: a tall four-post drop tower, open on the player side, with a replaceable suspended striker.',
    'b-deepknocker': 'Deepknocker: a broad rear fulcrum and long rocking hammer; the moving mass swings toward a separate ground shoe.',
    'c-worldspike': 'Worldspike: a raked reaction frame around a guided plunger; a screw compresses a replaceable impulse stack.',
}
NOTES = {
    'a-faultbell': {
        'test': 'Tests the clearest vertical impact silhouette and the most visible empty first-tier volume.',
        'loadPath': 'Ground shoe receives the strike directly. Four banded oak posts carry the winch bridge and guide loads into two long skids. Iron guide shoes and the striker take impact; the timber does not serve as an impact face.',
        'drive': 'Left shaft drives a small bronze pinion against a large oak-toothed lifting wheel, then the cross-drum and two iron lifting straps. A ratchet holds the drum. Temporal fittings couple the slowly accumulated work to the striker; gravity alone does not explain the proposed scan energy.',
        'support': 'Cross-drum has two bronze journals on the upper side beams and collars outside both journals. The ram is laterally guided at four shoes; the paired lifting straps restrain yaw. The frame retains the empty guides when the ram cartridge is spent.',
        'interface': 'Fit the temporal cassette through the open front at chest height and connect power at the left shaft. The witness strip tracks the rising striker. Pull the guarded release when charged and inspect the front board for results.',
        'repair': 'The proposed scan consumes the temporal cassette, striker linkage and sacrificial shoe liner. The tower, empty guide shoes and board remain. Refit from the open front.',
        'risk': 'Most likely wear is guide-shoe galling and lifting-strap pins; inspect these without dismantling the posts. Iron is justified at the strike and loaded lift contacts, bronze at journals, oak in the large stationary frame. Bare wood at the guides would crush.',
    },
    'b-deepknocker': {
        'test': 'Tests an asymmetric forge hammer with a front target and a rear power bank.',
        'loadPath': 'The hammer rotates around a transverse pin in twin braced rear cheeks. The front shoe takes the downward blow into ground; rear pin reactions pass through the cheek posts and long skids. Cross ties resist spreading.',
        'drive': 'Left input pinion winds the large rear sector and the replaceable torsion cassette around the fulcrum. A captive ratchet holds work while the hammer arm is raised. Release turns the arm toward the front shoe; the temporal cassette supplies the proposed high-energy coupling.',
        'support': 'Both fulcrum ends have bronze bearings, outer iron collars and broad oak bearing stools. Hammer cheeks straddle the central arm. The short drive shaft has two seats and a collar; the supported winding sector shares the fulcrum. Concept sweep: fulcrum Y/Z 32.5/34.5, strike-face center 39/5 gives a 30.21-unit radius; descending through shoe height Y=8 puts that center at Z=16.83, inside the shoe Z=11..23. Final striking-face rotation still needs pose validation.',
        'interface': 'Fit the tier cassette from the right side of the rear fulcrum. The front-left station stays outside the arm sweep: winding pointer, guarded release and results board are together. The open central bay lets the player see the raised hammer and target.',
        'repair': 'After the scan the arm, torsion cassette and shoe liner are spent. The twin fulcrum stools, braces, skids and controls remain. Replace the module from the sides.',
        'risk': 'Fulcrum pins and the hammer neck are the concentrated loads; iron is appropriate there. Broad reinforced oak carries the stationary support. Bare timber pivots would oval under the impulse; bronze bushings are replaceable.',
    },
    'c-worldspike': {
        'test': 'Tests a sloped industrial buttress that carries a screw-loaded compression stack.',
        'loadPath': 'The rear crown pushes against a guided plunger through an impulse cartridge. Two raked oak buttresses carry the crown reaction to wide front feet, while rear ties prevent spreading. The plunger and ground shoe take the shock on iron faces.',
        'drive': 'A rear input and bronze pinion wind an oak-toothed crown wheel on the vertical screw. A keyed pressure plate descends on the screw and compresses the replaceable impulse stack around the plunger. A separate latch releases the loaded plunger for the downward punch. The stack shows the space reserved for the temporal impulse cartridge.',
        'support': 'The screw has a crown thrust seat and a lower radial guide attached to the rear tie. The keyed pressure plate rides two iron rails. The plunger has upper and lower bronze guide frames; the latch is braced directly to the crown.',
        'interface': 'Insert the temporal stack through the low open front bay. A front-left witness rod rises with compression, an iron safety bar guards release at the front-right, and the low front board receives results. Rear input remains accessible between the buttresses.',
        'repair': 'After one scan the impulse stack, screw coupling and plunger cartridge are spent. The raked frame, thrust bridge, guide rails and front controls remain. Refit the cartridge from the front without replacing the buttresses.',
        'risk': 'The thrust seat and latch have the highest compact load. Iron faces carry it; bronze guides address sliding wear. Large banded oak buttresses are adequate as the proposed stationary structure, while unbanded end joints would split. No decorative steel or copper load parts.',
    },
}


def candidate_shape(candidate, state='skeleton'):
    if candidate not in DESCRIPTIONS or state not in STATES:
        raise ValueError('Unknown scanner review candidate or state')
    s = Shape(candidate + '-' + state)
    for key, location in (
        ('oak', 'game:block/wood/debarked/oak'),
        ('iron', 'game:block/metal/sheet-plain/iron2'),
        ('bronze', 'game:block/metal/sheet/tinbronze1'),
        ('temporal', 'game:item/resource/temporalgear'),
    ):
        s.texture(key, location)

    def box(name, a, b, material='oak', **kw):
        return s.box(name, a, b, texture='#' + material, **kw)

    def beam(name, a, b, width=2, material='oak'):
        # Local vertical cuboid rotated onto a general 3D segment.
        dx, dy, dz = (b[i] - a[i] for i in range(3))
        length = math.sqrt(dx*dx + dy*dy + dz*dz)
        rx = math.degrees(math.atan2(dz, math.sqrt(dx*dx + dy*dy)))
        rz = -math.degrees(math.atan2(dx, dy))
        return box(name, (a[0]-width/2, a[1], a[2]-width/2),
                   (a[0]+width/2, a[1]+length, a[2]+width/2), material,
                   rotation_origin=a, rotation=(rx, 0, rz))

    def wheel(name, x, y, z, radius, material='oak', axis='x'):
        # Six open spokes and twelve independent teeth make power parts legible.
        for i in range(6):
            if axis == 'x':
                box(f'{name}-spoke-{i}', (x-.8,y-radius,z-.65), (x+.8,y+radius,z+.65), material,
                    rotation_origin=(x,y,z), rotation=(i*30,0,0))
            else:
                box(f'{name}-spoke-{i}', (x-radius,y-.8,z-.65), (x+radius,y+.8,z+.65), material,
                    rotation_origin=(x,y,z), rotation=(0,i*30,0))
        for i in range(12):
            if axis == 'x':
                box(f'{name}-rim-{i}', (x-.85,y+radius-1.6,z-radius*.28),
                    (x+.85,y+radius-.2,z+radius*.28), material,
                    rotation_origin=(x,y,z), rotation=(i*30,0,0))
                box(f'{name}-tooth-{i}', (x-1,y+radius-1,z-1), (x+1,y+radius+1,z+1), material,
                    rotation_origin=(x,y,z), rotation=(i*30,0,0))
            else:
                box(f'{name}-rim-{i}', (x+radius-1.6,y-.85,z-radius*.28),
                    (x+radius-.2,y+.85,z+radius*.28), material,
                    rotation_origin=(x,y,z), rotation=(0,i*30,0))
                box(f'{name}-tooth-{i}', (x+radius-1,y-1,z-1), (x+radius+1,y+1,z+1), material,
                    rotation_origin=(x,y,z), rotation=(0,i*30,0))

    def temporal_gear(x, y, z):
        # A seated eight-tooth cyan gear, using the inspected native texture.
        for i in range(8):
            box(f'temporal-rim-{i}',(x-1.1,y+1.5,z),(x+1.1,y+2.6,z+.6),
                'temporal',rotation_origin=(x,y,z),rotation=(0,0,i*45))
            box(f'temporal-tooth-{i}',(x-.55,y+2.2,z),(x+.55,y+3.3,z+.6),
                'temporal',rotation_origin=(x,y,z),rotation=(0,0,i*45))
        for i in range(4):
            box(f'temporal-spoke-{i}',(x-.35,y-2,z),(x+.35,y+2,z+.6),
                'temporal',rotation_origin=(x,y,z),rotation=(0,0,i*45))
        box('temporal-retaining-pin',(x-.45,y-.45,z-.15),(x+.45,y+.45,z+.85),'iron')

    def station(x=5, z=3):
        box('control-post',(x,3,z),(x+2,19,z+2))
        box('results-board',(x-2,16,z-1),(x+10,23,z),'oak')
        for n in range(3):
            box(f'result-stone-tab-{n}',(x-1+n*3,18,z-1.25),(x+1+n*3,21,z-1),'bronze')
        box('release-guard',(x+11,16,z),(x+13,23,z+2),'iron')
        box('control-crossbar',(x,16,z),(x+13,18,z+2))
        beam('control-brace',(x+1,9,z+1),(x+12,17,z+1),1.4)
        box('release-handle',(x+11.7,18,z-1),(x+12.3,21,z),'oak')
        box('winding-witness',(x-2,23,z),(x-1,30,z+1),'bronze')
        box('witness-mount',(x-2,22,z),(x+2,24,z+1),'iron')
        box('witness-pointer',(x-3,24 if state=='skeleton' else 28,z-.3),
            (x,25 if state=='skeleton' else 29,z+.3),'iron')

    # Common 48 x 48 footprint; the empty structure is deliberately substantial.
    for side, x in (('left',2),('right',40)):
        box(side+'-skid',(x,0,1),(x+6,3,47))
        for z in (4,40):
            box(f'{side}-foot-band-{z}',(x-.2,2.6,z),(x+6.2,3.5,z+3),'iron')
    for z in (5,40):
        box('base-tie-'+str(z),(8,1,z),(40,4,z+3))

    if candidate == 'a-faultbell':
        for x in (5,39):
            for z in (11,36):
                box(f'post-{x}-{z}',(x,3,z),(x+4,44,z+4))
                for y in (6,35,41):
                    box(f'post-band-{x}-{z}-{y}',(x-.25,y,z-.25),(x+4.25,y+1.1,z+4.25),'iron')
            box('side-crown-'+str(x),(x-1,42,9),(x+5,47,42))
            beam('side-knee-'+str(x),(x+2,15,38),(x+2,41,15),2.5)
        for z in (11,36):
            box('crown-tie-'+str(z),(9,42,z),(39,46,z+4))
        for x in (17,29):
            box('guide-rail-'+str(x),(x,7,19),(x+2,39,21),'iron')
            for y in (10,30):
                box(f'guide-seat-{x}-{y}',(x-1,y,18),(x+3,y+3,23),'bronze')
            beam('guide-anchor-'+str(x),(x+1,11,22),(7 if x==17 else 41,11,38),2)
            beam('upper-guide-anchor-'+str(x),(x+1,32,22),(7 if x==17 else 41,32,38),2)
        box('ground-shoe',(17,0,18),(31,4,30),'iron')
        station()
        if state == 'temporal-concept':
            box('cross-drum-axle',(3,39,24),(45,41,26),'iron')
            for x in (7,39):
                box('drum-journal-'+str(x),(x-2,37,22),(x+3,43,28),'bronze')
                box('drum-collar-'+str(x),(x-2.5,38,23),(x-1.5,42,27),'iron')
            box('winding-drum',(15,37,22),(33,43,28))
            wheel('lifting-wheel',12,40,25,6)
            wheel('input-pinion',12,31,25,3,'bronze')
            box('input-shaft',(0,30,24),(14,32,26),'iron')
            box('input-bearing-stool',(3,23,22),(8,31,28))
            box('input-journal',(3,29,23),(8,33,27),'bronze')
            box('hold-pawl',(10.5,43,29),(13.5,44,33),'iron')
            for x in (20,27):
                box('lifting-strap-'+str(x),(x,23,24),(x+1,38,25),'iron')
            box('striker-mass',(19,18,21),(29,25,29),'iron')
            box('striker-nose',(22,10,23),(26,18,27),'iron')
            box('temporal-cassette',(20,25,21),(28,30,29),'bronze')
            box('cassette-key',(22,26,19),(26,29,21),'iron')
            temporal_gear(24,27,18.3)

    elif candidate == 'b-deepknocker':
        for x in (7,37):
            box('fulcrum-post-'+str(x),(x,3,32),(x+4,34,38))
            beam('front-raker-'+str(x),(x+2,4,9),(x+2,33,35),3.5)
            beam('rear-raker-'+str(x),(x+2,4,44),(x+2,31,35),3)
            box('bearing-cap-'+str(x),(x-1,29,30),(x+5,36,40),'iron')
            box('bronze-bearing-'+str(x),(x-.5,30,32),(x+4.5,35,37),'bronze')
        box('rear-tie',(11,22,36),(37,26,40))
        box('ground-shoe',(18,0,11),(30,8,23),'iron')
        box('shoe-rear-stop',(18,8,22),(30,10,24),'bronze')
        station(4,2)
        if state == 'temporal-concept':
            box('fulcrum-axle',(3,31,33),(45,34,36),'iron')
            for x in (5,42):
                box('fulcrum-collar-'+str(x),(x,30,32),(x+1,35,37),'iron')
            beam('hammer-arm',(24,32.5,34.5),(24,43,5),4.5,'iron')
            box('hammer-head',(19,40,2),(29,47,9),'iron')
            box('hammer-strike-face',(20,38,2),(28,40,8),'bronze')
            box('torsion-cartridge',(16,28,30),(32,38,40),'bronze')
            wheel('winding-sector',13,32.5,34.5,8)
            wheel('input-pinion',13,21.5,34.5,3,'bronze')
            box('input-shaft',(0,20.5,33.5),(15,22.5,35.5),'iron')
            for x in (2,9):
                box('input-seat-'+str(x),(x,14,31),(x+3,21,38))
                box('input-journal-'+str(x),(x,20,32.5),(x+3,23,36.5),'bronze')
            box('sector-hold-pawl',(11,37,39),(15,39,43),'iron')
            box('cassette-service-key',(32,30,31),(35,36,37),'iron')
            temporal_gear(28.7,33,29.3)

    else:
        for x in (6,38):
            beam('raked-buttress-'+str(x),(x+2,4,7),(x+2,43,34),4.5)
            box('rear-upright-'+str(x),(x,3,35),(x+4,45,40))
            box('crown-joint-'+str(x),(x-1,40,32),(x+5,46,41),'iron')
            box('side-tie-'+str(x),(x,10,8),(x+4,13,39))
        box('thrust-crown',(10,41,30),(38,47,39))
        box('rear-lower-tie',(10,15,34),(38,19,39))
        for x in (17,29):
            box('plate-guide-'+str(x),(x,5,25),(x+2,41,27),'iron')
            beam('lower-guide-anchor-'+str(x),(x+1,9,26),(8 if x==17 else 40,9,36),2)
        for y in (7,28):
            box('plunger-guide-front-'+str(y),(18,y,18),(30,y+3,21),'bronze')
            for x in (18,28):
                box(f'plunger-guide-side-{y}-{x}',(x,y,21),(x+2,y+3,27),'bronze')
        box('ground-shoe',(18,0,18),(30,4,30),'iron')
        station()
        if state == 'temporal-concept':
            box('central-plunger',(22,4,22),(26,31,26),'iron')
            box('keyed-pressure-plate',(17,31,20),(31,34,28),'iron')
            box('vertical-screw',(23,34,23),(25,45,25),'iron')
            for y in range(35,44,2):
                box('screw-flight-'+str(y),(22.3,y,22.3),(25.7,y+.7,25.7),'bronze')
            box('crown-thrust-seat',(20,40,20),(28,42,30),'bronze')
            beam('thrust-seat-bracket',(24,42,28),(24,44,34),4,'iron')
            for y in (13,16,19,22,25):
                box('impulse-stack-ring-'+str(y),(20,y,20),(28,y+1.6,28),'bronze')
            wheel('screw-crown-wheel',24,38,24,7,axis='y')
            # Pinion turns on a parallel vertical layshaft; a rear bevel pair is
            # represented openly as the interface envelope at this concept stage.
            wheel('drive-pinion',34,38,24,3,'bronze',axis='y')
            box('layshaft',(33,20,23),(35,40,25),'iron')
            for y in (22,34):
                box('layshaft-journal-'+str(y),(31,y,21),(37,y+2,27),'bronze')
                beam('layshaft-bracket-'+str(y),(36,y+1,24),(40,y+1,36),2,'iron')
            box('rear-input',(33,20,24),(35,22,48),'iron')
            box('rear-input-seat',(31,18,36),(37,24,40),'bronze')
            box('bevel-coupling-envelope',(31,19,21),(37,24,27),'bronze')
            box('release-latch',(26,29,23),(32,31,26),'iron')
            beam('latch-tie',(31,30,25),(32,42,34),2,'iron')
            temporal_gear(24,22,19.3)
    return s


def build_review(root, game=None):
    from graphics.review.worldspike import (
        ANIMATION_CODE, DESIGN_NOTES, FPS, REVIEW_FRAMES,
        clearance_audit, mechanism_audit, skeleton_shape, temporal_shape,
    )
    from tools.graphics.prepare_pose_probe import sample

    root = Path(root).resolve()
    review = root / REVIEW_ROOT
    managed, staging, backup = (review / name for name in ('current', '.current-build', '.current-old'))
    for path in (review, managed, staging, backup):
        if path.resolve() != path:
            raise ValueError('Scanner review directories must stay at their managed paths')
    review.mkdir(parents=True, exist_ok=True)
    if backup.exists() and not managed.exists():
        backup.replace(managed)
    for path in (staging, backup):
        if path.exists():
            shutil.rmtree(path)
    package = ModelPackage('worldspike_review')
    output = f'{REVIEW_ROOT.as_posix()}/.current-build/c-worldspike'
    skeleton = skeleton_shape()
    package.shape(skeleton, f'{output}/skeleton.shape.json')
    package.shape(temporal_shape(), f'{output}/temporal.shape.json')
    selected_hash = '8ffc908f3ea9d29dfc82d0bf948b65b92d6bb0b8354247b223e9a0bf383af7da'
    reference = compile_shape(candidate_shape('c-worldspike', 'skeleton'))
    if hashlib.sha256(json_bytes(reference)).hexdigest() != selected_hash:
        raise ValueError('The selected Worldspike reference has changed')
    compiled_skeleton = compile_shape(skeleton)
    audit = mechanism_audit()
    if not audit['passed']:
        raise ValueError(audit['errors'])
    clearance = clearance_audit()
    if not clearance['passed']:
        raise ValueError(clearance['collisions'])
    build_package(package, root, write=True)
    (staging / 'mechanism-audit.json').write_bytes(json_bytes(audit))
    (staging / 'clearance-audit.json').write_bytes(json_bytes(clearance))
    static_pose = {'quantityframes': 1, 'keyframes': [{'frame': 0, 'elements': {}}]}
    (staging / 'sdk-skeleton-probe.json').write_bytes(json_bytes({
        'schemaVersion': 1, 'animationVersion': 1, 'shape': compiled_skeleton,
        'samples': [sample(compiled_skeleton, static_pose, 0)],
    }))
    (staging / '.gearwright-review.json').write_bytes(json_bytes({
        'version': 1, 'source': 'graphics/review/ground_scanner.py',
        'designSource': 'graphics/review/worldspike.py',
        'managedPath': f'{REVIEW_ROOT.as_posix()}/current',
        'purpose': 'Review the Worldspike geared hoist and gravity strike on the selected C frame',
        'candidates': ['c-worldspike'], 'states': ['skeleton', 'temporal'], 'animations': [ANIMATION_CODE],
        'decision': {
            'status': 'approved-with-clearance-fixes',
            'selectedSkeleton': 'c-worldspike',
            'selectedSkeletonSha256': selected_hash,
            'runtimeSkeletonSha256': hashlib.sha256(json_bytes(compiled_skeleton)).hexdigest(),
            'runtimePromotion': True,
        },
        'animationFps': FPS, 'keyFrames': REVIEW_FRAMES, 'designNotes': DESIGN_NOTES,
    }))
    (staging / 'README.md').write_text(WORLDSPIKE_REVIEW, encoding='utf-8')
    if game is not None:
        from graphics.review.ground_scanner_render import render_review
        render_review(root, game, staging, ANIMATION_CODE, REVIEW_FRAMES)
    if managed.exists():
        managed.replace(backup)
    try:
        staging.replace(managed)
    except OSError:
        if backup.exists():
            backup.replace(managed)
        raise
    if backup.exists():
        shutil.rmtree(backup)
    return managed


WORLDSPIKE_REVIEW = """# Worldspike

The selected C skeleton carries the open hoist inside its raked frame. The
Temporal tier adds the powered drive, two ballast blocks and the central
striker. The left input shaft drives the temporal pinion and the hoist wheel.
Two drums wind together and raise the weights from the ground, lifting
the striker with them. The crown carries the winding load and the
ground shoe sends the released strike into the rock.

The front witness shows the winding progress. At full height, the
guarded release withdraws the input pinion before lifting the pawl.
The weighted crosshead drops 18 model units, or 1.125 blocks, in half a
second. The proposed board
reports stone types and sends common structure pins to a Cartography
Table. The spent kit comes off the frame and leaves the inactive skeleton.

The review clip shows an eight-second wind-up and ends with the proposed
tier swap. The game's power budget, survey logic and repair cost are
design decisions for implementation.
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path.cwd())
    parser.add_argument('--vintage-story', type=Path,
                        help='Render matched review stills before publishing the package')
    args = parser.parse_args()
    print(build_review(args.root, args.vintage_story).relative_to(args.root.resolve()).as_posix())


if __name__ == '__main__':
    main()
