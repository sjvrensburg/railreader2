#!/usr/bin/env python3
"""Smooth wheel zoom for demo takes: COUNT wheel notches over about MS milliseconds via XTest.

    xwheel.py up|down COUNT MS

xdotool can't do this: every chained `click` costs ~100 ms, which is slower than RailReader2's
180 ms zoom tween can bridge, so the zoom pulses. Here each notch is two XTest button events from
one process, spaced ~70 ms apart mid-zoom (so each notch restarts Core's ease-out before it slows and
the tweens chain into one motion) and wider at both ends (so the zoom eases in and settles).
"""
import ctypes
import math
import sys
import time

direction, count, total_ms = sys.argv[1], int(sys.argv[2]), float(sys.argv[3])
button = 4 if direction == "up" else 5

x11 = ctypes.CDLL("libX11.so.6")
xtst = ctypes.CDLL("libXtst.so.6")
x11.XOpenDisplay.restype = ctypes.c_void_p
x11.XOpenDisplay.argtypes = [ctypes.c_char_p]
x11.XFlush.argtypes = [ctypes.c_void_p]
x11.XCloseDisplay.argtypes = [ctypes.c_void_p]
xtst.XTestFakeButtonEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]

dpy = x11.XOpenDisplay(None)
if not dpy:
    sys.exit("xwheel: cannot open display")

# Relative gaps between notches: wide, narrow, wide (an ease-in-out in notch rate).
gaps = [1.0 + 0.6 * (1 - math.sin(math.pi * i / max(count - 2, 1))) ** 2 for i in range(count - 1)]
scale = total_ms / 1000 / sum(gaps) if gaps else 0

next_t = time.monotonic()
for i in range(count):
    xtst.XTestFakeButtonEvent(dpy, button, 1, 0)
    xtst.XTestFakeButtonEvent(dpy, button, 0, 0)
    x11.XFlush(dpy)
    if i < count - 1:
        next_t += gaps[i] * scale
        time.sleep(max(0.0, next_t - time.monotonic()))
x11.XCloseDisplay(dpy)
