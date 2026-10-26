"""Approved A linkage dimensions; the native leather stays within full opening."""
import math
from functools import lru_cache
from graphics.review.large_bellows import circle_joint, rocker_state, HINGE

TOP_ROCKER = (16.8, 30)
TOP_OUTPUT = 3.3
LOWER_OUTPUT = 3.8
LOWER_ANCHOR = (18, -2.3)


def rotate(vector, degrees):
    angle = math.radians(degrees)
    return (vector[0] * math.cos(angle) - vector[1] * math.sin(angle),
            vector[0] * math.sin(angle) + vector[1] * math.cos(angle))


def upper_pin(fill):
    vectors = (rotate((0, .4), 1.5 * fill), rotate((0, .6), 9.5 * fill),
               rotate((14.8095, 2.5), 11.5 * fill))
    return tuple((4, 10.8)[i] + sum(v[i] for v in vectors) for i in range(2))


def top_drive(phase):
    angle = math.radians(phase)
    journal = (24 + 3 * math.sin(angle), 24 + 3 * math.cos(angle))
    pin, rotation = circle_joint(TOP_ROCKER, (7.2, 0), journal, 7)
    output = tuple(TOP_ROCKER[i] + TOP_OUTPUT / 7.2 * (pin[i] - TOP_ROCKER[i]) for i in range(2))
    return journal, pin, output, rotation


@lru_cache(maxsize=1)
def lift_length():
    ranges = [sorted(math.dist(top_drive(p)[2], upper_pin(f)) for f in (0, 1)) for p in range(360)]
    low, high = max(r[0] for r in ranges), min(r[1] for r in ranges)
    if low >= high:
        raise ValueError('Upper link cannot close inside the native leather opening')
    return (low + high) / 2


def top_state(phase):
    journal, pin, output, rotation = top_drive(phase)
    low, high = 0., 1.
    for _ in range(45):
        middle = (low + high) / 2
        if math.dist(output, upper_pin(middle)) > lift_length():
            low = middle
        else:
            high = middle
    fill = (low + high) / 2
    return journal, pin, output, upper_pin(fill), rotation, fill


def lower_angle(fill):
    return -12 + 10.5 * fill


def lower_output(phase):
    old_output = rocker_state(phase)[2]
    return tuple((16.8, -2)[i] + (old_output[i] - (16.8, -2)[i]) * LOWER_OUTPUT / 4.32 for i in range(2))


@lru_cache(maxsize=1)
def lower_link_length():
    ranges = []
    for phase in range(360):
        endpoints = [tuple(HINGE[i] + rotate(LOWER_ANCHOR, angle)[i] for i in range(2))
                     for angle in (-12, -1.5)]
        ranges.append(sorted(math.dist(lower_output(phase), point) for point in endpoints))
    low, high = max(r[0] for r in ranges), min(r[1] for r in ranges)
    if low >= high:
        raise ValueError('Lower draw link cannot close within the existing leather travel')
    return (low + high) / 2


def bottom_state(phase):
    journal, pin, _, _, angle, _ = rocker_state(phase)
    output = lower_output(phase)
    plate, bottom_angle = circle_joint(HINGE, LOWER_ANCHOR, output, lower_link_length())
    return journal, pin, output, plate, angle, bottom_angle


if __name__ == '__main__':
    print('TopLinkLength:', repr(lift_length()), 'BottomLinkLength:', repr(lower_link_length()))
    # Retain the released air amounts per turn despite changed visible travel.
    old_scale = .2 / (math.sin(math.radians(11.816307918486983)) - math.sin(math.radians(4.005752574621118)))
    old_top_air = old_scale * (math.sin(math.radians(11.5 * .930048264348315)) -
                               math.sin(math.radians(11.5 * .06413438145979455)))
    for top in (False, True):
        values = [(top_state if top else bottom_state)(p)[-1] for p in range(360)]
        volumes = [math.sin(math.radians(11.5 * v)) if top else -math.sin(math.radians(v)) for v in values]
        print('top' if top else 'bottom', 'range:', min(values), max(values),
              'air scale:', repr((old_top_air if top else .2) / (max(volumes) - min(volumes))))
