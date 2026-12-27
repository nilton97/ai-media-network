"""Legendas em SRT (YouTube) e WebVTT (pré-visualização no dashboard)."""
import textwrap


def clock(seconds: float, comma: bool) -> str:
    ms = round(seconds * 1000)
    text = f"{ms // 3600000:02d}:{ms // 60000 % 60:02d}:{ms // 1000 % 60:02d}.{ms % 1000:03d}"
    return text.replace(".", ",") if comma else text


def split(text: str, limit: int = 84) -> list[str]:
    """Divide falas longas em blocos de duas linhas, de preferência depois de pontuação."""
    if len(text) <= limit:
        return [text]
    spaces = [i for i, c in enumerate(text) if c == " "]
    if not spaces:
        return [text]
    cut = min(spaces, key=lambda i: abs(i - len(text) / 2) - (15 if text[i - 1] in ",.;:?!" else 0))
    return split(text[:cut], limit) + split(text[cut + 1:], limit)


def cues(spoken) -> list[tuple[float, float, str]]:
    result = []
    for s in spoken:
        pieces, total, at = split(s.text), sum(map(len, split(s.text))), s.start
        for p in pieces:
            end = at + (s.end - s.start) * len(p) / total
            result.append((at, end, "\n".join(textwrap.wrap(p, 44))))
            at = end
    return result


def srt(items) -> str:
    return "\n".join(f"{i}\n{clock(a, True)} --> {clock(b, True)}\n{t}\n" for i, (a, b, t) in enumerate(items, 1))


def vtt(items) -> str:
    return "WEBVTT\n\n" + "\n".join(f"{clock(a, False)} --> {clock(b, False)}\n{t}\n" for a, b, t in items)
