"""Fundo musical sintetizado pelo próprio projeto, sem amostras de terceiros."""
import numpy as np
from scipy.signal import butter, resample_poly, sosfilt

RATE = 48000
CHORDS = [[57, 64, 69, 72], [53, 60, 69, 72], [60, 64, 67, 74], [55, 62, 67, 71]]


def hertz(note: float) -> float:
    return 440 * 2 ** ((note - 69) / 12)


def mix(voice: np.ndarray, duration: float, seed: int = 0) -> np.ndarray:
    n = int(duration * RATE)
    voice = resample_poly(voice, 2, 1)
    voice = np.pad(voice, (0, max(0, n - len(voice))))[:n]
    music, bar, shift = np.zeros(n), 3.2, seed % 5 - 2
    for b in range(int(duration / bar) + 1):
        chord = [c + shift for c in CHORDS[(b + seed) % 4]]
        a = int(b * bar * RATE)
        e = min(n, a + int((bar + 1) * RATE))
        t = np.arange(e - a) / RATE
        shape = np.minimum(1, t / 0.8) * np.clip(bar + 1 - t, 0, 1)
        for note in chord:
            for d in (-0.06, 0.06):
                music[a:e] += 0.035 * shape * np.sin(2 * np.pi * hertz(note - 12 + d) * t)
            music[a:e] += 0.01 * shape * np.sin(4 * np.pi * hertz(note - 12) * t)
        for q in range(8):
            s = a + int(q * bar / 8 * RATE)
            g = min(n, s + int(0.7 * RATE))
            if s < n:
                y = np.arange(g - s) / RATE
                music[s:g] += 0.05 * np.exp(-y * 7) * np.sin(2 * np.pi * hertz(chord[(q * 3 + b) % 4] + 12) * y) * np.minimum(1, y / 0.004)
    music = sosfilt(butter(2, 3500, "low", fs=RATE, output="sos"), music)
    envelope = sosfilt(butter(1, 3, "low", fs=RATE, output="sos"), np.abs(voice))
    ducking = 1 - 0.55 * np.clip(envelope / 0.04, 0, 1)
    t = np.arange(n) / RATE
    out = (voice + music * ducking * 0.55) * np.minimum(1, t / 0.3) * np.clip((duration - t) / 0.9, 0, 1)
    return np.clip(out, -1, 1)
