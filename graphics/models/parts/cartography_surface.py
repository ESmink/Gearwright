from math import cos, radians, sin

TILT = radians(55)
SURFACE = {
    'version': 1,
    'facing': 'north; front is local z-negative; footprint [0,32]x[0,32]x[0,16]',
    'originUnits': [4.1, 16.4 + cos(TILT) + .235 * sin(TILT), 1.5 + sin(TILT) - .235 * cos(TILT)],
    'uUnit': [1, 0, 0], 'vUnit': [0, cos(TILT), sin(TILT)],
    'outwardNormal': [0, sin(TILT), -cos(TILT)],
    'widthUnits': 23.8, 'heightUnits': 11.9,
    'textureSize': [256, 128],
    'uvConvention': 'origin is low-X/lower-V; operator screen-right is -U from the opposite corner; texture v=0 is top edge',
    'backingElement': 'chart-parchment',
    'quadSeparationUnits': .005,
}
