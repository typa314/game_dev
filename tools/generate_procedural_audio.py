#!/usr/bin/env python3
"""
Generate playable, copyright-clean BGM and SE WAV assets for Project Tower Game.
All outputs are 44.1 kHz, 16-bit PCM WAV compatible with Unity WavLoader.cs.
"""
import hashlib
import json
import math
import os
import wave
from pathlib import Path
import numpy as np

SR = 44100


def note_freq(midi: float) -> float:
    return 440.0 * (2.0 ** ((midi - 69.0) / 12.0))


def write_wav_stereo(path: Path, left: np.ndarray, right: np.ndarray, sr: int = SR) -> dict:
    path.parent.mkdir(parents=True, exist_ok=True)
    peak = max(float(np.max(np.abs(left))), float(np.max(np.abs(right))), 1e-6)
    target_peak = 0.85
    scale = min(1.0, target_peak / peak) if peak > target_peak else (target_peak / peak if peak > 0.05 else 1.0)
    l = np.clip(left * scale, -1.0, 1.0)
    r = np.clip(right * scale, -1.0, 1.0)

    interleaved = np.empty(l.size * 2, dtype=np.int16)
    interleaved[0::2] = (l * 32767.0).astype(np.int16)
    interleaved[1::2] = (r * 32767.0).astype(np.int16)

    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(interleaved.tobytes())

    raw = path.read_bytes()
    return {
        "file": path.name,
        "bytes": len(raw),
        "duration_sec": round(l.size / sr, 3),
        "sample_rate": sr,
        "channels": 2,
        "bits_per_sample": 16,
        "sha256": hashlib.sha256(raw).hexdigest(),
    }


def adsr(n: int, a: float, d: float, s: float, r: float, sr: int = SR) -> np.ndarray:
    na = max(1, int(a * sr))
    nd = max(1, int(d * sr))
    nr = max(1, int(r * sr))
    env = np.zeros(n, dtype=np.float64)
    if na + nd + nr >= n:
        half = max(1, n // 3)
        env[:half] = np.linspace(0.0, 1.0, half, endpoint=False)
        env[half:] = np.linspace(1.0, 0.0, n - half)
        return env
    ns = n - na - nd - nr
    env[:na] = np.linspace(0.0, 1.0, na, endpoint=False)
    env[na:na + nd] = np.linspace(1.0, s, nd, endpoint=False)
    env[na + nd:na + nd + ns] = s
    env[na + nd + ns:] = np.linspace(s, 0.0, nr)
    return env


def add_wrapped(buf_l: np.ndarray, buf_r: np.ndarray, start: int, sig: np.ndarray, pan: float = 0.0):
    """Add mono signal into circular stereo buffer for seamless BGM looping."""
    n = buf_l.size
    m = sig.size
    gl = math.cos((pan + 1.0) * math.pi * 0.25)
    gr = math.sin((pan + 1.0) * math.pi * 0.25)
    idx = (start + np.arange(m)) % n
    np.add.at(buf_l, idx, sig * gl)
    np.add.at(buf_r, idx, sig * gr)


def add_linear(buf_l: np.ndarray, buf_r: np.ndarray, start: int, sig: np.ndarray, pan: float = 0.0):
    end = min(buf_l.size, start + sig.size)
    if start >= buf_l.size or end <= start:
        return
    seg = sig[:end - start]
    gl = math.cos((pan + 1.0) * math.pi * 0.25)
    gr = math.sin((pan + 1.0) * math.pi * 0.25)
    buf_l[start:end] += seg * gl
    buf_r[start:end] += seg * gr


def synth_piano(midi: float, dur: float, vel: float = 0.28) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    sig = (
        1.00 * np.sin(2 * math.pi * f * t)
        + 0.42 * np.sin(2 * math.pi * 2 * f * t) * np.exp(-3.2 * t)
        + 0.18 * np.sin(2 * math.pi * 3 * f * t) * np.exp(-5.5 * t)
        + 0.07 * np.sin(2 * math.pi * 4 * f * t) * np.exp(-8.0 * t)
    )
    decay = np.exp(-2.1 * t)
    env = adsr(n, 0.008, 0.12, 0.65, min(0.18, dur * 0.35))
    return sig * decay * env * vel


def synth_epiano(midi: float, dur: float, vel: float = 0.24) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    trem = 1.0 + 0.06 * np.sin(2 * math.pi * 4.5 * t)
    sig = (
        1.00 * np.sin(2 * math.pi * f * t)
        + 0.28 * np.sin(2 * math.pi * 2 * f * t) * np.exp(-4.0 * t)
        + 0.12 * np.sin(2 * math.pi * 7 * f * t) * np.exp(-16.0 * t)
    )
    env = adsr(n, 0.012, 0.2, 0.55, min(0.25, dur * 0.35))
    return sig * trem * env * vel


def synth_pad(midi: float, dur: float, vel: float = 0.10) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    sig = (
        0.5 * np.sin(2 * math.pi * f * 0.997 * t)
        + 0.5 * np.sin(2 * math.pi * f * 1.003 * t)
        + 0.22 * np.sin(2 * math.pi * 2 * f * t)
        + 0.08 * np.sin(2 * math.pi * 3 * f * t)
    )
    env = adsr(n, min(0.45, dur * 0.28), 0.2, 0.78, min(0.55, dur * 0.32))
    return sig * env * vel


def synth_lead(midi: float, dur: float, vel: float = 0.22, bright: float = 0.35) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    vib = 1.0 + 0.0035 * np.sin(2 * math.pi * 5.6 * t) * np.clip((t - 0.12) * 4.0, 0.0, 1.0)
    phase = 2 * math.pi * np.cumsum(f * vib) / SR
    sig = (
        1.0 * np.sin(phase)
        + bright * np.sin(2 * phase)
        + (bright * 0.5) * np.sin(3 * phase)
        + (bright * 0.22) * np.sin(4 * phase)
    )
    env = adsr(n, 0.015, 0.08, 0.75, min(0.12, dur * 0.3))
    return sig * env * vel


def synth_bass(midi: float, dur: float, vel: float = 0.32) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    sig = (
        1.0 * np.sin(2 * math.pi * f * t)
        + 0.45 * np.sin(2 * math.pi * 2 * f * t) * np.exp(-5.0 * t)
        + 0.16 * np.sin(2 * math.pi * 3 * f * t) * np.exp(-9.0 * t)
    )
    env = adsr(n, 0.006, 0.08, 0.65, min(0.08, dur * 0.25))
    return sig * env * vel


def synth_bell(midi: float, dur: float, vel: float = 0.16) -> np.ndarray:
    n = max(1, int(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    f = note_freq(midi)
    sig = (
        1.0 * np.sin(2 * math.pi * f * t) * np.exp(-3.2 * t)
        + 0.45 * np.sin(2 * math.pi * 2.0 * f * t) * np.exp(-5.0 * t)
        + 0.20 * np.sin(2 * math.pi * 3.0 * f * t) * np.exp(-7.5 * t)
    )
    env = adsr(n, 0.004, 0.05, 0.5, min(0.2, dur * 0.4))
    return sig * env * vel


def synth_kick(vel: float = 0.42) -> np.ndarray:
    dur = 0.22
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR
    freq = 48.0 + 110.0 * np.exp(-28.0 * t)
    phase = 2 * math.pi * np.cumsum(freq) / SR
    sig = np.sin(phase) * np.exp(-12.0 * t)
    return sig * vel


def synth_snare(vel: float = 0.22, seed: int = 1) -> np.ndarray:
    dur = 0.16
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(n)
    # simple moving-average highpass / bandpass feel
    smooth = np.convolve(noise, np.ones(5) / 5.0, mode="same")
    hp = noise - smooth * 0.6
    body = np.sin(2 * math.pi * 195.0 * t) * np.exp(-26.0 * t)
    sig = hp * np.exp(-18.0 * t) * 0.75 + body * 0.45
    return sig * vel


def synth_hat(vel: float = 0.10, seed: int = 2) -> np.ndarray:
    dur = 0.06
    n = int(dur * SR)
    t = np.arange(n, dtype=np.float64) / SR
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(n)
    hp = np.diff(noise, prepend=0.0)
    return hp * np.exp(-55.0 * t) * vel


def add_simple_reverb_loop(l: np.ndarray, r: np.ndarray, wet: float = 0.18):
    out_l = l.copy()
    out_r = r.copy()
    taps = [(int(0.037 * SR), 0.55), (int(0.071 * SR), 0.35), (int(0.113 * SR), 0.22)]
    for d, g in taps:
        out_l += np.roll(r, d) * g * wet
        out_r += np.roll(l, d) * g * wet
    return out_l, out_r


def generate_bgm_title():
    bpm = 92.0
    beat = 60.0 / bpm
    bars = 8
    total_sec = bars * 4 * beat
    n = int(round(total_sec * SR))
    l = np.zeros(n)
    r = np.zeros(n)
    # D major: D - A - Bm - F#m - G - D - Em - A
    chords = [
        [50, 57, 62, 66], [45, 52, 57, 61], [47, 54, 59, 62], [42, 49, 54, 57],
        [43, 50, 55, 59], [50, 57, 62, 66], [40, 47, 52, 55], [45, 52, 57, 61],
    ]
    melody = [
        (0, 74, 1.5), (1.5, 73, 0.5), (2, 71, 1.0), (3, 69, 1.0),
        (4, 73, 2.0), (6, 69, 1.0), (7, 71, 1.0),
        (8, 74, 1.5), (9.5, 76, 0.5), (10, 78, 1.5), (11.5, 76, 0.5),
        (12, 73, 3.0), (15, 71, 1.0),
        (16, 71, 1.5), (17.5, 74, 0.5), (18, 79, 1.5), (19.5, 78, 0.5),
        (20, 74, 2.0), (22, 73, 1.0), (23, 74, 1.0),
        (24, 76, 2.0), (26, 74, 1.0), (27, 71, 1.0),
        (28, 73, 3.0), (31, 69, 1.0),
    ]
    for bi, ch in enumerate(chords):
        bar_start = int(bi * 4 * beat * SR)
        for m in ch:
            add_wrapped(l, r, bar_start, synth_pad(m, 4.1 * beat, 0.085), pan=0.0)
        for step in range(8):
            note = ch[step % len(ch)] + (12 if step >= 4 else 0)
            st = int((bi * 4 + step * 0.5) * beat * SR)
            add_wrapped(l, r, st, synth_piano(note, 1.1 * beat, 0.14), pan=-0.25 if step % 2 == 0 else 0.25)
    for bt, m, d in melody:
        st = int(bt * beat * SR)
        add_wrapped(l, r, st, synth_bell(m, (d + 0.4) * beat, 0.18), pan=0.12)
        add_wrapped(l, r, st, synth_piano(m - 12, d * beat, 0.12), pan=-0.10)
    return add_simple_reverb_loop(l, r, 0.24)


def generate_bgm_lobby():
    bpm = 108.0
    beat = 60.0 / bpm
    bars = 8
    n = int(round(bars * 4 * beat * SR))
    l = np.zeros(n)
    r = np.zeros(n)
    # C - G - Am - Em - F - C - Dm7 - G
    chords = [
        [48, 55, 60, 64], [43, 50, 55, 59], [45, 52, 57, 60], [40, 47, 52, 55],
        [41, 48, 53, 57], [48, 55, 60, 64], [50, 57, 60, 65], [43, 50, 55, 59],
    ]
    melody = [
        (0, 72, 1.0), (1, 74, 0.5), (1.5, 76, 1.5), (3, 72, 1.0),
        (4, 71, 1.0), (5, 74, 1.0), (6, 79, 1.5), (7.5, 76, 0.5),
        (8, 72, 1.5), (9.5, 71, 0.5), (10, 69, 1.0), (11, 72, 1.0),
        (12, 71, 2.0), (14, 67, 2.0),
        (16, 69, 1.0), (17, 72, 1.0), (18, 77, 1.5), (19.5, 76, 0.5),
        (20, 72, 1.5), (21.5, 74, 0.5), (22, 76, 2.0),
        (24, 74, 1.0), (25, 72, 0.5), (25.5, 74, 1.0), (26.5, 76, 1.5),
        (28, 74, 2.5), (30.5, 71, 1.5),
    ]
    for bi, ch in enumerate(chords):
        root = ch[0]
        for b in range(4):
            st = int((bi * 4 + b) * beat * SR)
            if b in (0, 2):
                add_wrapped(l, r, st, synth_bass(root - 12, 1.8 * beat, 0.22), pan=0.0)
                add_wrapped(l, r, st, synth_kick(0.20), pan=0.0)
            else:
                add_wrapped(l, r, st, synth_hat(0.06, seed=bi * 10 + b), pan=0.2)
            for m in ch[1:]:
                add_wrapped(l, r, st, synth_piano(m, 0.9 * beat, 0.10), pan=-0.2)
        add_wrapped(l, r, int(bi * 4 * beat * SR), synth_pad(ch[2], 4.0 * beat, 0.06), pan=0.0)
    for bt, m, d in melody:
        st = int(bt * beat * SR)
        add_wrapped(l, r, st, synth_piano(m, (d + 0.2) * beat, 0.22), pan=0.15)
        add_wrapped(l, r, st, synth_bell(m + 12, d * beat, 0.07), pan=-0.18)
    return add_simple_reverb_loop(l, r, 0.18)


def generate_bgm_cafe():
    bpm = 86.0
    beat = 60.0 / bpm
    bars = 8
    n = int(round(bars * 4 * beat * SR))
    l = np.zeros(n)
    r = np.zeros(n)
    # Fmaj7 - Dm7 - Gm7 - C9 x2
    chords = [
        [53, 57, 60, 64], [50, 53, 57, 60], [55, 58, 62, 65], [48, 52, 58, 62],
        [53, 57, 60, 64], [50, 53, 57, 60], [55, 58, 62, 65], [48, 55, 58, 62],
    ]
    melody = [
        (0.5, 69, 1.0), (1.5, 72, 1.5), (3.0, 74, 1.0),
        (4.5, 72, 1.0), (5.5, 69, 1.5), (7.0, 65, 1.0),
        (8.5, 67, 1.0), (9.5, 70, 1.5), (11.0, 72, 1.0),
        (12.0, 70, 1.5), (13.5, 69, 1.0), (14.5, 67, 1.5),
        (16.5, 72, 1.0), (17.5, 76, 1.5), (19.0, 74, 1.0),
        (20.5, 72, 1.0), (21.5, 69, 2.0),
        (24.5, 70, 1.0), (25.5, 74, 1.5), (27.0, 72, 1.0),
        (28.0, 69, 2.5), (30.5, 67, 1.5),
    ]
    for bi, ch in enumerate(chords):
        for off in (0.0, 1.5, 2.5):
            st = int((bi * 4 + off) * beat * SR)
            for m in ch:
                add_wrapped(l, r, st, synth_epiano(m, 1.2 * beat, 0.095), pan=-0.22)
        for b in range(4):
            st = int((bi * 4 + b) * beat * SR)
            walk = ch[0] - 12 + [0, 2, 4, 7][b]
            add_wrapped(l, r, st, synth_bass(walk, 0.9 * beat, 0.22), pan=0.0)
            if b in (1, 3):
                add_wrapped(l, r, st, synth_hat(0.05, seed=100 + bi * 4 + b), pan=0.28)
    for bt, m, d in melody:
        st = int(bt * beat * SR)
        add_wrapped(l, r, st, synth_epiano(m, (d + 0.3) * beat, 0.22), pan=0.18)
    return add_simple_reverb_loop(l, r, 0.20)


def generate_bgm_battle(boss: bool = False):
    bpm = 148.0 if boss else 136.0
    beat = 60.0 / bpm
    bars = 8
    n = int(round(bars * 4 * beat * SR))
    l = np.zeros(n)
    r = np.zeros(n)
    if not boss:
        # Am - F - C - G - Am - F - Dm - E
        roots = [45, 41, 48, 43, 45, 41, 50, 40]
        chords = [
            [57, 60, 64], [53, 57, 60], [60, 64, 67], [55, 59, 62],
            [57, 60, 64], [53, 57, 60], [50, 53, 57], [52, 56, 59],
        ]
        melody = [
            (0, 69, 0.75), (0.75, 72, 0.75), (1.5, 76, 1.0), (2.5, 74, 0.5), (3, 72, 1.0),
            (4, 69, 1.0), (5, 72, 1.0), (6, 77, 1.5), (7.5, 76, 0.5),
            (8, 72, 1.0), (9, 76, 1.0), (10, 79, 1.5), (11.5, 76, 0.5),
            (12, 74, 2.0), (14, 71, 1.0), (15, 74, 1.0),
            (16, 76, 1.0), (17, 79, 0.5), (17.5, 81, 1.5), (19, 79, 1.0),
            (20, 77, 1.0), (21, 76, 1.0), (22, 72, 1.5), (23.5, 74, 0.5),
            (24, 74, 1.0), (25, 77, 1.0), (26, 76, 1.0), (27, 74, 1.0),
            (28, 76, 2.5), (30.5, 71, 1.5),
        ]
    else:
        # Dm - Bb - Gm - A - Dm - C - Bb - A
        roots = [38, 46, 43, 45, 38, 48, 46, 45]
        chords = [
            [50, 53, 57], [58, 62, 65], [55, 58, 62], [57, 61, 64],
            [50, 53, 57], [60, 64, 67], [58, 62, 65], [57, 61, 64],
        ]
        melody = [
            (0, 74, 0.5), (0.5, 74, 0.5), (1, 77, 1.0), (2, 81, 1.0), (3, 79, 1.0),
            (4, 77, 1.0), (5, 74, 0.5), (5.5, 77, 1.0), (6.5, 79, 1.5),
            (8, 79, 0.75), (8.75, 82, 0.75), (9.5, 81, 1.0), (10.5, 77, 1.5),
            (12, 76, 1.5), (13.5, 73, 1.0), (14.5, 76, 1.5),
            (16, 74, 0.75), (16.75, 77, 0.75), (17.5, 81, 1.5), (19, 82, 1.0),
            (20, 84, 1.5), (21.5, 82, 0.5), (22, 81, 1.0), (23, 79, 1.0),
            (24, 77, 1.0), (25, 79, 1.0), (26, 81, 1.0), (27, 77, 1.0),
            (28, 76, 2.0), (30, 81, 1.0), (31, 76, 1.0),
        ]

    for bi in range(bars):
        root = roots[bi]
        ch = chords[bi]
        add_wrapped(l, r, int(bi * 4 * beat * SR), synth_pad(ch[1], 4.0 * beat, 0.08), pan=0.0)
        for eighth in range(8):
            st = int((bi * 4 + eighth * 0.5) * beat * SR)
            bnote = root + (12 if eighth % 2 == 1 else 0)
            add_wrapped(l, r, st, synth_bass(bnote, 0.45 * beat, 0.28), pan=0.0)
            arp = ch[eighth % 3] + (12 if boss and eighth % 4 == 3 else 0)
            add_wrapped(l, r, st, synth_piano(arp, 0.42 * beat, 0.11), pan=-0.35 if eighth % 2 == 0 else 0.35)
            add_wrapped(l, r, st, synth_hat(0.08 if eighth % 2 == 1 else 0.05, seed=bi * 20 + eighth), pan=0.25)
        for b in range(4):
            st = int((bi * 4 + b) * beat * SR)
            if b in (0, 2) or (boss and b == 3):
                add_wrapped(l, r, st, synth_kick(0.38 if boss else 0.34), pan=0.0)
            if b in (1, 3):
                add_wrapped(l, r, st, synth_snare(0.24, seed=bi * 10 + b), pan=-0.08)
    for bt, m, d in melody:
        st = int(bt * beat * SR)
        add_wrapped(l, r, st, synth_lead(m, d * beat, 0.23, bright=0.45 if boss else 0.32), pan=0.10)
    return add_simple_reverb_loop(l, r, 0.15)


def generate_bgm_story_calm():
    bpm = 78.0
    beat = 60.0 / bpm
    bars = 8
    n = int(round(bars * 4 * beat * SR))
    l = np.zeros(n)
    r = np.zeros(n)
    # G - D/F# - Em - Bm - C - G - Am7 - D
    chords = [
        [43, 50, 55, 59], [42, 50, 54, 57], [40, 47, 52, 55], [47, 54, 59, 62],
        [48, 55, 60, 64], [43, 50, 55, 59], [45, 52, 55, 60], [50, 54, 57, 62],
    ]
    melody = [
        (0, 71, 1.5), (1.5, 74, 0.5), (2, 76, 2.0),
        (4, 74, 2.0), (6, 69, 2.0),
        (8, 71, 1.5), (9.5, 72, 0.5), (10, 74, 1.5), (11.5, 71, 0.5),
        (12, 66, 3.0), (15, 67, 1.0),
        (16, 67, 1.5), (17.5, 71, 0.5), (18, 76, 2.0),
        (20, 74, 2.0), (22, 71, 2.0),
        (24, 72, 1.5), (25.5, 71, 0.5), (26, 69, 2.0),
        (28, 69, 3.5),
    ]
    for bi, ch in enumerate(chords):
        add_wrapped(l, r, int(bi * 4 * beat * SR), synth_pad(ch[2], 4.2 * beat, 0.065), pan=0.0)
        for step in range(4):
            st = int((bi * 4 + step) * beat * SR)
            add_wrapped(l, r, st, synth_piano(ch[step % len(ch)], 1.6 * beat, 0.13), pan=-0.18)
    for bt, m, d in melody:
        st = int(bt * beat * SR)
        add_wrapped(l, r, st, synth_piano(m, (d + 0.5) * beat, 0.22), pan=0.12)
    return add_simple_reverb_loop(l, r, 0.24)


def make_se_buf(dur: float):
    n = int(dur * SR)
    return np.zeros(n), np.zeros(n), np.arange(n, dtype=np.float64) / SR


def generate_all_se():
    se = {}

    # 1. battle_start: war drum + heroic fifth horn
    l, r, t = make_se_buf(0.95)
    add_linear(l, r, 0, synth_kick(0.75))
    add_linear(l, r, int(0.14 * SR), synth_kick(0.65))
    add_linear(l, r, int(0.12 * SR), synth_lead(62, 0.25, 0.35, 0.5), -0.15)
    add_linear(l, r, int(0.28 * SR), synth_lead(69, 0.55, 0.42, 0.55), 0.15)
    add_linear(l, r, int(0.28 * SR), synth_lead(74, 0.55, 0.30, 0.45), 0.0)
    se["battle_start"] = (l, r)

    # 2. battle_deploy: crisp ascending summon chime
    l, r, t = make_se_buf(0.36)
    for i, m in enumerate([64, 71, 76]):
        add_linear(l, r, int(i * 0.045 * SR), synth_bell(m, 0.24, 0.36), (i - 1) * 0.2)
    se["battle_deploy"] = (l, r)

    # 3. battle_skill: dramatic sweep + bright chord burst
    l, r, t = make_se_buf(0.80)
    freq = 260.0 * (4.5 ** np.clip(t / 0.26, 0.0, 1.0))
    sweep = np.sin(2 * math.pi * np.cumsum(freq) / SR) * np.exp(-5.0 * t) * 0.32
    l += sweep
    r += sweep
    for idx, m in enumerate([69, 73, 76, 81, 85]):
        add_linear(l, r, int(0.10 * SR), synth_bell(m, 0.65, 0.24), (idx - 2) * 0.2)
    add_linear(l, r, int(0.10 * SR), synth_kick(0.5))
    se["battle_skill"] = (l, r)

    # 4. battle_alert: tactical double pulse
    l, r, t = make_se_buf(0.45)
    for st_s in (0.0, 0.19):
        sig = synth_lead(79, 0.13, 0.32, 0.4) + synth_lead(74, 0.13, 0.22, 0.3)
        add_linear(l, r, int(st_s * SR), sig, 0.0)
    se["battle_alert"] = (l, r)

    # 5. battle_win: triumphant fanfare
    l, r, t = make_se_buf(1.55)
    notes = [(0.0, 60, 0.18), (0.16, 64, 0.18), (0.32, 67, 0.18), (0.48, 72, 0.95)]
    for st_s, m, d in notes:
        add_linear(l, r, int(st_s * SR), synth_lead(m, d, 0.34, 0.45), 0.1)
        add_linear(l, r, int(st_s * SR), synth_bell(m + 12, d, 0.18), -0.15)
    for m in [60, 64, 67]:
        add_linear(l, r, int(0.48 * SR), synth_pad(m, 0.95, 0.16), 0.0)
    se["battle_win"] = (l, r)

    # 6. battle_lose: solemn descending minor cadence
    l, r, t = make_se_buf(1.20)
    for st_s, m, d in [(0.0, 64, 0.32), (0.28, 60, 0.32), (0.56, 57, 0.58)]:
        add_linear(l, r, int(st_s * SR), synth_piano(m, d, 0.36), 0.0)
        add_linear(l, r, int(st_s * SR), synth_pad(m - 12, d, 0.18), 0.0)
    se["battle_lose"] = (l, r)

    # 7. battle_hit: snappy impact punch + slash transient
    l, r, t = make_se_buf(0.14)
    add_linear(l, r, 0, synth_kick(0.45)[:int(0.12 * SR)])
    add_linear(l, r, 0, synth_snare(0.32, seed=77)[:int(0.12 * SR)])
    se["battle_hit"] = (l, r)

    # 8. battle_cannon: charge + heavy beam boom
    l, r, t = make_se_buf(0.68)
    f = 180.0 + 900.0 * np.exp(-9.0 * t)
    beam = np.sin(2 * math.pi * np.cumsum(f) / SR) * np.exp(-4.5 * t) * 0.45
    rng = np.random.default_rng(99)
    boom = rng.standard_normal(t.size) * np.exp(-8.5 * t) * 0.25
    l += beam + boom
    r += beam + boom
    add_linear(l, r, 0, synth_kick(0.70))
    se["battle_cannon"] = (l, r)

    # 9. battle_upgrade: crisp power-up triad
    l, r, t = make_se_buf(0.42)
    for i, m in enumerate([67, 71, 74, 79]):
        add_linear(l, r, int(i * 0.055 * SR), synth_bell(m, 0.22, 0.30), (i - 1.5) * 0.15)
    se["battle_upgrade"] = (l, r)

    # 10. ui_click: soft crisp click
    l, r, t = make_se_buf(0.06)
    sig = np.sin(2 * math.pi * 1180.0 * t) * np.exp(-95.0 * t) * 0.45
    sig += np.sin(2 * math.pi * 2360.0 * t) * np.exp(-140.0 * t) * 0.20
    l += sig
    r += sig
    se["ui_click"] = (l, r)

    # 11. ui_confirm: bright two-note chime
    l, r, t = make_se_buf(0.26)
    add_linear(l, r, 0, synth_bell(76, 0.14, 0.32), -0.1)
    add_linear(l, r, int(0.065 * SR), synth_bell(83, 0.18, 0.36), 0.1)
    se["ui_confirm"] = (l, r)

    # 12. ui_cancel: gentle downward tone
    l, r, t = make_se_buf(0.20)
    add_linear(l, r, 0, synth_bell(71, 0.10, 0.26), 0.08)
    add_linear(l, r, int(0.055 * SR), synth_bell(64, 0.14, 0.24), -0.08)
    se["ui_cancel"] = (l, r)

    # 13. gacha_pull: sparkling starlight arpeggio
    l, r, t = make_se_buf(0.95)
    for i, m in enumerate([64, 68, 71, 76, 80, 83, 88]):
        add_linear(l, r, int(i * 0.065 * SR), synth_bell(m, 0.55, 0.26), (i - 3) * 0.18)
    se["gacha_pull"] = (l, r)

    return se


def main():
    root = Path(__file__).resolve().parent.parent
    audio_root = root / "client" / "Assets" / "StreamingAssets" / "Audio"
    bgm_dir = audio_root / "Bgm"
    se_dir = audio_root / "SE"

    manifest = {
        "generator": "tools/generate_procedural_audio.py",
        "license": "In-house procedural synthesis (project-owned, copyright-clean)",
        "bgm": [],
        "se": [],
    }

    bgm_tracks = [
        ("title_01", generate_bgm_title),
        ("lobby_01", generate_bgm_lobby),
        ("cafe", generate_bgm_cafe),
        ("battle_01", lambda: generate_bgm_battle(boss=False)),
        ("battle_02", lambda: generate_bgm_battle(boss=True)),
        ("story_calm", generate_bgm_story_calm),
    ]
    for name, fn in bgm_tracks:
        l, r = fn()
        info = write_wav_stereo(bgm_dir / f"{name}.wav", l, r)
        info["key"] = f"bgm/{name}"
        manifest["bgm"].append(info)
        print(f"[BGM] {info['key']} -> {info['duration_sec']}s ({info['bytes']:,} bytes)")

    for name, (l, r) in generate_all_se().items():
        info = write_wav_stereo(se_dir / f"{name}.wav", l, r)
        info["key"] = f"se/{name}"
        manifest["se"].append(info)
        print(f"[SE ] {info['key']} -> {info['duration_sec']}s ({info['bytes']:,} bytes)")

    manifest_path = audio_root / "audio_manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[MANIFEST] Written {manifest_path} (bgm={len(manifest['bgm'])}, se={len(manifest['se'])})")


if __name__ == "__main__":
    main()
