"""Approved B gravity ram, in model units, before the bottom-centre anchor offset."""
from dataclasses import replace
import math

from gearwright_graphics.model import Shape, Vec3, animate


CANDIDATE = 'b-gravity-ram'
REVIEW_SHA256 = 'ea78ad3f4ab52ea60c857fcd8544daed8d8cf52c234ab0a68b0971a5432e3171'
WIND_SECONDS = 3600
INPUT_RADIANS_PER_SECOND = 50
LIFT = 18
PINION, WHEEL, WORM_WHEEL = 10, 40, 24
REDUCTION = (WHEEL / PINION) ** 3 * WORM_WHEEL
LEAD = LIFT * math.tau * REDUCTION / (INPUT_RADIANS_PER_SECOND * WIND_SECONDS)
WORM_RADIUS, WORM_WHEEL_RADIUS = 1.35, 4.65
WORM_PITCH = math.tau * WORM_WHEEL_RADIUS / WORM_WHEEL
SCREW_X, SCREW_Z = 24, 17
WORM_Y, WORM_Z = 10.5, SCREW_Z - WORM_RADIUS - WORM_WHEEL_RADIUS


def bearing_centres():
    # Locate the third shaft at the rear intersection of two pitch circles.
    first, second, last = (24, 24), (24, 14), (WORM_Y, WORM_Z)
    dy, dz = last[0] - second[0], last[1] - second[1]
    distance = math.hypot(dy, dz)
    h = math.sqrt(10**2 - (distance / 2)**2)
    third = (second[0] + dy/2 + dz*h/distance, second[1] + dz/2 - dy*h/distance)
    return first, second, third, last


def sample(clip, frame):
    """Return screw charge, carriage travel, and release cam angle."""
    if clip == 'wind-and-strike':
        if frame <= 260:
            charge = min(frame / 240, 1)
            return charge, LIFT * charge, 0
        return sample('release', frame - 250)
    if clip == 'wind-under-load':
        # Four seconds under drive at 40% reference speed, a two-second stall,
        # then two seconds under drive. First pose starts at exactly half charge.
        seconds = (min(frame, 120) + max(0, frame - 180)) / 30
        charge = .5 + .4 * seconds / WIND_SECONDS
        return charge, LIFT * charge, 0
    if clip == 'charge-travel':
        charge = frame / 100
        return charge, LIFT * charge, 0
    if clip != 'release':
        raise ValueError(clip)
    # The nut tips clear the outer flight at about 13 degrees. The lever
    # finishes its throw during the drop, once it is free of the axial load.
    cam = 13.5 * min(max((frame - 12) / 8, 0), 1) + 76.5 * min(max((frame-20)/6,0),1)
    fall = min(max((frame - 20) / 15, 0), 1)
    return 1, LIFT * (1 - fall**2), cam


class Rig:
    def __init__(self, *, input_rate=INPUT_RADIANS_PER_SECOND, thread_starts=1, thread_steps=10):
        self.input_rate = input_rate
        self.lead = LIFT * math.tau * REDUCTION / (input_rate * WIND_SECONDS)
        self.thread_starts = thread_starts
        self.thread_steps = thread_steps
        self.shape = Shape(CANDIDATE, 32, 32)
        for key, path in (
            ('oak', 'block/wood/debarked/oak'), ('iron', 'block/metal/sheet-plain/iron2'),
            ('bronze', 'block/metal/sheet/tinbronze1'), ('steel', 'block/metal/sheet-plain/steel1'),
            ('temporal', 'item/resource/temporalgear'), ('maple','block/wood/debarked/maple'),
            ('granite','block/stone/rock/granite1'), ('brass','block/metal/sheet-plain/brass3'),
        ):
            self.shape.texture(key, 'game:' + path, size=(32, 32))

    def box(self, name, a, b, material='oak', **kw):
        return self.shape.box(name, a, b, texture='#'+material, **kw)

    def pivot(self, name, origin, rotation=None, parent=None):
        ref = self.shape.pivot(name, origin, parent=parent)
        if rotation:
            self.shape.elements[-1] = replace(self.shape.elements[-1], rotation=Vec3.of(rotation))
        return ref

    def frame(self):
        for x in (14, 39):
            self.box(f'skid-{x}', (x-2, 0, 1), (x+2, 3, 46))
            for z in (4, 38):
                self.box(f'skid-strap-{x}-{z}', (x-2.12, 2.7, z), (x+2.12, 3.35, z+2), 'iron')
        for z in (5, 33):
            self.box(f'bed-tie-{z}', (.75, .45, z), (43.5, 2.4, z+2.3))
        # Recessed oak service treads lead up to the operator's survey register.
        for i in range(4):
            self.box(f'station-tread-{i}',(16,1.25,3+i*1.62),(38.3,2.63,4.52+i*1.62),'maple')
        self.box('station-foot',(35,2.52,4.5),(40.6,4.15,9.5),'iron')
        self.box('station-post',(36.4,4.15,6.2),(39.1,15.2,8.45))
        station=self.pivot('station-slope',(37.6,15.5,7),(25,0,0))
        self.box('register-case',(-5.45,-1.05,-2.65),(5.45,1.1,2.65),'iron',parent=station)
        self.box('register-bezel',(-5.22,1.1,-2.44),(5.22,1.43,2.44),'bronze',parent=station)
        self.box('register-face',(-4.83,1.43,-2.10),(4.83,1.6,2.1),'maple',parent=station)
        for i in range(3):
            x=-3.2+i*3.18
            self.box(f'register-sample-{i}',(x-.91,1.6,-.82),(x+.91,2.04,.95),
                     ('granite','bronze','iron')[i],parent=station)
        self.box('ground-shoe', (19.5, 0, 21.5), (28.5, 3, 30), 'iron')
        self.box('ground-shoe-front-apron', (20, .65, 20.9), (28, 2.05, 21.5), 'bronze')
        for x in (13, 39):
            self.box(f'gantry-sole-{x}', (x-2.5, 1.8, 28), (x+2.5, 4.7, 37))
            self.box(f'gantry-post-{x}', (x-1.6, 4.7, 28), (x+1.6, 44.2, 31.2))
            # Aft rake leaves the ram visible from the drive side.
            floor_z = 43
            dy, dz = 34, -12.5
            self.box(f'gantry-raker-{x}', (x-1.3, 3, floor_z-1.3),
                     (x+1.3, 3+math.hypot(dy,dz), floor_z+1.3),
                     rotation_origin=(x,3,floor_z), rotation=(math.degrees(math.atan2(dz,dy)),0,0))
            for y in (6, 36.6, 41.5):
                self.box(f'post-strap-{x}-{y}', (x-1.76, y, 27.85), (x+1.76, y+.72, 31.35), 'iron')
            self.box(f'post-bolt-{x}', (x-.55, 42, 27.35), (x+.55, 43.1, 27.85), 'bronze')
        self.box('rear-sill', (13, 3, 32), (40.5, 5.45, 36))
        self.box('portal-head', (10.25, 42, 27.2), (41.5, 46, 31.7))
        self.box('portal-cap', (10.05, 45.7, 27), (41.7, 46.6, 31.9), 'iron')
        for x in (19, 29):
            self.box(f'ram-guide-{x}', (x-.5, 4.2, 28.6), (x+.5, 42.1, 29.6), 'iron')
            self.box(f'guide-heel-{x}', (x-.85, 3.6, 28.35), (x+.85, 5.3, 33), 'bronze')
        # Plain-bearing bridge above the screw and its upper travel limit.
        for x in (23, 26):
            self.box(f'crown-corbel-{x}', (x-.85, 39, 18.5), (x+.85, 42.5, 28.2))
        self.screw_bearing('screw-cap-bridge',37.5,39.6,6,1.5,'oak')
        self.screw_bearing('screw-upper-thrust-cap',39.6,40.8,1.65,1.65,'bronze')

    def screw_bearing(self, name, y0, y1, width, depth, material):
        bore=1.04
        for side,x0,x1,z0,z1 in (('west',-width,-bore,-depth,depth),('east',bore,width,-depth,depth),
                                 ('north',-bore,bore,-depth,-bore),('south',-bore,bore,bore,depth)):
            self.box(name+'-'+side,(SCREW_X+x0,y0,SCREW_Z+z0),(SCREW_X+x1,y1,SCREW_Z+z1),material)

    def shaft_support(self, name, x, y, z):
        # Split bronze shell with a square clearance bore round the rotating axle.
        bore, outer = .85, 1.3
        for label, lo, hi in (
            ('bed', (-outer,-outer), (-bore,outer)), ('cap', (bore,-outer), (outer,outer)),
            ('front', (-bore,-outer), (bore,-bore)), ('back', (-bore,bore), (bore,outer)),
        ):
            self.box(f'{name}-{label}', (x-.48,y+lo[0],z+lo[1]),
                     (x+.48,y+hi[0],z+hi[1]), 'bronze')
        self.box(name+'-pedestal', (x-.52, 2.1, z-1.03), (x+.52, y-outer, z+1.03))

    def spur(self, hub, name, plane, teeth, phase, wood, contact):
        # Wheel planes are local to shafts on X. Eight broad rim segments have
        # appreciable depth and leave open windows between the keyed spokes.
        r = teeth*.2
        def radial(label, inner, outer, halfwidth, angle, material, depth):
            self.box(name+'-'+label, (plane-depth,inner,-halfwidth), (plane+depth,outer,halfwidth),
                     material, parent=hub, rotation_origin=(plane,0,0), rotation=(angle,0,0))
        rim = r-.31
        for i in range(8):
            radial(f'felloe-{i}', rim-(1.18 if teeth==WHEEL else .55), rim, rim*math.tan(math.pi/8),
                   i*45, wood, .63 if teeth==WHEEL else .52)
            if teeth==WHEEL:
                # Brass keys clinch each paired felloe joint on its outboard cheek.
                a=math.radians(i*45+20)
                y,z=(r-.87)*math.cos(a),(r-.87)*math.sin(a)
                self.box(f'{name}-felloe-key-{i}',(plane-.74,y-.25,z-.25),
                         (plane-.63,y+.25,z+.25),'brass',parent=hub)
        for i in range(3 if teeth==PINION else 6):
            radial(f'spoke-{i}', .5, rim-.18, .25 if teeth==PINION else .56,
                   i*(120 if teeth==PINION else 60), wood, .39)
        for i in range(teeth):
            radial(f'cog-{i}', rim-.14, r+.26, .227, phase+i*360/teeth, contact, .64)
        self.box(name+'-boss', (plane-.8,-.88,-.88), (plane+.8,.88,.88), 'iron', parent=hub)
        if teeth==WHEEL:
            radial('boss-key', .65,1.55,.4,0,'bronze',.82)
        radial('witness-peg', r*.47, r*.47+.4, .25, 0, 'bronze', .44)

    def drive(self):
        centres = bearing_centres()
        planes = (4.1, 7.8, 11.55)
        supports = ((1.55,5.9), (2.15,9.6), (6.1,13.35), (9.75,16.2,30.4))
        shafts = []
        for i, ((y,z), seats) in enumerate(zip(centres, supports, strict=True)):
            hub = self.pivot(f'shaft-{i}', (0,y,z))
            shafts.append(hub)
            x0 = 0 if i == 0 else min(seats)-1.1
            self.box(f'arbor-{i}', (x0,-.55,-.55), (max(seats)+1.1,.55,.55), 'iron', parent=hub)
            for side, x in enumerate(seats):
                self.shaft_support(f'journal-{i}-{side}', x,y,z)
                self.box(f'bearing-sill-{i}-{side}', (x-.59,.65,5.2), (x+.59,2.12,35))
            for side, x in enumerate((min(seats)-.77,max(seats)+.77)):
                self.box(f'axle-collar-{i}-{side}', (x-.2,-.91,-.91), (x+.2,.91,.91),'iron',parent=hub)
        for i, plane in enumerate(planes):
            y,z = centres[i]
            next_y,next_z = centres[i+1]
            angle = math.degrees(math.atan2(next_z-z, next_y-y))
            self.spur(shafts[i], f'pinion-{i}', plane, PINION, angle, 'bronze', 'bronze')
            body = 'temporal' if i==1 else 'maple'
            self.spur(shafts[i+1], f'wheel-{i}', plane, WHEEL, angle+180+180/WHEEL, body, 'iron')
        # One-start worm. Its crest progresses along X by one wheel tooth pitch per turn.
        worm = shafts[3]
        self.box('worm-core', (21.55,-.81,-.81), (26.45,.81,.81), 'iron',parent=worm)
        for i in range(48):
            x = SCREW_X + (i-23.5)*WORM_PITCH/12
            self.box(f'worm-flight-{i}', (x-.16,.73,-.39), (x+.16,1.55,.39),
                     'steel', parent=worm, rotation_origin=(x,0,0), rotation=((i-23.5)*30+90,0,0))
        self.screw()

    def screw(self):
        hub = self.pivot('lifting-screw', (SCREW_X,0,SCREW_Z))
        r = WORM_WHEEL_RADIUS
        def radial(name, lo, hi, width, y, thickness, angle, material):
            self.box(name, (-width,y,lo), (width,y+thickness,hi),material,parent=hub,
                     rotation_origin=(0,0,0), rotation=(0,angle,0))
        for i in range(12):
            radial(f'crown-rim-{i}',r-1,r-.24,(r-.24)*math.tan(math.pi/12),10,.95,i*30,'bronze')
        for i in range(WORM_WHEEL):
            radial(f'crown-tooth-{i}',r-.4,r+.26,.25,9.85,1.3,(i+.5)*360/WORM_WHEEL,'bronze')
        for i in range(4):
            radial(f'crown-spoke-{i}', .65,r-.7,.42,10.13,.7,i*90,'bronze')
        self.box('screw-arbor',(-.72,3,-.72),(.72,40.98,.72),'iron',parent=hub)
        self.box('crown-drive-key',(-1.15,9.4,-1.15),(1.15,11.6,1.15),'iron',parent=hub)
        self.box('screw-sole', (20.8,0,14.8),(27.2,3,19.2))
        self.screw_bearing('screw-lower-bronze',3,6.9,1.4,1.4,'bronze')
        self.box('lower-thrust-ring',(-1.12,6.9,-1.12),(1.12,7.55,1.12),'iron',parent=hub)
        self.box('upper-thrust-ring',(-1.13,40.81,-1.13),(1.13,41.4,1.13),'iron',parent=hub)
        # Right-hand travel as seen about the game's +Y axis. A stationary nut
        # climbs as the negative screw rotation carries the helix past it.
        for i in range(math.ceil(24.8/self.lead*self.thread_steps)):
            h = 12 + i*self.lead/self.thread_steps
            for start in range(self.thread_starts):
                phase = i*360/self.thread_steps + start*360/self.thread_starts
                name = f'screw-thread-{i}' if start == 0 else f'screw-thread-{i}-{start}'
                radial(name, .68,1.17,.36,h,.25,phase,'steel')

    def striker(self):
        carriage = self.pivot('striker', (24,0,24))
        def carried(name, a, b, material):
            self.box(name,a,b,material,parent=carriage)
        carried('ram-sole',(-2.55,3,-2.1),(2.55,4.35,3.05),'steel')
        carried('ram-taper',(-2.15,4.35,-1.9),(2.15,6.9,2.85),'iron')
        carried('striker-core',(-1.6,6.9,-1.55),(1.6,16,2.55),'iron')
        carried('travelling-crosshead',(-9.75,11.75,-1.6),(11.2,13.6,2.85),'iron')
        for x in (-5,5):
            carried(f'guide-neck-{x}', (x-.72,12.1,2.85),(x+.72,13.4,4.58),'iron')
            for side in (-1,1):
                at = x+side*.81
                carried(f'gib-{x}-{side}',(at-.29,11.9,4.58),(at+.29,13.85,5.83),'bronze')
            carried(f'gib-back-{x}', (x-1.1,12,5.82),(x+1.1,13.75,6.3),'bronze')
        for side in (-1,1):
            # Split half-nuts run in transverse ways. Their two lugs enter the
            # screw grooves at the same helical phase on diametrically opposite sides.
            jaw = self.pivot(f'half-nut-{side}', (0,0,0), parent=carriage)
            def mirror(name, x0,x1,y0,y1,z0,z1, material, parent):
                xa,xb = sorted((side*x0,side*x1))
                self.box(f'{name}-{side}', (xa,y0,z0),(xb,y1,z1),material,parent=parent)
            mirror('jaw-body',1.19,3.02,13.8,16.2,-8.28,-5.72,'bronze',jaw)
            for j in range(2):
                # Thread is defined at +Z at y=12, +X a quarter turn later.
                if self.thread_starts == 1:
                    h = 12 + (2+j+(.25 if side>0 else .75))*self.lead + .37
                    z = -7
                    width = .26
                else:
                    # Opposed starts put both followers at the same height. The
                    # two pads in each jaw follow the steeper helical flank.
                    offset = (2*j-1)*360/self.thread_steps
                    h = 12 + (.25 + offset/360)*self.lead + .32
                    z = -7 - side*math.sin(math.radians(offset))*1.08
                    width = .14
                mirror(f'nut-lug-{j}',.95,1.22,h,h+.25,z-width,z+width,'bronze',jaw)
            mirror('jaw-follower',1.19,2.02,13.9,15.5,-11,-8.24,'iron',jaw)
            mirror('jaw-slide',2.95,4.55,14.15,15.55,-7.8,-6.25,'iron',jaw)
            mirror('yoke-lower-way',3.65,5.85,12.6,14.13,-8.3,-.95,'iron',carriage)
            mirror('yoke-upper-way',3.65,5.85,15.57,16.4,-8.3,-5.75,'iron',carriage)
            mirror('yoke-way-back',3.65,5.85,14.13,15.57,-6.23,-5.75,'iron',carriage)
        cam = self.pivot('trip-cam',(0,14.7,-10.3),parent=carriage)
        self.box('cam-spindle',(-.42,-.42,-2.25),(.42,.42,.72),'iron',parent=cam)
        # Octagonal eccentric approximates an elliptical double-sided spreader.
        for i, (half_x,half_y) in enumerate(((1.19,1.35),(.99,1.88),(.62,2.35))):
            if i==0:
                self.box('spreader-centre',(-half_x,-half_y,-.58),(half_x,half_y,.58),'bronze',parent=cam)
            else:
                prior = (1.35,1.88)[i-1]
                for side in (-1,1):
                    y0,y1=sorted((side*prior,side*half_y))
                    self.box(f'spreader-end-{i}-{side}',(-half_x,y0,-.57),(half_x,y1,.57),'bronze',parent=cam)
        carried('trip-spindle-bush',(-.8,13.91,-12),(.8,15.49,-11.28),'bronze')
        carried('trip-bracket',(-4.3,12.8,-11.9),(-.6,14.2,-11.35),'iron')
        carried('trip-bracket-foot',(-4.5,12.8,-11.6),(-3.7,14.15,-8.1),'iron')
        self.box('trip-lever',(-.33,-.4,-2.4),(.33,3,-1.88),'iron',parent=cam)
        self.box('trip-grip',(-.56,2.7,-3.4),(.56,3.5,-1.87),'oak',parent=cam)
        # The iron shoe carries a dressed granite ballast stack between two long ties.
        for i,(width,bottom,top) in enumerate(((4.5,6,8),(6,8,10),(7.6,10,11.75),(8.4,13.6,17.2))):
            carried(f'ballast-layer-{i}',(-width,bottom,-2.05),(width,top,3.95),
                    'iron' if i==0 else 'granite')
        for side in (-1,1):
            x=side*5.6
            carried(f'ballast-tie-{side}',(x-.32,8.1,-2.45),(x+.32,17.9,-1.82),'bronze')
            carried(f'ballast-nut-{side}',(x-.55,17.2,-2.55),(x+.55,17.9,-1.5),'iron')
        carried('ram-cap',(-4.2,17.2,-1.8),(4.2,18.25,3.7),'bronze')
        # Fixed witness scale on the right gantry leg; travelling pointer is keyed to the ram.
        self.box('scale-board',(36.6,11.5,26.7),(40,33.6,28))
        for i in range(9):
            self.box(f'scale-tick-{i}',(36.65,12.25+i*LIFT/8,26.4),
                     (38.7 if i%2==0 else 37.85,12.65+i*LIFT/8,26.7),'bronze')
        carried('witness-arm',(10.7,12.22,2.05),(13.6,12.66,2.57),'bronze')

    def animate(self, clip, frames):
        anim=animate(self.shape, {'wind-under-load':'Winding at 40% drive, with a stall',
                                  'charge-travel':'Scrub one hour of charge',
                                  'wind-and-strike':'Wind, hold and strike', 'release':'Charged hold, trip and strike'}[clip], clip,frames[-1]+1,
                     version=1,on_activity_stopped='Stop',on_animation_end='Hold')
        # Keep the phase offset, remove whole turns before evaluating the short live clip.
        initial_charge = sample(clip,0)[0]
        gains = [(-.25)**i for i in range(4)] + [-1/REDUCTION]
        for f in frames:
            charge,lift,cam=sample(clip,f)
            for i,gain in enumerate(gains):
                origin = initial_charge * WIND_SECONDS * self.input_rate * gain
                angle = math.remainder(origin,math.tau) + (charge-initial_charge)*WIND_SECONDS*self.input_rate*gain
                name,axis=(f'shaft-{i}','X') if i<4 else ('lifting-screw','Y')
                anim.keyframe(f,self.shape.ref(name),**{'rotation'+axis:math.degrees(angle),
                                                       'rotShortestDistance'+axis:False})
            anim.keyframe(f,self.shape.ref('striker'),offsetY=lift)
            anim.keyframe(f,self.shape.ref('trip-cam'),rotationZ=cam)
            a=math.radians(cam)
            spread=max(w*math.cos(a)+h*math.sin(a) for w,h in ((1.19,1.35),(.99,1.88),(.62,2.35)))-1.19
            for side in (-1,1):
                anim.keyframe(f,self.shape.ref(f'half-nut-{side}'),offsetX=side*spread)
        self.shape.add_animation(anim.build())


def build_shape(*, review=False, skeleton=False):
    rig = Rig()
    rig.frame()
    if skeleton:
        return rig.shape
    rig.drive()
    rig.striker()
    if review:
        rig.animate('wind-under-load', [0, 120, 180, 240])
        rig.animate('charge-travel', list(range(0, 101, 10)))
        rig.animate('release', [0, 12, *range(13, 36), 50])
    else:
        rig.animate('wind-and-strike', list(range(301)))
    return rig.shape
