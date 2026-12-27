"""Vozes locais com Kokoro (Apache 2.0) e tempos de fala."""
import os
from dataclasses import dataclass, asdict
import numpy as np

RATE = 24000
GAP = 0.35
LEAD = 0.5
_engine = None


@dataclass
class Spoken:
    seat: str
    text: str
    phonemes: str
    start: float
    end: float


def engine():
    global _engine
    if _engine is None:
        from kokoro_onnx import Kokoro
        folder = os.environ.get("AMN_MODELS", "models")
        _engine = Kokoro(os.path.join(folder, "kokoro-v1.0.onnx"), os.path.join(folder, "voices-v1.0.bin"))
    return _engine


def trim(audio: np.ndarray) -> np.ndarray:
    """Corta o silêncio das pontas e iguala o volume entre vozes."""
    loud = np.where(np.abs(audio) > 0.01)[0]
    if len(loud) == 0:
        raise ValueError("A voz saiu em silêncio.")
    audio = audio[max(0, loud[0] - 600): loud[-1] + 1500]
    rms = np.sqrt((audio[np.abs(audio) > 0.01] ** 2).mean())
    return audio * (0.11 / rms)


def speak(lines: list[dict], voices: dict[str, str], language: str) -> tuple[np.ndarray, list[Spoken]]:
    code = {"pt": "pt-br", "en": "en-us", "es": "es"}.get(language, "pt-br")
    parts, spoken, clock = [np.zeros(int(LEAD * RATE), np.float32)], [], LEAD
    for line in lines:
        voice = voices[line["seat"]]
        audio, _ = engine().create(line["text"], voice=voice, speed=1.03, lang=code)
        audio = trim(audio.astype(np.float32))
        length = len(audio) / RATE
        spoken.append(Spoken(line["seat"], line["text"], engine().tokenizer.phonemize(line["text"], code), clock, clock + length))
        parts += [audio, np.zeros(int(GAP * RATE), np.float32)]
        clock += length + GAP
    return np.clip(np.concatenate(parts), -0.95, 0.95), spoken


def timings(spoken: list[Spoken]) -> list[dict]:
    return [asdict(s) for s in spoken]
