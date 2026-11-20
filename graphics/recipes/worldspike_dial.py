"""Paint the selector at operating size using the installed specimen textures."""
import math
from PIL import Image, ImageDraw, ImageFont, ImageOps


from pathlib import Path
import argparse
from graphics.models.parts.worldspike_instrument import GROUPS, STOPS, TEXTURES, layout


def paint(destination, textures, selected, preview=False):
    targets = STOPS
    slots = list(layout(len(targets)))
    width, height = 1016, 586
    cx, cy, radius = width/2, 452, 372
    im = Image.new("RGBA",(width,height),"#242928" if preview else (0,0,0,0))
    draw = ImageDraw.Draw(im)
    def point(a,r):
        return cx + math.cos(a)*r, cy - math.sin(a)*r
    def arc_box(r):
        return (cx-r,cy-r,cx+r,cy+r)
    def metal_region(mask, tex, low, high):
        grain = ImageOps.colorize(textures[tex].convert("L"),low,high).resize((144,144),Image.Resampling.NEAREST)
        field = Image.new("RGB",im.size)
        for y in range(0,height,grain.height):
            for x in range(0,width,grain.width):
                field.paste(grain,(x,y))
        im.paste(field,(0,0),mask)
    def half(r, tex, low, high):
        mask = Image.new("L",im.size)
        ImageDraw.Draw(mask).pieslice(arc_box(r),180,360,fill=255)
        metal_region(mask,tex,low,high)
    half(radius+12,"oak","#211812","#7f5739")
    half(radius+6,"brass","#706047","#d1a969")
    half(radius-1,"iron","#222724","#4a5146")
    for r, line, thickness in ((radius+9,"#a67e50",2),(radius+5,"#392c22",2),
            (radius+2,"#e2c893",2),(radius-5,"#7b765d",1),(radius*.42,"#ab8e5e",2),
            (radius*.42-4,"#242926",2),(radius*.42-8,"#707767",1)):
        draw.arc(arc_box(r),180,360,fill=line,width=thickness)
    def specimen(name,x,y,size):
        def points(coords):
            return [(x+u*size,y+v*size) for u,v in coords]
        if name in GROUPS:
            box=(round(x-size),round(y-size),round(x+size),round(y+size))
            samples=GROUPS[name]
            draw.ellipse((box[0]-4,box[1]-4,box[2]+4,box[3]+4),fill="#332e24",outline="#a08964",width=2)
            for index,rock in enumerate(samples):
                start,end= -90+360*index/len(samples), -90+360*(index+1)/len(samples)
                mask=Image.new("L",im.size)
                ImageDraw.Draw(mask).pieslice(box,start,end,fill=255)
                sample=textures[rock].resize((box[2]-box[0]+1,box[3]-box[1]+1),Image.Resampling.NEAREST)
                im.paste(sample,box[:2],mask.crop((box[0],box[1],box[2]+1,box[3]+1)))
                angle=math.radians(start)
                draw.line((x,y,x+size*math.cos(angle),y+size*math.sin(angle)),fill="#82745b",width=1)
            draw.ellipse((x-2,y-2,x+2,y+2),fill="#d2b279")
        elif name=="merchants":
            for dx in (-.43,.40):
                draw.ellipse((x+(dx-.16)*size,y+.12*size,x+(dx+.16)*size,y+.47*size),fill="#332d25",outline="#dcc698",width=2)
            draw.polygon(points([(-.77,-.15),(-.50,-.62),(.49,-.62),(.75,-.14)]),fill="#c2a47b",outline="#4e433b")
            draw.polygon(points([(-.62,-.13),(.62,-.13),(.50,.20),(-.55,.20)]),fill="#af7543",outline="#483c33")
            draw.line(points([(-.13,-.58),(-.23,-.17)]),fill="#725745",width=2)
        elif name=="clay":
            for dx,dy,body,light in ((-.32,.16,"#ad6348","#cf9370"),(.32,.16,"#697c89","#9baab1"),
                                     (.04,-.17,"#c3a78a","#e1c6a8")):
                draw.polygon(points([(dx-.33,dy-.09),(dx-.12,dy-.29),(dx+.18,dy-.22),
                                     (dx+.33,dy+.04),(dx+.18,dy+.23),(dx-.24,dy+.21)]),
                             fill=body,outline="#463e35")
                draw.line(points([(dx-.22,dy-.06),(dx-.10,dy-.18),(dx+.11,dy-.15)]),fill=light,width=3)
        elif name=="ruins":
            for x0,x1,top in ((-.63,-.26,-.52),(.24,.60,-.34)):
                draw.polygon(points([(x0,.48),(x1,.48),(x1,top),(x0,top+.08)]),fill="#9baba6",outline="#404644")
            draw.polygon(points([(-.67,-.49),(-.40,-.65),(.46,-.47),(.60,-.31),(-.62,-.31)]),fill="#c6c8af")
            draw.line(points([(-.58,.05),(-.30,.03)]),fill="#515456",width=2)
    for i,(name,(a,fraction,count)) in enumerate(zip(targets,slots)):
        span=math.pi/count
        inner=.38*radius
        outer=.979*radius
        if i==selected:
            poly=[point(a+span*j/16,outer) for j in range(-8,9)]+[point(a+span*j/16,inner) for j in range(8,-9,-1)]
            draw.polygon(poly,fill="#5b5844")
        for edge in (a-span/2,a+span/2):
            draw.line((point(edge,inner),point(edge,outer)),fill="#a18e68",width=2)
        x,y=point(a,fraction*radius)
        size=37 if name in GROUPS else 44
        specimen(name,x,y,size)
        for d in (-.3,0,.3):
            end=outer-4
            draw.line((point(a+d*span,end-(9 if d==0 else 4)),point(a+d*span,end)), fill="#d2c69f",width=1)
    draw.rounded_rectangle((cx-radius-11,cy-1,cx+radius+11,cy+39),6,fill="#61442f",outline="#a18459",width=2)
    draw.line((cx-radius-6,cy+5,cx+radius+5,cy+5),fill="#d1aa74",width=2)
    for sx in (cx-radius+9,cx+radius-9):
        draw.ellipse((sx-4,cy+15,sx+4,cy+23),fill="#d0b27b",outline="#322b24")
        draw.line((sx-2,cy+20,sx+2,cy+17),fill="#51473b",width=1)
    # Sight has a clear hole over the sample, and a leather grip beyond the detent.
    a, fraction, count = slots[selected]
    sight_r = fraction*radius
    sx,sy=point(a,sight_r)
    def bar(r0,r1,w,color):
        draw.line((point(a,r0),point(a,r1)),fill=color,width=w)
    for r0,r1 in ((0,sight_r-42),(sight_r+42,radius+31)):
        bar(r0,r1,16,"#262a28"); bar(r0,r1,12,"#888e82"); bar(r0,r1,5,"#b0b6a6")
    for r,col,w in ((46,"#242824",6),(45,"#d0b67c",4),(41,"#695d46",3)):
        draw.ellipse((sx-r,sy-r,sx+r,sy+r),outline=col,width=w)
    def grip(r0,r1,half,color):
        pts=[]
        for r,h in ((r0,-half),(r1,-half*.78),(r1,half*.78),(r0,half)):
            x,y=point(a,r)
            pts.append((x+h*math.sin(a),y+h*math.cos(a)))
        draw.polygon(pts,fill=color)
    grip(radius+20,radius+29,11,"#e0c087")
    grip(radius+29,radius+73,12,"#873329")
    for r in range(33,71,7):
        grip(radius+r,radius+r+2,10,"#a34c39")
    for r,col in ((20,"#312a21"),(17,"#c6a46c"),(12,"#675b46"),(7,"#bdac8b")):
        draw.ellipse((cx-r,cy-r,cx+r,cy+r),fill=col)
    font=ImageFont.load_default(size=18)
    small=ImageFont.load_default(size=15)
    # Recessed operator readout and trip on the toe of the instrument.
    draw.rounded_rectangle((cx-radius+14,cy+43,cx+radius-14,cy+105),9,fill="#302d25",outline="#896e47",width=2)
    draw.rounded_rectangle((cx+radius-160,cy+56,cx+radius-35,cy+93),5,fill="#554a36",outline="#978162",width=2)
    if preview:
        draw.text((cx-radius+38,cy+54),targets[selected].capitalize()+" stones",fill="#e4ddca",font=font)
        draw.text((cx-radius+38,cy+81),"Ram winding",fill="#adae9e",font=small)
        for i in range(17):
            dx=cx-76+i*10
            draw.rounded_rectangle((dx,cy+71,dx+5,cy+81),1,fill="#b39a62" if i<9 else "#504d40")
        draw.text((cx+112,cy+65),"54%",fill="#d3c7a5",font=font)
        draw.text((cx+radius-98,cy+74),"Release",fill="#b6ad93",font=font,anchor="mm")
    im.save(destination)


def materials(game):
    sources = dict(TEXTURES, brass="block/metal/sheet-plain/brass3", iron="block/metal/sheet-plain/iron2",
                   oak="block/wood/debarked/oak")
    result = {}
    for name, path in sources.items():
        with Image.open(game / "assets/survival/textures" / (path+".png")) as image:
            result[name] = image.convert("RGB")
    return result


def build(root, game):
    dest = root/"assets/gearwright/textures/gui/worldspike"
    dest.mkdir(parents=True, exist_ok=True)
    textures = materials(game)
    for i, code in enumerate(STOPS):
        paint(dest/(code+".png"), textures, i)


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vintage-story",type=Path,required=True)
    args=parser.parse_args()
    build(Path.cwd(), args.vintage_story)
