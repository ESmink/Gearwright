"""Accepted oak frame, paper and archive; shared machine primitives."""
from dataclasses import replace
from gearwright_graphics.model import Shape, Vec3

class Design:
    def __init__(self):
        self.shape = Shape('cartography-astra-register')
        self.contacts = {}
        self.wood = self.shape.texture('oak','game:block/wood/planks/oak1',size=(32,32))
        self.brass = self.shape.texture('brass','game:block/metal/plate/brass',size=(32,32))
        self.bronze = self.shape.texture('bronze','game:block/metal/sheet/tinbronze1',size=(32,32))
        self.temporal = self.shape.texture('temporal','game:item/resource/temporalgear',size=(32,32))
        self.paper = self.shape.texture('paper','game:item/lore/item-paper-blank',size=(32,32))

    def join(self,a,b,reason,limit=.5):
        self.contacts[tuple(sorted((a,b)))] = {'reason':reason,'maximumPenetrationUnits':limit}

    def box(self,name,lo,hi,material=None,**kw):
        return self.shape.box(name,lo,hi,texture=material or self.wood,**kw)

    def pivot(self,name,xyz,rotation=None,parent=None):
        ref=self.shape.pivot(name,xyz,parent=parent)
        if rotation is not None:
            self.shape.elements[-1]=replace(self.shape.elements[-1],rotation=Vec3.of(rotation))
        return ref

    def journal(self,name,x,y,z,inner=.24,outer=.55):
        for side,lo,hi in (
            ('left',(x-outer,y-outer,z-.25),(x-inner,y+outer,z+.25)),
            ('right',(x+inner,y-outer,z-.25),(x+outer,y+outer,z+.25)),
            ('bottom',(x-inner,y-outer,z-.25),(x+inner,y-inner,z+.25)),
            ('top',(x-inner,y+inner,z-.25),(x+inner,y+outer,z+.25)),
        ):
            self.box(f'{name}-{side}',lo,hi,self.bronze)
        self.box(f'{name}-stand',(x-.7,3.2 if z<3.4 else 3,z-.4),(x+.7,y-.55,z+.4))

    def temporal_wheel(self,parent):
        radius=2.2
        for i in range(8):
            n=f'temporal-rim-{i}'
            self.box(n,(-radius*.38,radius*.74,-2.5),(radius*.38,radius*.94,-2.05),
                     self.temporal,parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*45))
            self.join(n,f'temporal-rim-{(i+1)%8}','Adjacent segments of the single temporal wheel rim',.3)
        for i in range(12):
            n=f'temporal-tooth-{i}'
            self.box(n,(-.17,radius*.87,-2.46),(.17,radius*1.12,-2.09),
                     self.temporal,parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*30))
            for j in range(8):
                if abs((i*30-j*45+180)%360-180)<=30:
                    self.join(n,f'temporal-rim-{j}','Temporal tooth root cast into its adjacent rim segment',.3)
        self.box('temporal-hub',(-.5,-.5,-2.65),(.5,.5,-1.85),self.temporal,parent=parent)
        for i in range(4):
            n=f'temporal-spoke-{i}'
            self.box(n,(-.16,.45,-2.42),(.16,1.85,-2.13),self.temporal,
                     parent=parent,rotation_origin=(0,0,0),rotation=(0,0,i*90))
            self.join(n,'temporal-hub','Spoke tenon in the temporal hub',.08)
            self.join(n,f'temporal-rim-{i*2}','Spoke tenon in the temporal rim',.25)
        self.join('temporal-hub','input-axle','Keyed temporal input hub on its supported axle',.67)


def design():
    d=Design(); s=d.shape
    # Broad low underframe; members meet at faces instead of hiding intersections.
    for side,x in (('left',1.0),('right',28.6)):
        d.box(f'{side}-foot',(x-.4,0,.8),(x+2.8,1.1,15.2))
        for end,z,height in (('front',1.4,15.3),('rear',12.6,22)):
            d.box(f'{side}-{end}-leg',(x,1.1,z),(x+2.4,height,z+2))
        d.box(f'{side}-side-tie',(x,4,3.4),(x+2.4,5.2,12.6))
    d.box('engine-bed',(3.4,2,3.4),(28.6,3,12.6))
    d.box('lower-front-stretcher',(3.4,2,1.4),(28.6,3.2,3.4))
    d.box('lower-rear-stretcher',(3.4,2,12.6),(28.6,3.2,14.6))
    d.box('front-apron',(3.4,14.6,1.4),(28.6,15.3,3.4))
    d.box('rear-apron',(3.4,20.6,12.6),(28.6,22,14.6))
    # Frame fittings are thin face-mounted wear/fastening strips.
    for side,x in (('left',1),('right',28.6)):
        for end,z in (('front',1.3),('rear',14.6)):
            d.box(f'{side}-{end}-strap',(x,12,z),(x+2.4,12.55,z+.1),d.brass)
    # Preserve the existing live-map contract exactly, without rails across it.
    desk=d.pivot('drafting-plane',(16,16.4,1.5),(55,0,0))
    d.box('drafting-board',(-15.1,-.3,-.1),(15.1,14.1,1),parent=desk)
    d.box('chart-parchment',(-11.9,1,-.23),(11.9,12.9,-.11),d.paper,
          uv=(6,5,24,27),parent=desk)
    d.box('pencil-ledge',(-12.8,-.55,-1.1),(12.8,.15,-.1),parent=desk)
    for side,x in (('left',-14),('right',12.5)):
        d.box(f'{side}-board-edge',(x,.25,-.35),(x+1.5,13.6,-.1),parent=desk)
    # Front saddles carry the board, with exact named construction intersections.
    for side,x in (('left',2.2),('right',28.8)):
        d.box(f'{side}-board-saddle',(x,15.3,2),(x+1,15.7,3))
        d.join(f'{side}-board-saddle','drafting-board','Inclined board seated in a shallow saddle notch',.45)
        d.box(f'{side}-rear-board-saddle',(x,22,12.6),(x+1,23.1,13.2))
        d.join(f'{side}-rear-board-saddle','drafting-board','Rear support fills the leg-to-board gap with a shallow seated notch',.25)
    # Small separate archive drawer fills the right underframe, without a false drive.
    d.box('archive-floor',(21,5,6),(27.3,5.5,12))
    d.box('archive-back',(21,5.5,11.5),(27.3,11.8,12))
    d.box('archive-left',(21,5.5,6),(21.5,11.8,11.5))
    d.box('archive-right',(26.8,5.5,6),(27.3,11.8,11.5))
    for i in range(4):
        d.box(f'archive-divider-{i}',(21.5,6.5+i*1.25,6),(26.8,6.7+i*1.25,11.5))
        d.box(f'archive-ledger-{i}',(22,6.7+i*1.25,6.4),(26.3,7.05+i*1.25,10.8),d.paper,uv=(6,5,24,27))
    for side,x in (('left',21),('right',26.8)):
        d.box(f'archive-{side}-leg',(x,3,6),(x+.5,5,12))
    return d
