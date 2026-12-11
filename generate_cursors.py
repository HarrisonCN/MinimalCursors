#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Minimalist Windows Cursor Suite Generator (v4 - Full 17-Role All-Animated Fluid Edition)
Every single cursor (all 17 roles) is a lively .ani animated cursor featuring:
- Internal sloshing two-tone liquid wave inside the cursor silhouette
- Distinct geometric motion per role:
  * Normal: gentlejelly breathing + rippling concave waterdrop tail + internal liquid wave
  * Working & Busy: hourglass with draining top sand, pouring center stream, rising bottom wave & 180-deg flip
  * Help / Unavailable / Pin / Person: floating/bouncing badge + animated inner icon (?, x, pin, avatar)
  * Link Hand: tapping index finger + flowing palm wave
  * Handwriting Pen: active writing nib pivot + flowing ink band
  * Resize (4 directions): rhythmic outward/inward arrowhead expansion & contraction
  * Move (SizeAll): 4-way synchronized expansion + pulsing 2x2 center grid
  * Alternate UpArrow: vertical bounce + upward liquid surge
  * Precision Crosshair: radar-lock breathing center ring + sliding ticks
  * Text I-Beam: subtle vertical breathing + flowing stem wave
"""

import base64
import math
import os
import struct
import zlib
from typing import Callable, List, Tuple

# ============================================================================
# 1. Mathematical & Signed Distance Field (SDF) Primitives
# ============================================================================

def clamp(x: float, lo: float = 0.0, hi: float = 1.0) -> float:
    return lo if x < lo else (hi if x > hi else x)

def mix(a: float, b: float, t: float) -> float:
    return a + (b - a) * t

def ease_in_out_cubic(t: float) -> float:
    t = clamp(t, 0.0, 1.0)
    return 4.0 * t * t * t if t < 0.5 else 1.0 - ((-2.0 * t + 2.0) ** 3) * 0.5

def smin(a: float, b: float, k: float = 1.0) -> float:
    if k <= 0.0:
        return a if a < b else b
    h = max(k - abs(a - b), 0.0) / k
    return (a if a < b else b) - h * h * k * 0.25

def smax(a: float, b: float, k: float = 1.0) -> float:
    return -smin(-a, -b, k)

def rotate_pt(px: float, py: float, cx: float, cy: float, angle_rad: float) -> Tuple[float, float]:
    dx, dy = px - cx, py - cy
    c, s = math.cos(angle_rad), math.sin(angle_rad)
    return cx + dx * c - dy * s, cy + dx * s + dy * c

def sd_circle(px: float, py: float, cx: float, cy: float, r: float) -> float:
    return math.hypot(px - cx, py - cy) - r

def sd_capsule(px: float, py: float, ax: float, ay: float, bx: float, by: float, r: float) -> float:
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    denom = bax * bax + bay * bay
    if denom == 0.0:
        return math.hypot(pax, pay) - r
    h = clamp((pax * bax + pay * bay) / denom, 0.0, 1.0)
    return math.hypot(pax - bax * h, pay - bay * h) - r

def sd_uneven_capsule(
    px: float, py: float,
    ax: float, ay: float,
    bx: float, by: float,
    ra: float, rb: float
) -> float:
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    h = math.hypot(bax, bay)
    if h < 1e-6:
        return math.hypot(pax, pay) - max(ra, rb)
    ux, uy = bax / h, bay / h
    qx = abs(-pax * uy + pay * ux)
    qy = pax * ux + pay * uy
    b = (ra - rb) / h
    a = math.sqrt(max(1.0 - b * b, 1e-6))
    k = -qx * b + qy * a
    if k < 0.0:
        return math.hypot(qx, qy) - ra
    if k > a * h:
        return math.hypot(qx, qy - h) - rb
    return qx * a + qy * b - ra

def sd_rounded_box(px: float, py: float, cx: float, cy: float, bw: float, bh: float, r: float) -> float:
    qx = abs(px - cx) - bw + r
    qy = abs(py - cy) - bh + r
    return math.hypot(max(qx, 0.0), max(qy, 0.0)) + min(max(qx, qy), 0.0) - r

def sd_polygon(px: float, py: float, verts: List[Tuple[float, float]]) -> float:
    n = len(verts)
    d = (px - verts[0][0]) ** 2 + (py - verts[0][1]) ** 2
    s = 1.0
    j = n - 1
    for i in range(n):
        vix, viy = verts[i]
        vjx, vjy = verts[j]
        ex, ey = vjx - vix, vjy - viy
        wx, wy = px - vix, py - viy
        ee = ex * ex + ey * ey
        t = clamp((wx * ex + wy * ey) / ee, 0.0, 1.0) if ee > 0.0 else 0.0
        bx, by = wx - ex * t, wy - ey * t
        b2 = bx * bx + by * by
        if b2 < d:
            d = b2
        c1 = py >= viy
        c2 = py < vjy
        c3 = ex * wy > ey * wx
        if (c1 and c2 and c3) or (not c1 and not c2 and not c3):
            s = -s
        j = i
    return s * math.sqrt(d)

def sd_arc(px: float, py: float, cx: float, cy: float, radius: float,
           start_angle: float, sweep_angle: float, thickness: float) -> float:
    mid_angle = start_angle + sweep_angle * 0.5
    half_span = abs(sweep_angle) * 0.5
    dx, dy = px - cx, py - cy
    c, s = math.cos(mid_angle), math.sin(mid_angle)
    lx = dx * c + dy * s
    ly = abs(-dx * s + dy * c)
    sc_x = math.cos(half_span)
    sc_y = math.sin(half_span)
    if sc_y * lx < sc_x * ly:
        dist = math.hypot(lx - radius * sc_x, ly - radius * sc_y)
    else:
        dist = abs(math.hypot(lx, ly) - radius)
    return dist - thickness


# ============================================================================
# 2. All-Animated Multi-Layer Shape Evaluators (32x32 Canvas)
# ============================================================================
# LayerSample: (d_fg, d_fg_detail, d_bg, d_bg_liquid, d_bg_glyph, phase)

LayerSample = Tuple[float, float, float, float, float, float]
INF = 999.0


def _compact_pointer(
    x: float, y: float, ox: float = 0.0, oy: float = 0.0, scale: float = 1.0, phase: float = 0.0
) -> float:
    """
    Jepri Concept 3 compact rounded play-triangle pointer with organic breathing
    and rippling concave waterdrop tail.
    """
    tx, ty = 6.0 + ox, 6.0 + oy
    # Subtle breathing stretch while keeping the apex (tx, ty) 100% locked!
    breathe_x = scale * (1.0 + 0.035 * math.sin(phase * 2.0 * math.pi))
    breathe_y = scale * (1.0 - 0.028 * math.sin(phase * 2.0 * math.pi))
    lx = (x - tx) / breathe_x + 6.0
    ly = (y - ty) / breathe_y + 6.0

    verts = [
        (6.8, 7.0),    # Top-left apex (hotspot locked)
        (6.8, 20.6),   # Bottom-left corner
        (17.8, 14.2),  # Right wing corner
    ]
    d_tri = sd_polygon(lx, ly, verts) - 1.65
    # Rippling concave indent along bottom-right edge
    cut_cx = 15.3 + 0.35 * math.cos(phase * 2.0 * math.pi)
    cut_cy = 23.3 + 0.35 * math.sin(phase * 2.0 * math.pi)
    d_cut = sd_circle(lx, ly, cut_cx, cut_cy, 6.0)
    d = smax(d_tri, -d_cut, 1.2)
    return d * scale


def _cute_hand(
    x: float, y: float, ox: float = 0.0, oy: float = 0.0, scale: float = 1.0, phase: float = 0.0
) -> float:
    """
    Jepri Concept 3 cute mitten-hand cursor with lively tapping index finger
    and gentle thumb/palm breathing.
    """
    cx, cy = 15.0 + ox, 15.0 + oy
    lx = (x - cx) / scale + 15.0
    ly = (y - cy) / scale + 15.0

    # Index finger taps up and down!
    tap_y = 1.25 * math.sin(phase * 2.0 * math.pi)
    thumb_rot = 0.08 * math.sin(phase * 2.0 * math.pi)

    d_index = sd_capsule(lx, ly, 11.2, 7.2 + tap_y, 11.2, 17.5, 2.32)
    tx, ty = rotate_pt(lx, ly, 11.5, 19.8, thumb_rot)
    d_thumb = sd_capsule(tx, ty, 7.5, 15.5, 11.5, 19.8, 2.18)
    d_mid = sd_capsule(lx, ly, 14.4, 12.2, 14.4, 19.5, 2.32)
    d_ring = sd_capsule(lx, ly, 17.3, 13.2, 17.1, 19.8, 2.32)
    d_palm = sd_rounded_box(lx, ly, 14.4, 17.9, 5.10, 4.65, 3.50)

    d = min(d_index, min(d_mid, d_ring))
    d = smin(d, d_palm, 1.1)
    d = smin(d, d_thumb, 0.65)
    return d * scale


def _hourglass_sdf(
    x: float, y: float, cx: float, cy: float, scale: float, phase: float
) -> Tuple[float, float, float]:
    """
    Rounded minimalist Hourglass with high-visibility flowing sand/liquid,
    falling center droplet stream, sloshing bottom wave, and snappy 180-deg flip.
    """
    flow_end = 0.72
    if phase < flow_end:
        flow_t = phase / flow_end
        # Gentle rocking tilt while sand pours
        rot_angle = 0.06 * math.sin(flow_t * math.pi * 2.0)
    else:
        flow_t = 1.0
        flip_t = (phase - flow_end) / (1.0 - flow_end)
        rot_angle = ease_in_out_cubic(flip_t) * math.pi

    rx, ry = rotate_pt(x, y, cx, cy, rot_angle)
    lx = (rx - cx) / scale
    ly = (ry - cy) / scale

    # Outer glass bulbs
    d_top_bulb = sd_uneven_capsule(lx, ly, 0.0, 0.0, 0.0, -6.0, 2.15, 5.05)
    d_bot_bulb = sd_uneven_capsule(lx, ly, 0.0, 0.0, 0.0, 6.0, 2.15, 5.05)
    d_bulbs = smin(d_top_bulb, d_bot_bulb, 0.5)
    d_clip = abs(ly) - 7.8
    d_glass = smax(d_bulbs, d_clip, 0.8)

    d_top_cap = sd_capsule(lx, ly, -4.6, -7.7, 4.6, -7.7, 1.62)
    d_bot_cap = sd_capsule(lx, ly, -4.6, 7.7, 4.6, 7.7, 1.62)
    d_body = min(d_glass, min(d_top_cap, d_bot_cap))

    # Interior cavity for liquid sand: extends full width of bulbs so bg_fill_cov clips it
    # seamlessly right against the inner edge of the glass stroke with zero uncovered gap!
    d_cavity = max(d_bulbs, abs(ly) - 6.75)

    wave1 = 0.55 * math.sin(lx * 0.85 + phase * math.pi * 6.0)
    wave2 = 0.55 * math.cos(lx * 0.85 - phase * math.pi * 6.0)

    # Top bulb drains from y=-6.7 (full) down to y=-0.3 (empty)
    top_level = mix(-6.7, -0.3, flow_t) + wave1 * (1.0 - flow_t)
    d_top_sand = max(d_cavity, max(top_level - ly, ly - 0.1))

    # Bottom bulb fills from y=6.8 (empty) up to y=0.8 (full)
    bot_level = mix(6.8, 0.8, flow_t) + wave2 * math.sin(flow_t * math.pi)
    d_bot_sand = max(d_cavity, max(bot_level - ly, -ly - 0.1))

    # Active pouring stream in the center neck
    if flow_t < 0.96:
        stream_r = 0.88
        d_stream = sd_capsule(lx, ly, 0.0, -0.6, 0.0, bot_level + 0.5, stream_r)
        d_stream = max(d_cavity, d_stream)
    else:
        d_stream = INF

    d_liquid = min(min(d_top_sand, d_bot_sand), d_stream)
    return d_body * scale, d_liquid * scale, INF


# --- All 17 Animated Role Evaluators ---

def eval_normal(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 1: Normal Select — Breathing waterdrop + internal sloshing liquid wave"""
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-1.0, oy=-1.0, scale=1.05, phase=phase)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_working(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 2: Working in Background — Breathing pointer + Flowing & Flipping Hourglass"""
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.8, oy=-0.8, scale=0.92, phase=phase)
        d_bg, d_liq, _ = _hourglass_sdf(x, y, 20.4, 16.6, 0.95, phase)
        return (d_fg, INF, d_bg, d_liq, INF, phase)
    return _fn


def eval_busy(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 3: Busy / Wait — Full-size Flowing & Flipping Hourglass"""
    def _fn(x: float, y: float) -> LayerSample:
        d_bg, d_liq, _ = _hourglass_sdf(x, y, 16.0, 16.0, 1.15, phase)
        return (INF, INF, d_bg, d_liq, INF, phase)
    return _fn


def eval_help(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """
    Col 4: Help Select — Progressive stroke-by-stroke drawing of '?' from start to finish,
    followed by an elastic pop-out bounce!
    """
    # Stage 1 [0.0, 0.58): progressive drawing of '?'
    # Stage 2 [0.58, 0.90): elastic pop-out bounce (scale up to 1.42x + upward jump)
    # Stage 3 [0.90, 1.00): settle before next loop
    if phase < 0.58:
        write_t = phase / 0.58
        pop_scale = 1.0
        jump_y = 0.0
        badge_pulse = 0.0
    elif phase < 0.92:
        write_t = 1.0
        pop_phase = (phase - 0.58) / 0.34
        s_val = math.sin(pop_phase * math.pi)
        pop_scale = 1.0 + 0.28 * s_val
        jump_y = -0.95 * s_val
        badge_pulse = 0.75 * s_val
    else:
        write_t = 1.0
        settle_t = (phase - 0.92) / 0.08
        pop_scale = 1.0 - 0.12 * settle_t
        jump_y = 0.0
        badge_pulse = 0.0

    # Progressive stroke parameters for '?'
    arc_t = clamp(write_t / 0.52, 0.0, 1.0)
    stem1_t = clamp((write_t - 0.48) / 0.22, 0.0, 1.0)
    stem2_t = clamp((write_t - 0.68) / 0.16, 0.0, 1.0)
    dot_t = clamp((write_t - 0.82) / 0.18, 0.0, 1.0)

    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.6, oy=-0.5, scale=0.94, phase=0.0)
        bx, by = 20.2, 14.8 + jump_y * 0.45
        d_bg = sd_circle(x, y, bx, by, 6.2 + badge_pulse)

        # Transform point for '?' pop-scale and jump
        qx = bx + (x - bx) / pop_scale
        qy = (by + jump_y) + (y - (by + jump_y)) / pop_scale

        d_glyph = INF
        if arc_t > 0.02:
            sweep = max(0.05, arc_t * math.pi * 1.18)
            d_q_arc = sd_arc(qx, qy, bx, by - 1.2, 1.68, -math.pi * 0.85, sweep, 0.70) * pop_scale
            d_glyph = min(d_glyph, d_q_arc)

        end_a = -math.pi * 0.85 + math.pi * 1.18
        ex = bx + 1.68 * math.cos(end_a)
        ey = (by - 1.2) + 1.68 * math.sin(end_a)

        if stem1_t > 0.02:
            tx1 = mix(ex, bx, stem1_t)
            ty1 = mix(ey, by + 0.45, stem1_t)
            d_q_s1 = sd_capsule(qx, qy, ex, ey, tx1, ty1, 0.70) * pop_scale
            d_glyph = min(d_glyph, d_q_s1)

        if stem2_t > 0.02:
            ty2 = mix(by + 0.45, by + 1.20, stem2_t)
            d_q_s2 = sd_capsule(qx, qy, bx, by + 0.45, bx, ty2, 0.70) * pop_scale
            d_glyph = min(d_glyph, d_q_s2)

        if dot_t > 0.02:
            d_q_dot = sd_circle(qx, qy, bx, by + 3.0, 0.82 * dot_t) * pop_scale
            d_glyph = min(d_glyph, d_q_dot)

        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_unavailable(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """
    Col 5: Unavailable — Vivid RED 'x' accent color, drawn stroke-by-stroke from start
    to finish (stroke 1 then stroke 2), followed by an elastic pop-out bounce!
    Note: We encode a negative offset flag on phase (-phase - 1.0) so the renderer
    knows to color d_glyph with the vivid Red accent color!
    """
    if phase < 0.58:
        write_t = phase / 0.58
        pop_scale = 1.0
        jump_y = 0.0
        badge_pulse = 0.0
    elif phase < 0.92:
        write_t = 1.0
        pop_phase = (phase - 0.58) / 0.34
        s_val = math.sin(pop_phase * math.pi)
        pop_scale = 1.0 + 0.28 * s_val
        jump_y = -0.95 * s_val
        badge_pulse = 0.75 * s_val
    else:
        write_t = 1.0
        settle_t = (phase - 0.92) / 0.08
        pop_scale = 1.0 - 0.12 * settle_t
        jump_y = 0.0
        badge_pulse = 0.0

    # Stroke 1 (\) draws during write_t in [0.0, 0.50]
    # Stroke 2 (/) draws during write_t in [0.50, 1.00]
    s1_t = clamp(write_t / 0.48, 0.0, 1.0)
    s2_t = clamp((write_t - 0.48) / 0.52, 0.0, 1.0)

    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.6, oy=-0.5, scale=0.94, phase=0.0)
        bx, by = 20.2, 14.8 + jump_y * 0.45
        d_bg = sd_circle(x, y, bx, by, 6.2 + badge_pulse)

        qx = bx + (x - bx) / pop_scale
        qy = (by + jump_y) + (y - (by + jump_y)) / pop_scale

        span = 2.25
        d_glyph = INF
        if s1_t > 0.02:
            x1_end = mix(bx - span, bx + span, s1_t)
            y1_end = mix(by - span, by + span, s1_t)
            d_x1 = sd_capsule(qx, qy, bx - span, by - span, x1_end, y1_end, 0.78) * pop_scale
            d_glyph = min(d_glyph, d_x1)

        if s2_t > 0.02:
            x2_end = mix(bx + span, bx - span, s2_t)
            y2_end = mix(by - span, by + span, s2_t)
            d_x2 = sd_capsule(qx, qy, bx + span, by - span, x2_end, y2_end, 0.78) * pop_scale
            d_glyph = min(d_glyph, d_x2)

        # Pass -(phase + 1.0) to signal vivid RED accent glyph to renderer
        return (d_fg, INF, d_bg, INF, d_glyph, -(phase + 1.0))
    return _fn


def eval_link(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 6: Link Select — Tapping Index Finger + Flowing Palm Wave"""
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _cute_hand(x, y, ox=0.5, oy=0.0, scale=1.02, phase=phase)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_pin(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 7: Location Select — Tapping Hand + Plunging Pushpin Badge"""
    bob_y = 1.45 * math.sin(phase * 2.0 * math.pi)
    pin_plunge = 0.85 * math.cos(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _cute_hand(x, y, ox=-3.2, oy=0.5, scale=0.92, phase=phase)
        bx, by = 21.4, 14.5 + bob_y
        d_bg = sd_circle(x, y, bx, by, 6.0)

        py_pin = by + pin_plunge
        d_cap = sd_capsule(x, y, bx - 1.5, py_pin - 2.4, bx + 1.5, py_pin - 2.4, 0.65)
        d_body = sd_rounded_box(x, y, bx, py_pin - 0.9, 1.4, 1.4, 0.5)
        d_flange = sd_capsule(x, y, bx - 1.9, py_pin + 0.4, bx + 1.9, py_pin + 0.4, 0.65)
        d_needle = sd_capsule(x, y, bx, py_pin + 0.6, bx, py_pin + 2.9, 0.55)
        d_glyph = min(min(d_cap, d_body), min(d_flange, d_needle))

        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_person(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 8: Person Select — Tapping Hand + Nodding Avatar Badge"""
    bob_y = 1.45 * math.sin(phase * 2.0 * math.pi)
    head_nod = 0.65 * math.cos(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _cute_hand(x, y, ox=-3.2, oy=0.5, scale=0.92, phase=phase)
        bx, by = 21.4, 14.5 + bob_y
        d_bg = sd_circle(x, y, bx, by, 6.0)

        d_head = sd_circle(x, y, bx, by - 1.6 + head_nod, 1.6)
        d_sh = sd_rounded_box(x, y, bx, by + 2.0, 2.75, 1.45, 1.3)
        d_glyph = min(d_head, d_sh)

        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_handwriting(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 9: Handwriting — Active Writing Pen Nib Pivot + Flowing Ink Band"""
    wiggle = 0.11 * math.sin(phase * 2.0 * math.pi)
    band_shift = 1.6 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        # Pivot around the pen nib near (6.8, 6.8)
        px, py = rotate_pt(x, y, 6.8, 6.8, wiggle)
        rx, ry = rotate_pt(px, py, 16.0, 16.0, math.pi * 0.25)
        verts = [
            (6.0, 16.0),
            (10.5, 13.7),
            (25.2, 13.7),
            (25.2, 18.3),
            (10.5, 18.3),
        ]
        d_fg = sd_polygon(rx, ry, verts) - 1.25
        # Full-width ink band and nib without d_fg + 0.1 inset so it covers wall-to-wall up to the stroke!
        d_band = min(abs(rx - (21.2 + band_shift)) - 1.35, rx - 8.4)
        return (d_fg, d_band, INF, INF, INF, phase)
    return _fn


def _compact_resize_1d(x: float, y: float, phase: float = 0.0) -> float:
    """Cols 10-13: Double-headed arrow that rhythmically expands and contracts!"""
    cx = 16.0
    stretch = 1.55 * math.sin(phase * 2.0 * math.pi)
    vt = [(cx, 6.2 - stretch), (10.7, 11.4 - stretch), (21.3, 11.4 - stretch)]
    vb = [(cx, 25.8 + stretch), (21.3, 20.6 + stretch), (10.7, 20.6 + stretch)]
    d_t = sd_polygon(x, y, vt) - 1.38
    d_b = sd_polygon(x, y, vb) - 1.38
    # Stem half-width 2.083 -> 1.50 in 32-space, placing stroke centerlines dead-on pixel centers 14.5 & 17.5 at 32px
    d_stem = sd_rounded_box(x, y, cx, 16.0, 2.083, 5.8 + stretch, 0.65)
    return min(min(d_t, d_b), d_stem)


def eval_diagonal1(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 10: Diagonal Resize 1 (NW-SE)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.25)
        return (_compact_resize_1d(rx, ry, phase), INF, INF, INF, INF, phase)
    return _fn


def eval_vertical(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 11: Vertical Resize (N-S)"""
    def _fn(x: float, y: float) -> LayerSample:
        return (_compact_resize_1d(x, y, phase), INF, INF, INF, INF, phase)
    return _fn


def eval_diagonal2(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 12: Diagonal Resize 2 (NE-SW)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, -math.pi * 0.25)
        return (_compact_resize_1d(rx, ry, phase), INF, INF, INF, INF, phase)
    return _fn


def eval_horizontal(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 13: Horizontal Resize (W-E)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.5)
        return (_compact_resize_1d(rx, ry, phase), INF, INF, INF, INF, phase)
    return _fn


def eval_move(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 14: Move (SizeAll) — 4 Outward Triangles Expanding + Pulsing 2x2 Center Grid"""
    stretch = 1.05 * math.sin(phase * 2.0 * math.pi)
    hub_pulse = 3.55 + 0.16 * math.cos(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx, cy = 16.0, 16.0
        qx, qy = abs(x - cx), abs(y - cy)
        if qx > qy:
            qx, qy = qy, qx
        vt = [(0.0, 12.6 + stretch), (-3.8, 8.2 + stretch), (3.8, 8.2 + stretch)]
        d_tri = sd_polygon(qx, qy, vt) - 1.32
        # Unified center hub with crisp internal 2x2 '+' divider (d_fg_det) so all 4 panes have full fill!
        d_hub = sd_rounded_box(x, y, cx, cy, hub_pulse, hub_pulse, 1.05)
        d_fg = min(d_tri, d_hub)
        d_cross = max(max(abs(x - cx), abs(y - cy)) - 4.2, min(abs(x - cx), abs(y - cy)) - 0.68)
        return (d_fg, d_cross, INF, INF, INF, phase)
    return _fn


def eval_alternate(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 15: Alternate Select — Bouncing UpArrow + Upward Liquid Wave"""
    bounce = 1.45 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx = 16.0
        ly = y - bounce
        vt = [(cx, 6.2), (10.5, 12.4), (21.5, 12.4)]
        d_cap = sd_polygon(x, ly, vt) - 1.38
        d_stem = sd_rounded_box(x, ly, cx, 18.2, 2.083, 6.8, 1.3)
        d_fg = min(d_cap, d_stem)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_precision(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 16: Precision Select — Radar-Breathing Center Ring + Crosshair"""
    ring_r = 6.0 + 0.65 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx, cy = 16.0, 16.0
        qx, qy = abs(x - cx), abs(y - cy)
        d_v = sd_capsule(qx, qy, 0.0, 0.0, 0.0, 11.5, 1.78)
        d_h = sd_capsule(qx, qy, 0.0, 0.0, 11.5, 0.0, 1.78)
        d_ring = abs(sd_circle(x, y, cx, cy, ring_r)) - 1.65
        d_fg = min(min(d_v, d_h), d_ring)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_text(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 17: Text Select — Breathing Dog-Bone I-Beam + Flowing Stem Wave"""
    stretch = 0.95 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx, cy = 16.0, 16.0
        qx = abs(x - cx)
        qy = abs(y - cy)
        h = 6.6 + stretch
        # 2.083 * 0.72 = 1.50 in 32-space -> stroke centerlines at 14.5 & 17.5 and full interior fill on stem & serifs!
        d_stem = sd_capsule(qx, qy, 0.0, 0.0, 0.0, h, 2.083)
        d_serif = sd_capsule(qx, qy, 0.0, h - 0.3, 3.2, h + 1.8, 1.98)
        d_fg = smin(d_stem, d_serif, 0.45)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


# --- Extended Document & App Editing Role Evaluators (Cols 18-32) ---

def eval_right_arrow(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """
    Col 18: Right-Pointing Arrow (↗) — Document Left-Margin Selection Bar Pointer.
    Classic NE-pointing silhouette (sharp apex at top-right, both wings sweeping down-left
    with Jepri Concept 3 rounded corners and rippling concave waterdrop tail).
    """
    tx, ty = 25.0, 6.8
    breathe_x = 1.0 + 0.035 * math.sin(phase * 2.0 * math.pi)
    breathe_y = 1.0 - 0.028 * math.sin(phase * 2.0 * math.pi)
    cut_cx = 12.6 - 0.35 * math.cos(phase * 2.0 * math.pi)
    cut_cy = 23.2 + 0.35 * math.sin(phase * 2.0 * math.pi)
    verts = [
        (24.6, 7.2),   # Sharp top-right apex (hotspot locked)
        (11.6, 13.4),  # Upper-left wing
        (20.6, 21.4),  # Lower-right wing (swept left so arrow unmistakably points NE ↗)
    ]
    def _fn(x: float, y: float) -> LayerSample:
        lx = (x - tx) / breathe_x + tx
        ly = (y - ty) / breathe_y + ty
        d_tri = sd_polygon(lx, ly, verts) - 1.55
        d_cut = sd_circle(lx, ly, cut_cx, cut_cy, 6.2)
        d_fg = smax(d_tri, -d_cut, 1.15)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def _eval_split_1d(x: float, y: float, phase: float = 0.0) -> Tuple[float, float]:
    """Helper for Col-Resize (←||→) and Row-Resize (↑=↓) with crisp twin center divider bars."""
    cx, cy = 16.0, 16.0
    stretch = 0.95 * math.sin(phase * 2.0 * math.pi)
    # Unified plump center divider block with crisp inner vertical seam (||)
    d_bar = sd_rounded_box(x, y, cx, cy, 3.35, 9.2, 1.35)
    d_seam = max(abs(y - cy) - 8.2, abs(x - cx) - 0.68)
    # Left & right arrowheads
    vl = [(3.4 - stretch, cy), (8.8 - stretch, cy - 4.7), (8.8 - stretch, cy + 4.7)]
    vr = [(28.6 + stretch, cy), (23.2 + stretch, cy - 4.7), (23.2 + stretch, cy + 4.7)]
    d_l = sd_polygon(x, y, vl) - 1.32
    d_r = sd_polygon(x, y, vr) - 1.32
    d_stem = sd_rounded_box(x, y, cx, cy, 9.2 + stretch, 2.083, 0.65)
    d_fg = min(min(d_bar, d_stem), min(d_l, d_r))
    return d_fg, d_seam


def eval_col_resize(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 19: Column / Splitter Horizontal Resize (←||→)"""
    def _fn(x: float, y: float) -> LayerSample:
        d_fg, d_seam = _eval_split_1d(x, y, phase)
        return (d_fg, d_seam, INF, INF, INF, phase)
    return _fn


def eval_row_resize(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 20: Row / Splitter Vertical Resize (↑=↓)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.5)
        d_fg, d_seam = _eval_split_1d(rx, ry, phase)
        return (d_fg, d_seam, INF, INF, INF, phase)
    return _fn


def eval_vertical_text(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 21: Vertical Text (Horizontal I-Beam)"""
    stretch = 0.95 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.5)
        qx, qy = abs(rx - 16.0), abs(ry - 16.0)
        h = 6.6 + stretch
        d_stem = sd_capsule(qx, qy, 0.0, 0.0, 0.0, h, 2.083)
        d_serif = sd_capsule(qx, qy, 0.0, h - 0.3, 3.2, h + 1.8, 1.98)
        d_fg = smin(d_stem, d_serif, 0.45)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_drag_move(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 22: Drag Move / Object Move — Pointer + Floating Document Card Badge"""
    bob_y = 1.15 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.6, oy=-0.5, scale=0.94, phase=phase)
        bx, by = 20.6, 15.6 + bob_y
        d_bg = sd_rounded_box(x, y, bx, by, 5.4, 6.0, 2.2)
        # Two crisp horizontal document text lines inside the card badge
        d_l1 = sd_capsule(x, y, bx - 2.3, by - 1.5, bx + 2.3, by - 1.5, 0.72)
        d_l2 = sd_capsule(x, y, bx - 2.3, by + 1.5, bx + 1.3, by + 1.5, 0.72)
        d_glyph = min(d_l1, d_l2)
        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_drag_copy(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 23: Drag Copy (+) — Pointer + Floating Plus Badge"""
    bob_y = 1.15 * math.sin(phase * 2.0 * math.pi)
    pulse = 0.35 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.6, oy=-0.5, scale=0.94, phase=phase)
        bx, by = 20.4, 15.2 + bob_y
        d_bg = sd_circle(x, y, bx, by, 6.0 + pulse * 0.6)
        span = 2.45 + pulse * 0.4
        d_v = sd_capsule(x, y, bx, by - span, bx, by + span, 0.80)
        d_h = sd_capsule(x, y, bx - span, by, bx + span, by, 0.80)
        d_glyph = min(d_v, d_h)
        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_drag_link(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 24: Drag Shortcut / Alias — Pointer + Floating NE Arrow Badge"""
    bob_y = 1.15 * math.sin(phase * 2.0 * math.pi)
    nudge = 0.45 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_fg = _compact_pointer(x, y, ox=-2.6, oy=-0.5, scale=0.94, phase=phase)
        bx, by = 20.4, 15.2 + bob_y
        d_bg = sd_circle(x, y, bx, by, 6.0)
        tx, ty = bx + 2.1 + nudge * 0.5, by - 2.1 - nudge * 0.5
        d_shaft = sd_capsule(x, y, bx - 2.0, by + 2.0, tx, ty, 0.76)
        d_h1 = sd_capsule(x, y, tx, ty, tx - 2.5, ty, 0.72)
        d_h2 = sd_capsule(x, y, tx, ty, tx, ty + 2.5, 0.72)
        d_glyph = min(d_shaft, min(d_h1, d_h2))
        return (d_fg, INF, d_bg, INF, d_glyph, phase)
    return _fn


def eval_format_painter(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 25: Format Painter (格式刷) — Plump I-Beam + Swinging Paint Brush Badge"""
    wiggle = 0.14 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        # Left/center I-Beam aligned cleanly at x=12.5, y=16.0 (hotspot at I-Beam center!)
        qx, qy = abs(x - 12.2), abs(y - 16.0)
        d_stem = sd_capsule(qx, qy, 0.0, 0.0, 0.0, 6.4, 2.083)
        d_serif = sd_capsule(qx, qy, 0.0, 6.1, 3.0, 8.0, 1.98)
        d_fg = smin(d_stem, d_serif, 0.45)

        # Cute paint brush on right side (d_bg with painted bristle tip d_liq)
        bx, by = rotate_pt(x, y, 22.0, 15.0, wiggle)
        d_handle = sd_capsule(bx, by, 22.0, 8.4, 22.0, 14.0, 1.85)
        d_head = sd_rounded_box(bx, by, 22.0, 18.2, 3.8, 3.8, 1.65)
        d_bg = smin(d_handle, d_head, 0.55)
        # Colored paint liquid on bottom bristles + crisp ferrule band glyph
        d_liq = max(d_head, 17.6 - by)
        d_ferrule = sd_capsule(bx, by, 19.6, 14.6, 24.4, 14.6, 0.75)
        return (d_fg, INF, d_bg, d_liq, d_ferrule, phase)
    return _fn


def eval_cell_cross(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 26: Spreadsheet / Table Hollow Thick Cross (+)"""
    pulse = 0.55 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx, cy = 16.0, 16.0
        d_v = sd_rounded_box(x, y, cx, cy, 2.85, 9.6 + pulse, 1.35)
        d_h = sd_rounded_box(x, y, cx, cy, 9.6 + pulse, 2.85, 1.35)
        d_fg = smin(d_v, d_h, 0.45)
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def _eval_zoom(x: float, y: float, is_in: bool, phase: float) -> LayerSample:
    pulse = 0.45 * math.sin(phase * 2.0 * math.pi)
    cx, cy = 13.4, 13.4
    # Handle in foreground, circular lens in background with '+' or '-' glyph
    d_handle = sd_capsule(x, y, 18.2, 18.2, 24.6, 24.6, 2.35)
    d_lens = sd_circle(x, y, cx, cy, 7.6 + pulse * 0.5)
    span = 2.8 + pulse * 0.35
    d_h = sd_capsule(x, y, cx - span, cy, cx + span, cy, 0.85)
    if is_in:
        d_v = sd_capsule(x, y, cx, cy - span, cx, cy + span, 0.85)
        d_glyph = min(d_h, d_v)
    else:
        d_glyph = d_h
    return (d_handle, INF, d_lens, INF, d_glyph, phase)


def eval_zoom_in(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 27: Zoom In Magnifier (+)"""
    def _fn(x: float, y: float) -> LayerSample:
        return _eval_zoom(x, y, True, phase)
    return _fn


def eval_zoom_out(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 28: Zoom Out Magnifier (-)"""
    def _fn(x: float, y: float) -> LayerSample:
        return _eval_zoom(x, y, False, phase)
    return _fn


def eval_grab(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 29: Open Grab Hand (Pan / Scroll)"""
    w = 0.55 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_f1 = sd_capsule(x, y, 10.6, 8.6 + w, 11.4, 16.8, 2.08)
        d_f2 = sd_capsule(x, y, 14.2, 7.4 - w * 0.6, 14.5, 16.8, 2.08)
        d_f3 = sd_capsule(x, y, 17.8, 8.2 + w * 0.6, 17.6, 17.0, 2.08)
        d_f4 = sd_capsule(x, y, 21.0, 10.6 - w, 20.4, 17.6, 2.02)
        d_thumb = sd_capsule(x, y, 7.2, 15.2, 11.2, 20.0, 2.15)
        d_palm = sd_rounded_box(x, y, 15.6, 18.8, 5.5, 4.6, 3.6)
        d = min(min(d_f1, d_f2), min(d_f3, d_f4))
        d = smin(d, d_palm, 1.0)
        d = smin(d, d_thumb, 0.7)
        return (d, INF, INF, INF, INF, phase)
    return _fn


def eval_grabbing(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 30: Closed Grabbing Hand (Dragging)"""
    sq = 0.45 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        d_f1 = sd_capsule(x, y, 10.8, 12.6 + sq, 11.4, 17.2, 2.15)
        d_f2 = sd_capsule(x, y, 14.2, 11.8 + sq, 14.4, 17.2, 2.15)
        d_f3 = sd_capsule(x, y, 17.6, 12.2 + sq, 17.4, 17.4, 2.15)
        d_f4 = sd_capsule(x, y, 20.6, 13.4 + sq, 20.0, 17.8, 2.08)
        d_thumb = sd_capsule(x, y, 8.6, 15.8 + sq * 0.5, 12.0, 19.2, 2.18)
        d_palm = sd_rounded_box(x, y, 15.6, 18.6, 5.4, 4.4, 3.5)
        d = min(min(d_f1, d_f2), min(d_f3, d_f4))
        d = smin(d, d_palm, 1.0)
        d = smin(d, d_thumb, 0.7)
        return (d, INF, INF, INF, INF, phase)
    return _fn


def eval_select_down(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 31: Table Column Select Down Arrow (↓)"""
    bounce = 1.35 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        cx = 16.0
        ly = 32.0 - (y + bounce)
        vt = [(cx, 6.2), (10.5, 12.4), (21.5, 12.4)]
        d_cap = sd_polygon(x, ly, vt) - 1.38
        d_stem = sd_rounded_box(x, ly, cx, 18.2, 2.083, 6.8, 1.3)
        return (min(d_cap, d_stem), INF, INF, INF, INF, phase)
    return _fn


def eval_select_right(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 32: Table Row Select Right Arrow (→)"""
    bounce = 1.35 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x - bounce, y, 16.0, 16.0, -math.pi * 0.5)
        cx = 16.0
        vt = [(cx, 6.2), (10.5, 12.4), (21.5, 12.4)]
        d_cap = sd_polygon(rx, ry, vt) - 1.38
        d_stem = sd_rounded_box(rx, ry, cx, 18.2, 2.083, 6.8, 1.3)
        return (min(d_cap, d_stem), INF, INF, INF, INF, phase)
    return _fn


def _eval_whitespace_1d(x: float, y: float, is_hide: bool, phase: float = 0.0) -> LayerSample:
    """
    Dedicated Page-Gap Whitespace Toggle cursor (双击隐藏空白 / 双击显示空白).
    Two crisp horizontal page strips separated by a center gap, with opposing arrows:
      - is_hide=True  (↓ / ↑): arrows pinch INWARD toward the center seam (collapse whitespace)
      - is_hide=False (↑ / ↓): arrows push OUTWARD away from the center seam (expand whitespace)
    """
    cx, cy = 16.0, 16.0
    motion = 1.05 * math.sin(phase * 2.0 * math.pi)
    if is_hide:
        # Pinch inward toward center seam
        d_bar = sd_rounded_box(x, y, cx, cy, 9.6, 3.35, 1.35)
        d_seam = max(abs(x - cx) - 8.6, abs(y - cy) - 0.68)
        # Top arrow pointing DOWN (↓) toward seam; bottom arrow pointing UP (↑) toward seam
        shift = 0.85 * (0.5 - 0.5 * math.cos(phase * 2.0 * math.pi))
        vt = [(cx, 12.0 + shift), (cx - 4.7, 6.6 + shift), (cx + 4.7, 6.6 + shift)]
        vb = [(cx, 20.0 - shift), (cx + 4.7, 25.4 - shift), (cx - 4.7, 25.4 - shift)]
        d_t = sd_polygon(x, y, vt) - 1.28
        d_b = sd_polygon(x, y, vb) - 1.28
        d_st_t = sd_rounded_box(x, y, cx, 5.2 + shift * 0.5, 2.083, 2.5, 0.7)
        d_st_b = sd_rounded_box(x, y, cx, 26.8 - shift * 0.5, 2.083, 2.5, 0.7)
        # Put page strips in background layer (bg_rgb tint!) and opposing arrows in foreground!
        d_fg = min(min(d_t, d_b), min(d_st_t, d_st_b))
        return (d_fg, INF, d_bar, INF, d_seam, phase)
    else:
        # Push outward away from center seam
        d_bar = sd_rounded_box(x, y, cx, cy, 9.6, 3.35, 1.35)
        d_seam = max(abs(x - cx) - 8.6, abs(y - cy) - 0.68)
        vt = [(cx, 3.6 - motion * 0.8), (cx - 4.7, 9.0 - motion * 0.8), (cx + 4.7, 9.0 - motion * 0.8)]
        vb = [(cx, 28.4 + motion * 0.8), (cx + 4.7, 23.0 + motion * 0.8), (cx - 4.7, 23.0 + motion * 0.8)]
        d_t = sd_polygon(x, y, vt) - 1.28
        d_b = sd_polygon(x, y, vb) - 1.28
        d_stem = sd_rounded_box(x, y, cx, cy, 2.083, 9.2 + motion * 0.8, 0.65)
        d_fg = min(min(d_t, d_b), d_stem)
        return (d_fg, INF, d_bar, INF, d_seam, phase)


def eval_hide_whitespace(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 33: Double-Click Hide Whitespace (双击隐藏空白 · 上下合拢 ↓=↑)"""
    def _fn(x: float, y: float) -> LayerSample:
        return _eval_whitespace_1d(x, y, True, phase)
    return _fn


def eval_show_whitespace(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 34: Double-Click Show Whitespace (双击显示空白 · 上下展开 ↑=↓)"""
    def _fn(x: float, y: float) -> LayerSample:
        return _eval_whitespace_1d(x, y, False, phase)
    return _fn


def eval_select_left(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 35: Table Row Select Left Arrow (←)"""
    bounce = 1.35 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x + bounce, y, 16.0, 16.0, math.pi * 0.5)
        cx = 16.0
        vt = [(cx, 6.2), (10.5, 12.4), (21.5, 12.4)]
        d_cap = sd_polygon(rx, ry, vt) - 1.38
        d_stem = sd_rounded_box(rx, ry, cx, 18.2, 2.083, 6.8, 1.3)
        return (min(d_cap, d_stem), INF, INF, INF, INF, phase)
    return _fn


def eval_rotate(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 36: Rotate Shape / Image (旋转 ↻)"""
    rot = 0.35 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, rot)
        # 265-degree plump circular ring + arrowhead at top-right
        d_arc = sd_arc(rx, ry, 16.0, 16.0, 7.2, math.pi * 0.15, math.pi * 1.48, 2.05)
        # Arrowhead pointing clockwise near top-right (angle ~ -0.37*pi -> (18.8, 9.4))
        vt = [(23.2, 12.2), (18.4, 6.4), (16.4, 13.0)]
        d_head = sd_polygon(rx, ry, vt) - 1.15
        return (min(d_arc, d_head), INF, INF, INF, INF, phase)
    return _fn


def eval_eraser(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 37: Table / Document Eraser (橡皮擦)"""
    rub = 1.15 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x - rub * 0.7, y, 16.0, 16.0, -math.pi * 0.25)
        d_body = sd_rounded_box(rx, ry, 16.0, 16.0, 9.0, 4.8, 2.0)
        # Accent colored rubber tip on left half (rx < 15.2) via d_bg + d_liq, clean white grip on right
        d_grip = max(d_body, 15.0 - rx)
        d_tip = max(d_body, rx - 15.6)
        return (d_grip, INF, d_tip, d_tip, INF, phase)
    return _fn


def eval_crop(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 38: Image Crop Frame (图片裁剪)"""
    sq = 0.65 * math.sin(phase * 2.0 * math.pi)
    def _fn(x: float, y: float) -> LayerSample:
        # Interlocking crop corner bars with plump 2.083 radius
        o = 6.2 - sq * 0.5
        e = 10.6 - sq * 0.5
        d_v1 = sd_capsule(x, y, 16.0 - o, 16.0 - e, 16.0 - o, 16.0 + o, 2.02)
        d_h1 = sd_capsule(x, y, 16.0 - o, 16.0 + o, 16.0 + e, 16.0 + o, 2.02)
        d_v2 = sd_capsule(x, y, 16.0 + o, 16.0 - o, 16.0 + o, 16.0 + e, 2.02)
        d_h2 = sd_capsule(x, y, 16.0 - e, 16.0 - o, 16.0 + o, 16.0 - o, 2.02)
        d_fg = min(min(d_v1, d_h1), min(d_v2, d_h2))
        return (d_fg, INF, INF, INF, INF, phase)
    return _fn


def eval_hide_whitespace_h(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 39: Vertical Page-Gap Hide Whitespace (纵向隐藏空白 · 左右合拢 →|←)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.5)
        return _eval_whitespace_1d(rx, ry, True, phase)
    return _fn


def eval_show_whitespace_h(phase: float = 0.0) -> Callable[[float, float], LayerSample]:
    """Col 40: Vertical Page-Gap Show Whitespace (纵向显示空白 · 左右展开 ←|→)"""
    def _fn(x: float, y: float) -> LayerSample:
        rx, ry = rotate_pt(x, y, 16.0, 16.0, math.pi * 0.5)
        return _eval_whitespace_1d(rx, ry, False, phase)
    return _fn


# ============================================================================
# 3. Crisp Single-Transition Stroke + 8x8 Premultiplied Supersampling Renderer
# ============================================================================

GLOBAL_SCALE = 0.72  # Compact, dainty scale matching user preference

class ConceptPalette:
    def __init__(
        self,
        name: str,
        label_short: str,
        display_name: str,
        fg_rgb1: Tuple[int, int, int],
        fg_rgb2: Tuple[int, int, int],
        bg_rgb: Tuple[int, int, int],
        liquid_rgb: Tuple[int, int, int],
        glyph_rgb: Tuple[int, int, int],
        stroke_rgb: Tuple[int, int, int],
        halo_rgb: Tuple[int, int, int],
        shadow_alpha: float = 0.14,
        halo_w: float = 0.0,
        stroke_w: float = 1.30,
    ):
        self.name = name
        self.label_short = label_short
        self.display_name = display_name
        self.fg_rgb1 = fg_rgb1
        self.fg_rgb2 = fg_rgb2
        self.bg_rgb = bg_rgb
        self.liquid_rgb = liquid_rgb
        self.glyph_rgb = glyph_rgb
        self.stroke_rgb = stroke_rgb
        self.halo_rgb = halo_rgb
        self.shadow_alpha = min(shadow_alpha, 0.15)
        self.halo_w = halo_w
        self.stroke_w = max(stroke_w, 1.20)


def _eval_scaled(
    eval_fn: Callable[[float, float], LayerSample], x: float, y: float
) -> LayerSample:
    s = GLOBAL_SCALE
    lx = 16.0 + (x - 16.0) / s
    ly = 16.0 + (y - 16.0) / s
    d_fg, d_fg_det, d_bg, d_liq, d_glyph, phase = eval_fn(lx, ly)
    return (
        d_fg * s if d_fg < 500.0 else INF,
        d_fg_det * s if d_fg_det < 500.0 else INF,
        d_bg * s if d_bg < 500.0 else INF,
        d_liq * s if d_liq < 500.0 else INF,
        d_glyph * s if d_glyph < 500.0 else INF,
        phase,
    )


_SUB8_OFFSETS = [(i + 0.5) * 0.125 for i in range(8)]


def render_concept_frame_multi(
    eval_fn: Callable[[float, float], LayerSample],
    size: int,
    palettes: List[ConceptPalette],
) -> List[bytes]:
    """
    Renders a cursor frame for one or more palettes simultaneously:
    1. stroke_w >= 1.2 in 32-grid units (scales proportionally with output size, so >= 1.2px at 32px).
    2. Single shared transition band at d = -w/2 between fill (d <= -w/2) and stroke (|d| <= w/2)
       such that fill_cov + stroke_cov = 1 at the inner boundary; no double mixing.
    3. 8x8 supersampling in premultiplied alpha ONLY for pixels within < 2px of an edge;
       un-premultiplied to straight alpha before writing .cur/.ani/.png.
    4. Default halo_w = 0 (stroke is the outermost opaque layer); soft dark shadow (alpha <= 0.15,
       no white or fill color) only on pure exterior pixels.
    5. Optional dual-ring mode (when halo_w >= 1.2) renders two solid >= 1px pure-color rings.
    """
    scale = 32.0 / float(size)
    two_px = 2.0 * scale
    aa_sub = scale * 0.08

    n_pal = len(palettes)
    outs = [bytearray(size * size * 4) for _ in range(n_pal)]

    # Pre-unpack palette constants for fast inner-loop access
    pal_data = []
    max_stroke_w = 1.30
    max_halo_w = 0.0
    for p in palettes:
        if p.stroke_w > max_stroke_w:
            max_stroke_w = p.stroke_w
        if p.halo_w > max_halo_w:
            max_halo_w = p.halo_w
        pal_data.append((
            float(p.fg_rgb1[0]), float(p.fg_rgb1[1]), float(p.fg_rgb1[2]),
            float(p.fg_rgb2[0]), float(p.fg_rgb2[1]), float(p.fg_rgb2[2]),
            float(p.bg_rgb[0]), float(p.bg_rgb[1]), float(p.bg_rgb[2]),
            float(p.liquid_rgb[0]), float(p.liquid_rgb[1]), float(p.liquid_rgb[2]),
            float(p.glyph_rgb[0]), float(p.glyph_rgb[1]), float(p.glyph_rgb[2]),
            float(p.stroke_rgb[0]), float(p.stroke_rgb[1]), float(p.stroke_rgb[2]),
            float(p.halo_rgb[0]), float(p.halo_rgb[1]), float(p.halo_rgb[2]),
            p.shadow_alpha,
            0.5 * p.stroke_w,
            p.halo_w,
            0.5 * p.stroke_w + p.halo_w,
        ))

    max_hw = 0.5 * max_stroke_w
    max_outer_r = max_hw + max_halo_w

    def _eval_sample_weights(sx: float, sy: float, sd_fg: float, sd_fg_det: float, sd_bg: float, sd_liq: float, sd_glyph: float, raw_phase: float):
        is_red_glyph = raw_phase < -0.5
        is_calm_static = raw_phase < -90.0
        if is_calm_static:
            phase = 0.0
            is_red_glyph = False
            flow_t = 0.0
        else:
            phase = -(raw_phase + 1.0) if is_red_glyph else raw_phase
            u_wave = 0.74 * (sx - 11.2) + 0.67 * (sy - 12.2)
            v_wave = -0.67 * (sx - 11.2) + 0.74 * (sy - 12.2)
            s_curve = 0.48 * math.sin(u_wave * 0.62 - phase * 2.0 * math.pi)
            d_wave = v_wave - s_curve
            flow_t = clamp(0.5 - d_wave / 1.45, 0.0, 1.0)
        return is_red_glyph, flow_t

    idx = 0
    for py in range(size):
        ny = (py + 0.5) * scale
        for px in range(size):
            nx = (px + 0.5) * scale

            d_fg, d_fg_det, d_bg, d_liq, d_glyph, raw_phase = _eval_scaled(eval_fn, nx, ny)
            d_union = d_fg if d_fg < d_bg else d_bg

            # Early skip if far outside both shape and drop shadow
            if d_union - max_outer_r > 2.4:
                idx += 4
                continue

            # Determine if this pixel is within < 2px of ANY contour/edge
            min_edge = abs(d_fg - max_outer_r)
            d_e = abs(d_fg + max_hw)
            if d_e < min_edge:
                min_edge = d_e
            if max_halo_w > 0.0:
                d_e = abs(d_fg - max_hw)
                if d_e < min_edge:
                    min_edge = d_e
            if d_fg < -max_hw + two_px and d_fg_det < 500.0:
                d_e = abs(d_fg_det)
                if d_e < min_edge:
                    min_edge = d_e

            if d_bg < 500.0:
                d_e = abs(d_bg - max_outer_r)
                if d_e < min_edge:
                    min_edge = d_e
                d_e = abs(d_bg + max_hw)
                if d_e < min_edge:
                    min_edge = d_e
                if max_halo_w > 0.0:
                    d_e = abs(d_bg - max_hw)
                    if d_e < min_edge:
                        min_edge = d_e
                if d_bg < -max_hw + two_px:
                    if d_liq < 500.0:
                        d_e = abs(d_liq)
                        if d_e < min_edge:
                            min_edge = d_e
                    if d_glyph < 500.0:
                        d_e = abs(d_glyph)
                        if d_e < min_edge:
                            min_edge = d_e

            need_ss8 = (min_edge < two_px)

            if need_ss8:
                sum_pa = 0.0
                sum_f1 = 0.0
                sum_f2 = 0.0
                sum_bg = 0.0
                sum_lq = 0.0
                sum_gl = 0.0
                sum_str = 0.0
                sum_hal = 0.0
                is_red_gl = raw_phase < -0.5 and raw_phase >= -90.0

                hw = max_hw
                halo_w = max_halo_w
                outer_r = max_outer_r
                s_glob = GLOBAL_SCALE
                inv_s_glob = 1.0 / s_glob

                for oy_off in _SUB8_OFFSETS:
                    sy = (py + oy_off) * scale
                    ly_eval = 16.0 + (sy - 16.0) * inv_s_glob
                    for ox_off in _SUB8_OFFSETS:
                        sx = (px + ox_off) * scale
                        lx_eval = 16.0 + (sx - 16.0) * inv_s_glob
                        r_fg, r_fg_det, r_bg, r_liq, r_glyph, s_raw_phase = eval_fn(lx_eval, ly_eval)
                        s_fg = r_fg * s_glob if r_fg < 500.0 else INF
                        s_bg = r_bg * s_glob if r_bg < 500.0 else INF
                        if (s_fg if s_fg < s_bg else s_bg) > outer_r + aa_sub:
                            continue

                        s_fg_det = r_fg_det * s_glob if r_fg_det < 500.0 else INF
                        s_liq = r_liq * s_glob if r_liq < 500.0 else INF
                        s_glyph = r_glyph * s_glob if r_glyph < 500.0 else INF

                        if s_raw_phase < -90.0:
                            flow_t = 0.0
                        else:
                            ph = -(s_raw_phase + 1.0) if s_raw_phase < -0.5 else s_raw_phase
                            u_wave = 0.74 * (sx - 11.2) + 0.67 * (sy - 12.2)
                            v_wave = -0.67 * (sx - 11.2) + 0.74 * (sy - 12.2)
                            s_curve = 0.48 * math.sin(u_wave * 0.62 - ph * 2.0 * math.pi)
                            flow_t = clamp(0.5 - (v_wave - s_curve) / 1.45, 0.0, 1.0)

                        # Foreground Layer (Pointer / Hand)
                        if s_fg < outer_r + aa_sub:
                            fg_fill_cov = clamp(0.5 - (s_fg + hw) / aa_sub, 0.0, 1.0)
                            fg_stroke_outer = clamp(0.5 - (s_fg - hw) / aa_sub, 0.0, 1.0)
                            fg_stroke_cov = max(0.0, fg_stroke_outer - fg_fill_cov)
                            if halo_w > 0.0:
                                fg_halo_outer = clamp(0.5 - (s_fg - outer_r) / aa_sub, 0.0, 1.0)
                                fg_halo_cov = max(0.0, fg_halo_outer - fg_stroke_outer)
                                fg_pa = fg_halo_outer
                            else:
                                fg_halo_cov = 0.0
                                fg_pa = fg_stroke_outer

                            if fg_fill_cov > 0.0:
                                det_cov = clamp(0.5 - s_fg_det / aa_sub, 0.0, 1.0) if s_fg_det < 8.0 else 0.0
                                eff_fill = fg_fill_cov * (1.0 - det_cov)
                                sum_f1 += eff_fill * (1.0 - flow_t)
                                sum_f2 += eff_fill * flow_t
                                sum_str += fg_stroke_cov + fg_fill_cov * det_cov
                            else:
                                sum_str += fg_stroke_cov
                            sum_hal += fg_halo_cov
                            inv_fg_a = 1.0 - fg_pa
                        else:
                            fg_pa = 0.0
                            inv_fg_a = 1.0

                        # Background Layer (Badge or Hourglass) under Foreground
                        if inv_fg_a > 0.0 and s_bg < outer_r + aa_sub:
                            bg_fill_cov = clamp(0.5 - (s_bg + hw) / aa_sub, 0.0, 1.0)
                            bg_stroke_outer = clamp(0.5 - (s_bg - hw) / aa_sub, 0.0, 1.0)
                            bg_stroke_cov = max(0.0, bg_stroke_outer - bg_fill_cov)
                            if halo_w > 0.0:
                                bg_halo_outer = clamp(0.5 - (s_bg - outer_r) / aa_sub, 0.0, 1.0)
                                bg_halo_cov = max(0.0, bg_halo_outer - bg_stroke_outer)
                                bg_pa = bg_halo_outer
                            else:
                                bg_halo_cov = 0.0
                                bg_pa = bg_stroke_outer

                            if bg_fill_cov > 0.0:
                                gl_cov = clamp(0.5 - s_glyph / aa_sub, 0.0, 1.0) if s_glyph < 8.0 else 0.0
                                liq_t = (0.55 * flow_t) if s_liq >= 500.0 else (clamp(0.5 - s_liq / aa_sub, 0.0, 1.0) if s_liq < 8.0 else 0.0)
                                rem_bg = bg_fill_cov * inv_fg_a * (1.0 - gl_cov)
                                sum_bg += rem_bg * (1.0 - liq_t)
                                sum_lq += rem_bg * liq_t
                                sum_gl += bg_fill_cov * inv_fg_a * gl_cov
                            sum_str += bg_stroke_cov * inv_fg_a
                            sum_hal += bg_halo_cov * inv_fg_a
                            sum_pa += fg_pa + bg_pa * inv_fg_a
                        else:
                            sum_pa += fg_pa

                inv64 = 1.0 / 64.0
                pa_avg = sum_pa * inv64
                w_f1 = sum_f1 * inv64
                w_f2 = sum_f2 * inv64
                w_bg = sum_bg * inv64
                w_lq = sum_lq * inv64
                w_gl = sum_gl * inv64
                w_str = sum_str * inv64
                w_hal = sum_hal * inv64

                acc_pr = [0.0] * n_pal
                acc_pg = [0.0] * n_pal
                acc_pb = [0.0] * n_pal
                acc_pa = [pa_avg] * n_pal
                if pa_avg > 1e-5:
                    for p_i in range(n_pal):
                        (
                            f1r, f1g, f1b, f2r, f2g, f2b,
                            bgr, bgg, bgb, lqr, lqg, lqb,
                            glr, glg, glb, str_r, str_g, str_b,
                            hal_r, hal_g, hal_b, _sh_max,
                            _hw, _halo_w, _outer_r,
                        ) = pal_data[p_i]
                        egr = 255.0 if is_red_gl else glr
                        egg = 52.0 if is_red_gl else glg
                        egb = 82.0 if is_red_gl else glb
                        acc_pr[p_i] = w_f1 * f1r + w_f2 * f2r + w_bg * bgr + w_lq * lqr + w_gl * egr + w_str * str_r + w_hal * hal_r
                        acc_pg[p_i] = w_f1 * f1g + w_f2 * f2g + w_bg * bgg + w_lq * lqg + w_gl * egg + w_str * str_g + w_hal * hal_g
                        acc_pb[p_i] = w_f1 * f1b + w_f2 * f2b + w_bg * bgb + w_lq * lqb + w_gl * egb + w_str * str_b + w_hal * hal_b
            else:
                # Single-sample evaluation for pixels >= 2px away from any edge
                acc_pr = [0.0] * n_pal
                acc_pg = [0.0] * n_pal
                acc_pb = [0.0] * n_pal
                acc_pa = [0.0] * n_pal

                if d_union <= max_outer_r + aa_sub:
                    is_red_gl, flow_t = _eval_sample_weights(
                        nx, ny, d_fg, d_fg_det, d_bg, d_liq, d_glyph, raw_phase
                    )
                    liq_cov = clamp(0.5 - d_liq / aa_sub, 0.0, 1.0) if d_liq < 8.0 else 0.0
                    gl_cov = clamp(0.5 - d_glyph / aa_sub, 0.0, 1.0) if d_glyph < 8.0 else 0.0
                    det_cov = clamp(0.5 - d_fg_det / aa_sub, 0.0, 1.0) if d_fg_det < 8.0 else 0.0

                    for p_i in range(n_pal):
                        (
                            f1r, f1g, f1b, f2r, f2g, f2b,
                            bgr, bgg, bgb, lqr, lqg, lqb,
                            glr, glg, glb, str_r, str_g, str_b,
                            hal_r, hal_g, hal_b, _sh_max,
                            hw, halo_w, outer_r,
                        ) = pal_data[p_i]

                        pr = pg = pb = pa = 0.0
                        if d_bg < outer_r + aa_sub:
                            bg_fill_cov = clamp(0.5 - (d_bg + hw) / aa_sub, 0.0, 1.0)
                            bg_stroke_outer = clamp(0.5 - (d_bg - hw) / aa_sub, 0.0, 1.0)
                            bg_stroke_cov = max(0.0, bg_stroke_outer - bg_fill_cov)
                            if halo_w > 0.0:
                                bg_halo_outer = clamp(0.5 - (d_bg - outer_r) / aa_sub, 0.0, 1.0)
                                bg_halo_cov = max(0.0, bg_halo_outer - bg_stroke_outer)
                                pa = bg_halo_outer
                            else:
                                bg_halo_cov = 0.0
                                pa = bg_stroke_outer

                            if bg_fill_cov > 0.0:
                                if d_liq >= 500.0:
                                    t_bg = 0.55 * flow_t
                                    in_bg_r = bgr + (lqr - bgr) * t_bg
                                    in_bg_g = bgg + (lqg - bgg) * t_bg
                                    in_bg_b = bgb + (lqb - bgb) * t_bg
                                else:
                                    in_bg_r = bgr + (lqr - bgr) * liq_cov
                                    in_bg_g = bgg + (lqg - bgg) * liq_cov
                                    in_bg_b = bgb + (lqb - bgb) * liq_cov

                                if gl_cov > 0.0:
                                    if is_red_gl:
                                        in_bg_r = in_bg_r + (255.0 - in_bg_r) * gl_cov
                                        in_bg_g = in_bg_g + (52.0 - in_bg_g) * gl_cov
                                        in_bg_b = in_bg_b + (82.0 - in_bg_b) * gl_cov
                                    else:
                                        in_bg_r = in_bg_r + (glr - in_bg_r) * gl_cov
                                        in_bg_g = in_bg_g + (glg - in_bg_g) * gl_cov
                                        in_bg_b = in_bg_b + (glb - in_bg_b) * gl_cov
                            else:
                                in_bg_r = in_bg_g = in_bg_b = 0.0

                            pr = in_bg_r * bg_fill_cov + str_r * bg_stroke_cov + hal_r * bg_halo_cov
                            pg = in_bg_g * bg_fill_cov + str_g * bg_stroke_cov + hal_g * bg_halo_cov
                            pb = in_bg_b * bg_fill_cov + str_b * bg_stroke_cov + hal_b * bg_halo_cov

                        if d_fg < outer_r + aa_sub:
                            fg_fill_cov = clamp(0.5 - (d_fg + hw) / aa_sub, 0.0, 1.0)
                            fg_stroke_outer = clamp(0.5 - (d_fg - hw) / aa_sub, 0.0, 1.0)
                            fg_stroke_cov = max(0.0, fg_stroke_outer - fg_fill_cov)
                            if halo_w > 0.0:
                                fg_halo_outer = clamp(0.5 - (d_fg - outer_r) / aa_sub, 0.0, 1.0)
                                fg_halo_cov = max(0.0, fg_halo_outer - fg_stroke_outer)
                                fg_pa = fg_halo_outer
                            else:
                                fg_halo_cov = 0.0
                                fg_pa = fg_stroke_outer

                            if fg_fill_cov > 0.0:
                                in_fg_r = f1r + (f2r - f1r) * flow_t
                                in_fg_g = f1g + (f2g - f1g) * flow_t
                                in_fg_b = f1b + (f2b - f1b) * flow_t
                                if det_cov > 0.0:
                                    in_fg_r = in_fg_r + (str_r - in_fg_r) * det_cov
                                    in_fg_g = in_fg_g + (str_g - in_fg_g) * det_cov
                                    in_fg_b = in_fg_b + (str_b - in_fg_b) * det_cov
                            else:
                                in_fg_r = in_fg_g = in_fg_b = 0.0

                            fg_pr = in_fg_r * fg_fill_cov + str_r * fg_stroke_cov + hal_r * fg_halo_cov
                            fg_pg = in_fg_g * fg_fill_cov + str_g * fg_stroke_cov + hal_g * fg_halo_cov
                            fg_pb = in_fg_b * fg_fill_cov + str_b * fg_stroke_cov + hal_b * fg_halo_cov

                            inv_a = 1.0 - fg_pa
                            pr = fg_pr + pr * inv_a
                            pg = fg_pg + pg * inv_a
                            pb = fg_pb + pb * inv_a
                            pa = fg_pa + pa * inv_a

                        acc_pr[p_i] = pr
                        acc_pg[p_i] = pg
                        acc_pb[p_i] = pb
                        acc_pa[p_i] = pa

            # Evaluate soft dark drop shadow only if needed (when at least one palette has pa == 0)
            sh_d_base = None
            for p_i in range(n_pal):
                pa = acc_pa[p_i]
                out = outs[p_i]
                if pa > 1e-5:
                    # Un-premultiply to straight alpha before writing .cur/.png
                    inv_pa = 1.0 / pa
                    final_r = acc_pr[p_i] * inv_pa
                    final_g = acc_pg[p_i] * inv_pa
                    final_b = acc_pb[p_i] * inv_pa
                    out[idx] = int(clamp(final_r + 0.5, 0.0, 255.0))
                    out[idx + 1] = int(clamp(final_g + 0.5, 0.0, 255.0))
                    out[idx + 2] = int(clamp(final_b + 0.5, 0.0, 255.0))
                    out[idx + 3] = int(clamp(pa * 255.0 + 0.5, 0.0, 255.0))
                else:
                    # Soft dark ambient shadow outside the stroke (alpha <= 0.15, no white/fill color)
                    if sh_d_base is None:
                        sh_fg, _, sh_bg, _, _, _ = _eval_scaled(eval_fn, nx - 0.42, ny - 0.62)
                        sh_d_base = sh_fg if sh_fg < sh_bg else sh_bg
                    outer_r = pal_data[p_i][24]
                    sh_max = pal_data[p_i][21]
                    d_sh = sh_d_base - outer_r
                    if d_sh < 1.65 and sh_max > 0.0:
                        sh_cov = clamp(1.0 - max(d_sh, 0.0) / 1.65, 0.0, 1.0)
                        sh_a = (sh_cov * sh_cov) * sh_max
                        a_byte = int(clamp(sh_a * 255.0 + 0.5, 0.0, 255.0))
                        if a_byte > 0:
                            out[idx] = 22
                            out[idx + 1] = 25
                            out[idx + 2] = 32
                            out[idx + 3] = a_byte
            idx += 4

    return [bytes(o) for o in outs]


def render_concept_frame(
    eval_fn: Callable[[float, float], LayerSample],
    size: int,
    palette: ConceptPalette,
) -> bytes:
    return render_concept_frame_multi(eval_fn, size, [palette])[0]


# ============================================================================
# 4. Binary Encoders (.CUR, .ANI, .PNG)
# ============================================================================

def encode_cur_dib(rgba_top_down: bytes, size: int) -> bytes:
    xor_buf = bytearray(size * size * 4)
    and_row_bytes = ((size + 31) // 32) * 4
    and_buf = bytearray(and_row_bytes * size)

    dst_idx = 0
    for y_bottom in range(size - 1, -1, -1):
        src_row_offset = y_bottom * size * 4
        and_row_offset = (size - 1 - y_bottom) * and_row_bytes
        for x in range(size):
            p = src_row_offset + x * 4
            r = rgba_top_down[p]
            g = rgba_top_down[p + 1]
            b = rgba_top_down[p + 2]
            a = rgba_top_down[p + 3]

            xor_buf[dst_idx] = b
            xor_buf[dst_idx + 1] = g
            xor_buf[dst_idx + 2] = r
            xor_buf[dst_idx + 3] = a
            dst_idx += 4

            if a == 0:
                byte_pos = and_row_offset + (x >> 3)
                bit_pos = 7 - (x & 7)
                and_buf[byte_pos] |= (1 << bit_pos)

    bi_size_image = len(xor_buf) + len(and_buf)
    bih = struct.pack(
        "<IIIHHIIIIII",
        40, size, size * 2, 1, 32, 0, bi_size_image, 0, 0, 0, 0,
    )
    return bih + bytes(xor_buf) + bytes(and_buf)


def build_cur_bytes(frames_by_size: List[Tuple[int, int, int, bytes]]) -> bytes:
    count = len(frames_by_size)
    header = struct.pack("<HHH", 0, 2, count)
    entries = bytearray()
    dib_blobs = []
    offset = 6 + count * 16

    for size, hx, hy, rgba in frames_by_size:
        dib = encode_cur_dib(rgba, size)
        b_width = 0 if size >= 256 else size
        b_height = 0 if size >= 256 else size
        entry = struct.pack(
            "<BBBBHHII",
            b_width, b_height, 0, 0, hx, hy, len(dib), offset,
        )
        entries.extend(entry)
        dib_blobs.append(dib)
        offset += len(dib)

    return header + bytes(entries) + b"".join(dib_blobs)


def build_ani_bytes(cur_frames: List[bytes], display_rate_jiffies: int = 3) -> bytes:
    n_frames = len(cur_frames)
    anih_data = struct.pack(
        "<IIIIIIIII",
        36, n_frames, n_frames, 0, 0, 0, 0, display_rate_jiffies, 0x01,
    )
    anih_chunk = b"anih" + struct.pack("<I", 36) + anih_data

    fram_payload = bytearray(b"fram")
    for cur_bin in cur_frames:
        size = len(cur_bin)
        fram_payload.extend(b"icon")
        fram_payload.extend(struct.pack("<I", size))
        fram_payload.extend(cur_bin)
        if size % 2 == 1:
            fram_payload.append(0)

    list_chunk = b"LIST" + struct.pack("<I", len(fram_payload)) + bytes(fram_payload)
    acon_payload = b"ACON" + anih_chunk + list_chunk
    return b"RIFF" + struct.pack("<I", len(acon_payload)) + acon_payload


def encode_png_bytes(rgba_bytes: bytes, width: int, height: int) -> bytes:
    def png_chunk(chunk_type: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(chunk_type + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + chunk_type + data + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    raw_scanlines = bytearray()
    row_stride = width * 4
    for y in range(height):
        raw_scanlines.append(0)
        raw_scanlines.extend(rgba_bytes[y * row_stride : (y + 1) * row_stride])

    idat = zlib.compress(bytes(raw_scanlines), level=9)
    return (
        b"\x89PNG\r\n\x1a\n"
        + png_chunk(b"IHDR", ihdr)
        + png_chunk(b"IDAT", idat)
        + png_chunk(b"IEND", b"")
    )


def save_png(filepath: str, rgba_bytes: bytes, width: int, height: int) -> None:
    with open(filepath, "wb") as f:
        f.write(encode_png_bytes(rgba_bytes, width, height))


def stitch_horizontal_strip(frames: List[bytes], cell_size: int) -> bytes:
    """Stitches N (cell_size x cell_size) RGBA frames into a horizontal strip (N*cell_size x cell_size)."""
    n = len(frames)
    strip_w = n * cell_size
    out = bytearray(strip_w * cell_size * 4)
    row_bytes = cell_size * 4
    strip_row_bytes = strip_w * 4
    for f_idx, frame in enumerate(frames):
        x_off = f_idx * row_bytes
        for y in range(cell_size):
            src_start = y * row_bytes
            dst_start = y * strip_row_bytes + x_off
            out[dst_start : dst_start + row_bytes] = frame[src_start : src_start + row_bytes]
    return bytes(out)


# ============================================================================
# 5. Catalog — ALL 17 ROLES ARE NOW ANIMATED (.ANI)!
# ============================================================================

CURSOR_SPECS = [
    # (col_idx, slug, filename, reg_key, cn_title, en_title, hotspot_32, is_animated, eval_factory)
    (1,  "normal",      "01_normal.ani",      "Arrow",       "正常选择",   "Normal Select",      (6, 6),   True, eval_normal),
    (2,  "working",     "03_working.ani",     "AppStarting", "后台运行",   "Working in BG",      (5, 6),   True, eval_working),
    (3,  "busy",        "04_busy.ani",        "Wait",        "忙 / 沙漏",  "Busy / Wait",        (16, 16), True, eval_busy),
    (4,  "help",        "02_help.ani",        "Help",        "帮助选择",   "Help Select",        (5, 6),   True, eval_help),
    (5,  "unavailable", "08_unavailable.ani", "No",          "不可用",     "Unavailable",        (5, 6),   True, eval_unavailable),
    (6,  "link",        "15_link.ani",        "Hand",        "链接手型",   "Link Select",        (11, 6),  True, eval_link),
    (7,  "pin",         "16_pin.ani",         "Pin",         "位置选择",   "Location Select",    (8, 6),   True, eval_pin),
    (8,  "person",      "17_person.ani",      "Person",      "个人选择",   "Person Select",      (8, 6),   True, eval_person),
    (9,  "handwriting", "07_handwriting.ani", "NWPen",       "手写输入",   "Handwriting",        (6, 6),   True, eval_handwriting),
    (10, "diagonal1",   "11_diagonal1.ani",   "SizeNWSE",    "对角线调整1","Diagonal Resize 1",  (16, 16), True, eval_diagonal1),
    (11, "vertical",    "09_vertical.ani",    "SizeNS",      "垂直调整",   "Vertical Resize",    (16, 16), True, eval_vertical),
    (12, "diagonal2",   "12_diagonal2.ani",   "SizeNESW",    "对角线调整2","Diagonal Resize 2",  (16, 16), True, eval_diagonal2),
    (13, "horizontal",  "10_horizontal.ani",  "SizeWE",      "水平调整",   "Horizontal Resize",  (16, 16), True, eval_horizontal),
    (14, "move",        "13_move.ani",        "SizeAll",     "四向移动",   "Move",               (16, 16), True, eval_move),
    (15, "alternate",   "14_alternate.ani",   "UpArrow",     "候选箭头",   "Alternate Select",   (16, 6),  True, eval_alternate),
    (16, "precision",   "05_precision.ani",   "Crosshair",   "精确选择",   "Precision Select",   (16, 16), True, eval_precision),
    (17, "text",        "06_text.ani",        "IBeam",       "文本选择",   "Text Select",        (16, 16), True, eval_text),
]

EXTENDED_CURSOR_SPECS = [
    # (col_idx, slug, filename, reg_key, cn_title, en_title, hotspot_32, is_animated, eval_factory)
    (18, "right_arrow",    "18_right_arrow.ani",    "ExtRightArrow",   "右上指向",   "Margin Right Arrow", (25, 6),  True, eval_right_arrow),
    (19, "col_resize",     "19_col_resize.ani",     "ExtColResize",    "列宽分隔",   "Column Resize",      (16, 16), True, eval_col_resize),
    (20, "row_resize",     "20_row_resize.ani",     "ExtRowResize",    "行高分隔",   "Row Resize",         (16, 16), True, eval_row_resize),
    (21, "vertical_text",  "21_vertical_text.ani",  "ExtVertText",     "竖排文字",   "Vertical Text",      (16, 16), True, eval_vertical_text),
    (22, "drag_move",      "22_drag_move.ani",      "ExtDragMove",     "拖放移动",   "Drag Move",          (5, 6),   True, eval_drag_move),
    (23, "drag_copy",      "23_drag_copy.ani",      "ExtDragCopy",     "拖放复制",   "Drag Copy",          (5, 6),   True, eval_drag_copy),
    (24, "drag_link",      "24_drag_link.ani",      "ExtDragLink",     "拖放链接",   "Drag Link",          (5, 6),   True, eval_drag_link),
    (25, "format_painter", "25_format_painter.ani", "ExtFormatPaint",  "格式刷",     "Format Painter",     (12, 16), True, eval_format_painter),
    (26, "cell_cross",     "26_cell_cross.ani",     "ExtCellCross",    "表格选格",   "Cell Cross",         (16, 16), True, eval_cell_cross),
    (27, "zoom_in",        "27_zoom_in.ani",        "ExtZoomIn",       "放大",       "Zoom In",            (13, 13), True, eval_zoom_in),
    (28, "zoom_out",       "28_zoom_out.ani",       "ExtZoomOut",      "缩小",       "Zoom Out",           (13, 13), True, eval_zoom_out),
    (29, "grab",           "29_grab.ani",           "ExtGrab",         "抓手",       "Grab Hand",          (16, 16), True, eval_grab),
    (30, "grabbing",       "30_grabbing.ani",       "ExtGrabbing",     "抓取中",     "Grabbing Hand",      (16, 16), True, eval_grabbing),
    (31, "select_down",       "31_select_down.ani",       "ExtSelectDown",      "选列向下",     "Select Column Down",    (16, 26), True, eval_select_down),
    (32, "select_right",      "32_select_right.ani",      "ExtSelectRight",     "选行向右",     "Select Row Right",      (26, 16), True, eval_select_right),
    (33, "hide_whitespace",   "33_hide_whitespace.ani",   "ExtHideWhitespace",  "隐藏空白",     "Hide Whitespace",       (16, 16), True, eval_hide_whitespace),
    (34, "show_whitespace",   "34_show_whitespace.ani",   "ExtShowWhitespace",  "显示空白",     "Show Whitespace",       (16, 16), True, eval_show_whitespace),
    (35, "select_left",       "35_select_left.ani",       "ExtSelectLeft",      "选行向左",     "Select Row Left",       (6, 16),  True, eval_select_left),
    (36, "rotate",            "36_rotate.ani",            "ExtRotate",          "旋转图形",     "Rotate Shape",          (16, 16), True, eval_rotate),
    (37, "eraser",            "37_eraser.ani",            "ExtEraser",          "橡皮擦",       "Eraser",                (10, 22), True, eval_eraser),
    (38, "crop",              "38_crop.ani",              "ExtCrop",            "图片裁剪",     "Crop Image",            (16, 16), True, eval_crop),
    (39, "hide_whitespace_h", "39_hide_whitespace_h.ani", "ExtHideWhitespaceH", "纵向隐藏空白", "Hide Whitespace Horiz", (16, 16), True, eval_hide_whitespace_h),
    (40, "show_whitespace_h", "40_show_whitespace_h.ani", "ExtShowWhitespaceH", "纵向显示空白", "Show Whitespace Horiz", (16, 16), True, eval_show_whitespace_h),
]


def write_install_inf(theme_dir: str, palette: ConceptPalette) -> None:
    by_reg = {spec[3]: spec[2] for spec in CURSOR_SPECS}
    win_scheme_order = [
        "Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam",
        "NWPen", "No", "SizeNS", "SizeWE", "SizeNWSE", "SizeNESW",
        "SizeAll", "UpArrow", "Hand", "Pin", "Person"
    ]
    ordered_files = [by_reg[k] for k in win_scheme_order]
    scheme_str = ",".join(f'"%10%\\%CUR_DIR%\\{fn}"' for fn in ordered_files)
    copy_list = "\n".join(f'"{fn}"' for fn in ordered_files)
    reg_lines = "\n".join(
        f'HKCU,"Control Panel\\Cursors","{k}",0x00020000,"%10%\\%CUR_DIR%\\{by_reg[k]}"'
        for k in win_scheme_order
    )

    inf_content = f"""; {palette.display_name} - Minimalist Fluid Cursor Suite (All 17 Animated .ANI)
; Right-click this file and select "Install" (安装)

[Version]
signature="$CHICAGO$"

[DefaultInstall]
CopyFiles = Scheme.Cur
AddReg    = Scheme.Reg, Current.Reg

[DestinationDirs]
Scheme.Cur = 10,"%CUR_DIR%"

[Scheme.Reg]
HKCU,"Control Panel\\Cursors\\Schemes","%SCHEME_NAME%",,"{scheme_str}"

[Current.Reg]
HKCU,"Control Panel\\Cursors",,0x00020000,"%SCHEME_NAME%"
{reg_lines}

[Scheme.Cur]
{copy_list}

[Strings]
CUR_DIR     = "Cursors\\{palette.name}"
SCHEME_NAME = "{palette.display_name}"
"""
    inf_path = os.path.join(theme_dir, "Install.inf")
    with open(inf_path, "wb") as f:
        f.write(b"\xff\xfe" + inf_content.replace("\n", "\r\n").encode("utf-16-le"))


def generate_all_themes(
    base_out_dir: str,
    palettes: List[ConceptPalette],
    specs=None,
    write_inf: bool = True,
) -> List[Tuple[ConceptPalette, List[bytes]]]:
    """
    Generates all 4 themes simultaneously in a single geometry pass so that
    8x8 supersampling SDF evaluations are shared across all palettes.
    Every .cur and .ani frame embeds 4 sizes: 32 / 40 / 48 / 64 (100% / 125% / 150% / 200%),
    with hotspots scaled proportionally and rounded.
    For 64px, unique frames are rendered at 2x sparser temporal step (every 2nd frame)
    and embedded in all 16 .ani frames to balance quality and generation/file overhead.
    """
    if specs is None:
        specs = CURSOR_SPECS
    n_pal = len(palettes)
    theme_dirs = []
    preview_dirs = []
    for p in palettes:
        td = os.path.join(base_out_dir, p.name)
        pd = os.path.join(td, "previews")
        os.makedirs(pd, exist_ok=True)
        theme_dirs.append(td)
        preview_dirs.append(pd)

    sizes = [32, 40, 48, 64]
    ani_frames_count = 16
    all_rows_strips: List[List[bytes]] = [[] for _ in range(n_pal)]
    total_roles = len(specs)

    for idx_i, (col_idx, slug, filename, reg_key, cn_title, en_title, (hx32, hy32), is_ani, eval_factory) in enumerate(specs, 1):
        shx32 = 16.0 + (hx32 - 16.0) * GLOBAL_SCALE
        shy32 = 16.0 + (hy32 - 16.0) * GLOBAL_SCALE

        cur_frames_by_pal: List[List[bytes]] = [[] for _ in range(n_pal)]
        frames_48_by_pal: List[List[bytes]] = [[] for _ in range(n_pal)]
        cached_64_rgba: List[bytes] = []

        for frame_idx in range(ani_frames_count):
            phase = frame_idx / float(ani_frames_count)
            eval_fn = eval_factory(phase)
            frames_by_size_per_pal: List[List[Tuple[int, int, int, bytes]]] = [[] for _ in range(n_pal)]

            for sz in sizes:
                scale_factor = sz / 32.0
                hx = int(round(shx32 * scale_factor))
                hy = int(round(shy32 * scale_factor))

                if sz == 64:
                    if frame_idx % 2 == 0 or not cached_64_rgba:
                        cached_64_rgba = render_concept_frame_multi(eval_fn, sz, palettes)
                    rgba_list = cached_64_rgba
                else:
                    rgba_list = render_concept_frame_multi(eval_fn, sz, palettes)

                for p_i in range(n_pal):
                    rgba = rgba_list[p_i]
                    frames_by_size_per_pal[p_i].append((sz, hx, hy, rgba))
                    if sz == 48:
                        frames_48_by_pal[p_i].append(rgba)

            for p_i in range(n_pal):
                cur_frames_by_pal[p_i].append(build_cur_bytes(frames_by_size_per_pal[p_i]))

        for p_i, p in enumerate(palettes):
            td = theme_dirs[p_i]
            pd = preview_dirs[p_i]
            cur_frames = cur_frames_by_pal[p_i]
            frames_48 = frames_48_by_pal[p_i]

            out_path = os.path.join(td, filename)
            ani_bytes = build_ani_bytes(cur_frames, display_rate_jiffies=3)
            with open(out_path, "wb") as f:
                f.write(ani_bytes)

            cur_fallback_path = os.path.join(td, filename.replace(".ani", ".cur"))
            with open(cur_fallback_path, "wb") as f:
                f.write(cur_frames[10])

            save_png(os.path.join(pd, f"{slug}.png"), frames_48[10], 48, 48)
            strip_rgba = stitch_horizontal_strip(frames_48, 48)
            save_png(os.path.join(pd, f"{slug}_strip.png"), strip_rgba, 48 * ani_frames_count, 48)
            all_rows_strips[p_i].append(strip_rgba)

        print(f"[OK] Rendered role {col_idx:02d} ({idx_i}/{total_roles} {slug}) across all {n_pal} themes (32/40/48/64px)", flush=True)

    if write_inf:
        for p_i, p in enumerate(palettes):
            write_install_inf(theme_dirs[p_i], p)
            print(f"[OK] Completed Theme: {p.name}")

    return [(palettes[i], all_rows_strips[i]) for i in range(n_pal)]


def generate_theme(base_out_dir: str, palette: ConceptPalette) -> Tuple[List[bytes], List[bytes]]:
    res = generate_all_themes(base_out_dir, [palette])
    return [], res[0][1]


def render_animated_svg_showcase(
    out_svg_path: str,
    all_rows_strips: List[Tuple[ConceptPalette, List[bytes]]],
    cell_size: int = 48,
    n_frames: int = 16,
) -> None:
    """
    Builds a self-contained animated SVG showcase where ALL 68 cursors (17x4)
    animate continuously using embedded PNG sprite strips and CSS steps() keyframes!
    """
    cols = 17
    rows = len(all_rows_strips)
    pad_x = 10
    pad_y = 16
    label_w = 80
    margin_x = 24
    margin_y = 26

    board_w = margin_x * 2 + label_w + cols * cell_size + (cols - 1) * pad_x
    board_h = margin_y * 2 + rows * cell_size + (rows - 1) * pad_y
    strip_w = cell_size * n_frames

    svg_lines = [
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {board_w} {board_h}" width="{board_w}" height="{board_h}">',
        '  <defs>',
        '    <linearGradient id="sageBg" x1="0%" y1="0%" x2="100%" y2="100%">',
        '      <stop offset="0%" stop-color="#b8d4a7"/>',
        '      <stop offset="55%" stop-color="#cfe2c2"/>',
        '      <stop offset="100%" stop-color="#a5c495"/>',
        '    </linearGradient>',
        f'    <clipPath id="cellClip"><rect x="0" y="0" width="{cell_size}" height="{cell_size}" rx="8"/></clipPath>',
        '    <style>',
        f'      @keyframes playStrip {{ from {{ transform: translateX(0px); }} to {{ transform: translateX(-{strip_w}px); }} }}',
        f'      .sprite {{ animation: playStrip 0.96s steps({n_frames}) infinite; image-rendering: auto; }}',
        '      .row-label { font-family: "Segoe UI", Inter, sans-serif; font-size: 13px; font-weight: 700; fill: #1e2820; }',
        '    </style>',
        '  </defs>',
        f'  <rect width="{board_w}" height="{board_h}" rx="20" fill="url(#sageBg)"/>',
    ]

    for r_idx, (palette, strips) in enumerate(all_rows_strips):
        oy = margin_y + r_idx * (cell_size + pad_y)
        svg_lines.append(
            f'  <text x="{margin_x + 4}" y="{oy + cell_size * 0.58:.1f}" class="row-label">{palette.label_short}</text>'
        )
        for c_idx, strip_rgba in enumerate(strips):
            ox = margin_x + label_w + c_idx * (cell_size + pad_x)
            png_bin = encode_png_bytes(strip_rgba, strip_w, cell_size)
            b64 = base64.b64encode(png_bin).decode("ascii")
            svg_lines.append(
                f'  <g transform="translate({ox},{oy})" clip-path="url(#cellClip)">'
                f'<image href="data:image/png;base64,{b64}" width="{strip_w}" height="{cell_size}" class="sprite"/>'
                f'</g>'
            )

    svg_lines.append('</svg>')
    with open(out_svg_path, "w", encoding="utf-8") as f:
        f.write("\n".join(svg_lines))


def build_palettes(dual_outline: bool = False) -> List[ConceptPalette]:
    """
    Constructs the 4 Concept palettes.
    By default (dual_outline=False):
      - halo_w = 0.0 (stroke is the outermost opaque layer; no outer white/fill halo leakage)
      - stroke_w = 1.30 (>= 1.2 in 32-grid coordinates, scaling proportionally with size)
      - shadow_alpha = 0.14 (<= 0.15 soft dark shadow, no white or fill color)
    If dual_outline=True (optional mode via --dual-outline):
      - Both inner stroke and outer halo ring are solid >= 1.2px pure-color rings.
    """
    hw_opt = 1.25 if dual_outline else 0.0
    sw_opt = 1.30
    return [
        ConceptPalette(
            name="Concept-Light",
            label_short="Light",
            display_name="极简流光 · 纯净白 (Concept Light)",
            fg_rgb1=(255, 255, 255),      # Pure crisp white
            fg_rgb2=(225, 241, 255),      # Light, soft sky-ice liquid wave
            bg_rgb=(210, 224, 242),       # Cool slate-ice badge
            liquid_rgb=(75, 162, 250),    # Vivid azure flowing sand
            glyph_rgb=(30, 34, 44),       # Dark charcoal badge icon
            stroke_rgb=(30, 34, 44),      # Dark charcoal outermost stroke
            halo_rgb=(255, 255, 255),     # Optional outer ring (only when dual_outline=True)
            shadow_alpha=0.14,
            halo_w=hw_opt,
            stroke_w=sw_opt,
        ),
        ConceptPalette(
            name="Concept-Dark",
            label_short="Dark",
            display_name="极简流光 · 曜石黑 (Concept Dark)",
            fg_rgb1=(22, 26, 34),         # Deep matte charcoal
            fg_rgb2=(46, 62, 88),         # Soft midnight-slate liquid wave
            bg_rgb=(72, 92, 124),         # Slate blue badge
            liquid_rgb=(85, 215, 255),    # Bright cyber cyan flowing sand
            glyph_rgb=(252, 254, 255),    # Crisp white badge icon
            stroke_rgb=(252, 254, 255),   # Crisp white outermost stroke
            halo_rgb=(22, 26, 34),        # Optional dark outer ring (only when dual_outline=True)
            shadow_alpha=0.14,
            halo_w=hw_opt,
            stroke_w=sw_opt,
        ),
        ConceptPalette(
            name="Concept-Mint",
            label_short="Mint",
            display_name="极简流光 · 薄荷绿 (Concept Mint)",
            fg_rgb1=(212, 244, 145),      # Jepri Mint green
            fg_rgb2=(176, 238, 198),      # Light, soft mint-aqua liquid wave
            bg_rgb=(236, 248, 216),       # Soft cream-mint badge
            liquid_rgb=(72, 205, 132),    # Emerald flowing sand
            glyph_rgb=(30, 34, 44),       # Dark charcoal badge icon
            stroke_rgb=(30, 34, 44),      # Dark charcoal outermost stroke
            halo_rgb=(255, 255, 255),     # Optional outer ring (only when dual_outline=True)
            shadow_alpha=0.14,
            halo_w=hw_opt,
            stroke_w=sw_opt,
        ),
        ConceptPalette(
            name="Concept-Yogurt",
            label_short="Yogurt",
            display_name="极简流光 · 冰川蓝 (Concept Yogurt)",
            fg_rgb1=(190, 232, 255),      # Jepri Yogurt sky blue
            fg_rgb2=(168, 208, 255),      # Light, soft periwinkle liquid wave
            bg_rgb=(232, 245, 255),       # Soft ice-blue badge
            liquid_rgb=(68, 165, 250),    # Azure flowing sand
            glyph_rgb=(30, 34, 44),       # Dark charcoal badge icon
            stroke_rgb=(30, 34, 44),      # Dark charcoal outermost stroke
            halo_rgb=(255, 255, 255),     # Optional outer ring (only when dual_outline=True)
            shadow_alpha=0.14,
            halo_w=hw_opt,
            stroke_w=sw_opt,
        ),
    ]


def main() -> None:
    import sys
    out_root = os.path.dirname(os.path.abspath(__file__))
    dual_outline = ("--dual-outline" in sys.argv)
    extended_only = ("--extended-only" in sys.argv)
    palettes = build_palettes(dual_outline=dual_outline)

    if extended_only:
        generate_all_themes(out_root, palettes, specs=EXTENDED_CURSOR_SPECS, write_inf=False)
        print("[OK] Rendered all 15 extended document-editing cursors across 4 themes!")
        return

    all_rows_strips = generate_all_themes(out_root, palettes, specs=CURSOR_SPECS, write_inf=True)
    generate_all_themes(out_root, palettes, specs=EXTENDED_CURSOR_SPECS, write_inf=False)

    svg_path = os.path.join(out_root, "concept3_animated.svg")
    render_animated_svg_showcase(svg_path, all_rows_strips, 48, 16)
    print(f"[OK] Rendered live animated SVG showcase -> {svg_path}")


if __name__ == "__main__":
    main()
