"""Shared HUD surface color and rounded outlines."""
import math

HUD_BACKGROUND = '#121a23'


def rounded_points(x1, y1, x2, y2, radius):
    radius = min(radius, (x2-x1)/2, (y2-y1)/2)
    points = []
    for x, y, start in [(x1+radius, y1+radius, 180), (x2-radius, y1+radius, 270),
                        (x2-radius, y2-radius, 0), (x1+radius, y2-radius, 90)]:
        for step in range(7):
            angle = math.radians(start+step*15)
            points.extend((x+radius*math.cos(angle), y+radius*math.sin(angle)))
    return points
