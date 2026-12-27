"""Realização automática: que plano se vê em cada momento. Só regras, sem IA."""
from dataclasses import dataclass, field

LONG_SHOT = 8.0


@dataclass
class Shot:
    kind: str            # wide, cuA, cuB, card, clip
    start: float
    end: float
    line: int
    heading: str = ""
    items: list = field(default_factory=list)
    clip: str = ""


def plan(lines: list[dict], spoken, duration: float) -> list[Shot]:
    shots, last = [], len(lines) - 1
    for i, (line, s) in enumerate(zip(lines, spoken)):
        start = 0.0 if i == 0 else s.start - 0.12
        end = duration if i == last else spoken[i + 1].start - 0.12
        close = "cu" + line["seat"]
        if line["visual"] == "Card":
            shots.append(Shot("card", start, end, i, line["heading"], line["items"][:4]))
            continue
        if line["visual"] == "Generative" and line.get("clip"):
            shots.append(Shot("clip", start, end, i, clip=line["clip"]))
            continue
        kind = "wide" if i in (0, last) or i % 4 == 3 else close
        if end - start > LONG_SHOT and i != last:
            # Uma fala longa muda de plano a meio, para a imagem não ficar parada.
            middle = start + (end - start) * 0.55
            shots += [Shot(kind, start, middle, i), Shot(close if kind == "wide" else "wide", middle, end, i)]
        else:
            shots.append(Shot(kind, start, end, i))
    return shots
