"""Approved C skeleton, in the original review coordinates."""
import math

from gearwright_graphics.model import Shape


def raw_skeleton():
    shape = Shape('c-worldspike-skeleton')
    shape.texture('oak', 'game:block/wood/debarked/oak')
    shape.texture('iron', 'game:block/metal/sheet-plain/iron2')
    shape.texture('bronze', 'game:block/metal/sheet/tinbronze1')
    shape.texture('temporal', 'game:item/resource/temporalgear')

    def box(name, a, b, material='oak', **kwargs):
        return shape.box(name, a, b, texture='#' + material, **kwargs)

    def beam(name, a, b, width):
        dx, dy, dz = (b[i] - a[i] for i in range(3))
        length = math.sqrt(dx*dx + dy*dy + dz*dz)
        rx = math.degrees(math.atan2(dz, math.sqrt(dx*dx + dy*dy)))
        rz = -math.degrees(math.atan2(dx, dy))
        box(name, (a[0]-width/2, a[1], a[2]-width/2),
            (a[0]+width/2, a[1]+length, a[2]+width/2),
            rotation_origin=a, rotation=(rx, 0, rz))

    for side, x in (('left', 2), ('right', 40)):
        box(side+'-skid', (x,0,1), (x+6,3,47))
        for z in (4, 40):
            box(f'{side}-foot-band-{z}', (x-.2,2.6,z), (x+6.2,3.5,z+3), 'iron')
    for z in (5, 40):
        box('base-tie-'+str(z), (8,1,z+.12), (40,4,z+2.88))
    for x in (6, 38):
        beam('raked-buttress-'+str(x), (x+2,4,7), (x+2,43,34), 4.5)
        box('rear-upright-'+str(x), (x,3,35), (x+4,45,40))
        box('crown-joint-'+str(x), (x-1,40,32), (x+5,46,41), 'iron')
        box('side-tie-'+str(x), (x+.28,10,8), (x+3.72,13,35))
    box('thrust-crown', (10,41,30), (38,47,39))
    box('rear-lower-tie', (10,15,34), (38,19,39))
    for x in (17, 29):
        box('plate-guide-'+str(x), (x,5,25), (x+2,41,27), 'iron')
        beam('lower-guide-anchor-'+str(x), (x+1,8.86,26), (8 if x == 17 else 40,8.86,36), 2)
    for y in (7, 28):
        box('plunger-guide-front-'+str(y), (18,y,18), (30,y+3,21), 'bronze')
        for x in (18, 28):
            box(f'plunger-guide-side-{y}-{x}', (x,y,21), (x+2,y+3,26.88), 'bronze')
    box('ground-shoe', (18,0,18), (30,4,30), 'iron')
    box('control-post', (5,3,3), (7,19,5))
    box('results-board', (3,16,2), (15,23,3))
    for n in range(3):
        box(f'result-stone-tab-{n}', (4+n*3,18,1.75), (6+n*3,21,2), 'bronze')
    box('release-guard', (16,16,3), (16.48,23,5), 'iron')
    box('release-guard-outside', (17.52,16,3), (18,23,5), 'iron')
    box('release-guard-cap', (16.48,22.45,3.05), (17.52,23,4.95), 'iron')
    box('control-crossbar', (7,16,3.1), (16,18,4.9))
    beam('control-brace', (6,9,4), (17,17,4), 1.4)
    box('release-handle', (16.7,18,2), (17.3,21,3))
    box('winding-witness', (3,23,3), (4,30,4), 'bronze')
    box('witness-mount', (2.94,22,2.99), (7,24,4.12), 'iron')
    box('witness-pointer', (2,24,2.62), (5,25,2.98), 'iron')
    return shape
