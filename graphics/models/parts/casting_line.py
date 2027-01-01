"""Approved tap B, fire bed and short pouring lip."""


def fire(part):
    part.box("bank",(3.91,3.83,2.1),(11.41,4.41,5.22),"ember",glow=190)
    flames=[]
    for i in range(7):
        x=4.46+i*1.04
        flame=part.joint(f"flame-{i}",(x,4.26,2.41+.30*(i%2)))
        flame.box("base",(-.5,-1.5,-.21),(.51,.89,.68),"hot",glow=215)
        flame.box("tip",(-.31,.89,-.15),(.23,1.84,.43),"hot",glow=255)
        flames.append(flame)
        part.box(f"coal-{i}",(x-.45,3.99,1.6),(x+.42,4.26+.54*(i%3)/2,2.33),"coal")
    return flames


def valve(root):
    root.box("spout-seat",(15.13,5.30,5.60),(15.92,9.24,10.40),"iron")
    root.box("trough",(15.88,6.12,5.92),(18.86,6.55,10.08),"lining")
    for z in (5.92,9.54):
        root.box(f"rail-{z}",(15.91,6.55,z),(18.86,7.36,z+.54),"refractory")
    root.box("mouth",(15.89,6.55,6.60),(15.96,7.9,9.4),"coal")
    root.box("shaft",(12.90,9.63,.02),(13.57,10.30,8.35),"steel")
    root.box("transom",(13.05,9.64,5.7),(16.43,10.43,10.3),"iron")
    for z in (5.89,9.57):
        root.box(f"guide-{z}",(15.93,7.36,z),(16.61,9.64,z+.48),"steel")
    gate=root.joint("stopper",(16.19,6.58,8))
    gate.box("blade",(-.18,0,-1.57),(.24,1.63,1.57),"steel")
    gate.box("rod",(-.13,1.63,-.31),(.16,4.20,.31),"iron")
    gate.box("knob",(-.29,4.20,-.61),(.30,4.67,.61),"bronze")
    drive=root.joint("handle",(13.25,9.96,-.24))
    drive.box("arm",(-.30,-.46,-.19),(.30,4.83,.24),"steel")
    drive.box("grip",(-.47,3.51,-.36),(.47,5.25,.42),"bronze")
    drive.box("bolt",(-.54,-.54,-.29),(.54,.54,.34),"iron")
    return drive,gate


def bridge(arm):
    length=5.8
    slope=arm.joint("lip",(0,5.54,-8),(-9,0,0))
    slope.box("floor",(-1.72,-.54,-length),(1.72,0,0),"lining")
    for s in (-1,1):
        x=1.49*s
        slope.box(f"edge-{s}",(x-.23,0,-length),(x+.23,.68,0),"refractory")
    for i,z in enumerate((-1.15,-length+.55)):
        slope.box(f"strap-{i}",(-1.86,-.76,z-.24),(1.86,-.54,z+.24),"iron")
        for s in (-1,1):
            x=1.80*s
            slope.box(f"tab-{s}-{i}",(x-.09,-.54,z-.24),(x+.09,.38,z+.24),"iron")
    return slope,length
