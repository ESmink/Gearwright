"""Build and photograph the approved Worldspike gravity ram in one managed folder."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil

from PIL import Image
from gearwright_graphics.compiler import compile_shape
from gearwright_graphics.photoshoot import build_parser, run as shoot
from graphics.review.ground_scanner_render import make_sheet
from graphics.models.parts.worldspike_gravity import CANDIDATE, REVIEW_SHA256, build_shape


REVIEW = Path('generated/worldspike-winding-review')
README = """# Worldspike winding study

- b-gravity-ram — The lifting screw raises a stepped stack of granite in an iron shoe. Through-bolts tie the stack to the striker. The open upper bay shows the raised weight and the distance it can drop.

Look along the input side for the three ten-to-forty tooth pairs. The small bronze pinions share shafts with the preceding large wheels. The turquoise middle wheel carries power. A single-start worm then drives the bronze 24-tooth wheel at the foot of the lifting screw. The screw advances about 0.97 model units per turn. Split bronze nuts carry the crosshead and the ram slides in two rear guides. The front lever spreads the nuts before the blow so the ram can fall while the screw stands still.

The maple wheel bodies carry replaceable iron cogs. Bronze takes the sliding wear in the nuts, journals and worm wheel. The screw flights and strike face use steel. The screw thrust bearing transfers the winding load into the bed.

**Wind under load** shows eight seconds at 40% reference speed, starting at half charge. Power stalls from seconds four through six. **Charge travel** lets you scrub the whole hour from landed to raised. **Release** shows the charged hold, opening nuts and strike at normal speed. The compact drive retains its phase through the blow.
"""


def photograph(root, game, folder, *, motion):
    hero, details = [], []
    parser = build_parser()
    common = ['--vintage-story',str(game),'--mod',str(root),'--strict-textures','--orthographic',
              '--camera-target','1.43,1.46,1.48','--orthographic-scale','3.95',
              '--background','#303941','--light-direction=-.7,1,-.85','--size','520x520']
    perspective = ['--views','front-left','--camera-position=-3.35,3.30,-4.65']
    candidate, title = CANDIDATE, 'Gravity ram'
    path=folder/candidate
    def render(subdir, animation, frames, *options):
        return shoot(parser.parse_args([*common,'--model',str(path/'assembly.shape.json'),
                     '--animation',animation,'--frames',','.join(map(str,frames)),
                     '--output',str(path/subdir),*options]),root)
    poses=render('fixed-render-assembly','charge-travel',(0,50,100),*perspective)
    for label, pose in zip(('Landed','Half wound','Charged'), poses, strict=True):
        hero.append((title+'   /   '+label,pose))
    render('orthographic','charge-travel',(100,), '--views','front,back,right,left,top')
    details.extend([(title+'   /   Split nut releasing',
                     render('release-detail','release',(21,),*perspective,
                            '--camera-target','1.5,1.95,1.15','--orthographic-scale','1.9')[0]),
                    (title+'   /   Impact',render('impact','release',(35,),*perspective)[0])])
    drive_parts=('arbor-*','pinion-*','wheel-*','worm-*','crown-tooth-*','crown-spoke-*',
                 'crown-rim-*','crown-drive-key','screw-arbor','screw-thread-*','jaw-*','nut-lug-*')
    selection=[arg for part in drive_parts for arg in ('--only',part)]
    render('drive-cutaway','wind-under-load',(0,),*perspective,*selection,
           '--camera-position=-6.5,4.3,-3.2','--camera-target','.99,1.25,1.15',
           '--orthographic-scale','2.95','--size','620x620')
    if motion:
        # Preserve real elapsed time across the two-second stall.
        frames=[*range(90,121,2),*range(180,211,2)]
        images=render('winding-motion','wind-under-load',frames,*perspective,
                      '--camera-target','.82,1.26,1.00','--orthographic-scale','2.65','--size','400x400')
        make_clip(folder/'wind-stall-resume.gif',frames,images)
        frames=[0,12,*range(14,36,2),35,50]
        images=render('release-motion','release',frames,*perspective,'--size','400x400')
        make_clip(folder/'gravity-ram-release.gif',frames,images)
    make_sheet(folder/'gravity-ram.png',hero,columns=3,size=520)
    make_sheet(folder/'gravity-ram-trip.png',details,columns=2,size=520)


def make_clip(destination, frames, paths):
    images=[]
    for path in paths:
        with Image.open(path) as still:
            images.append(still.convert('RGB'))
    times=[round(f*100/30)*10 for f in frames]
    durations=[b-a for a,b in zip(times,times[1:])] + [500]
    images[0].save(destination,save_all=True,append_images=images[1:],duration=durations,loop=0)


def build_review(root, game=None, motion=False):
    root=Path(root).resolve()
    folder=root/REVIEW
    staging, current, backup=(folder/name for name in ('.current-build','current','.current-old'))
    for path in (staging,current,backup):
        if path.resolve()!=path or not path.is_relative_to(root):
            raise ValueError('Worldspike review outputs must stay inside the managed folder')
    folder.mkdir(parents=True,exist_ok=True)
    if backup.exists() and not current.exists():
        backup.rename(current)
    for path in (backup,staging):
        if path.exists():
            shutil.rmtree(path)
    staging.mkdir()
    dest=staging/CANDIDATE
    dest.mkdir()
    shape=compile_shape(build_shape(review=True))
    data=json.dumps(shape,separators=(',',':')).encode('utf-8')
    if hashlib.sha256(data).hexdigest()!=REVIEW_SHA256:
        raise ValueError('The reviewed B geometry or motion changed')
    (dest/'assembly.shape.json').write_bytes(data)
    (staging/'README.md').write_text(README,encoding='utf-8')
    (staging/'.gearwright-review.json').write_text(json.dumps({
        'version':1,'source':'graphics/review/worldspike_winding_review.py',
        'designSource':'graphics/models/parts/worldspike_gravity.py','managedPath':(REVIEW/'current').as_posix(),
        'candidates':[CANDIDATE],'states':['assembly'],'animations':['wind-under-load','charge-travel','release'],
        'decision':{'status':'approved','selected':CANDIDATE,'reviewSha256':REVIEW_SHA256,'runtimePromotion':True},
    },indent=2)+'\n',encoding='utf-8')
    if game:
        photograph(root,game,staging,motion=motion)
    if current.exists():
        current.rename(backup)
    try:
        staging.rename(current)
    except OSError:
        if backup.exists():
            backup.rename(current)
        raise
    if backup.exists():
        shutil.rmtree(backup)
    return current


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--vintage-story',type=Path)
    parser.add_argument('--motion',action='store_true')
    args=parser.parse_args()
    print(build_review(Path.cwd(),args.vintage_story,args.motion).relative_to(Path.cwd()))
