"""Compõe cada fotograma a partir das camadas 3D e codifica o vídeo. As camadas só são renderizadas uma vez por tema."""
import json
import math
import os
import subprocess

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

W, H, FPS = 1920, 1080, 30
OUTRO = 2.6

VISEMES = {}
for _chars, _v in (("mbp", 0), ("nŋɲʎrʁxdtszlkɡhɹɾjðθʃʒɨ", 1), ("fv", 5), ("iɪeɛᵻy", 2), ("aæɑʌɐə", 3), ("oɔuʊwɒɜɚ", 4)):
    for _c in _chars:
        VISEMES[_c] = _v
VOWELS = "yiɪeɛaæɑʌɐəoɔuʊɒɜɚᵻ"


def smooth(x: float) -> float:
    return 0.0 if x <= 0 else 1.0 if x >= 1 else x * x * (3 - 2 * x)


def font(size: int, weight: str = "SemiBold"):
    folder = os.environ.get("AMN_FONTS", "/usr/share/fonts/opentype/inter")
    for name in (f"{folder}/Inter-{weight}.otf", f"{folder}/Inter-{weight}.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"):
        if os.path.exists(name):
            return ImageFont.truetype(name, size)
    raise FileNotFoundError("Falta a fonte Inter ou DejaVu.")


def card(width: int, height: int, draw) -> np.ndarray:
    image = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    draw(ImageDraw.Draw(image))
    out = np.array(image)[..., [2, 1, 0, 3]].astype(np.float32)
    out[..., :3] *= out[..., 3:] / 255
    return out.astype(np.uint8)


def label(text: str, size: int, weight: str = "Bold", color=(255, 255, 255, 255), limit: int = 0) -> np.ndarray:
    f = font(size, weight)
    lines, current = [], ""
    for word in text.split():
        attempt = f"{current} {word}".strip()
        if limit and current and f.getlength(attempt) > limit:
            lines.append(current)
            current = word
        else:
            current = attempt
    lines.append(current)
    step = int(size * 1.25)
    width = int(max(f.getlength(x) for x in lines)) + 20
    return card(width, step * len(lines) + size // 3, lambda d: [d.text((10, step * i + step / 2), x, font=f, fill=color, anchor="lm") for i, x in enumerate(lines)])


def fade(image: np.ndarray, k: float) -> np.ndarray:
    return image if k >= 1 else cv2.convertScaleAbs(image, alpha=max(0.0, k))


def put(frame, image, x: float, y: float, rotation: float = 0, pivot=None):
    h, w = image.shape[:2]
    fx, fy = x - math.floor(x), y - math.floor(y)
    if fx or fy or rotation:
        m = cv2.getRotationMatrix2D(pivot or (w / 2, h / 2), rotation, 1)
        m[0, 2] += fx
        m[1, 2] += fy
        image = cv2.warpAffine(image, m, (w, h), flags=cv2.INTER_LINEAR)
    x, y = math.floor(x), math.floor(y)
    x0, y0, x1, y1 = max(0, x), max(0, y), min(W, x + w), min(H, y + h)
    if x1 <= x0 or y1 <= y0:
        return
    part, region = image[y0 - y:y1 - y, x0 - x:x1 - x], frame[y0:y1, x0:x1]
    inverse = cv2.cvtColor(255 - part[..., 3], cv2.COLOR_GRAY2BGR)
    region[:] = cv2.add(cv2.multiply(region, inverse, scale=1 / 255), part[..., :3])


class Film:
    def __init__(self, layers: str, theme: dict, plan: dict, spoken, shots, voice: np.ndarray, rate: int):
        self.folder, self.plan, self.spoken, self.shots = layers, plan, spoken, shots
        self.box = json.load(open(f"{layers}/box.json"))
        self.duration = spoken[-1].end + 0.8 + OUTRO
        self.frames = int(self.duration * FPS)
        self.names = {s["seat"]: s["name"] for s in plan["speakers"]}
        self.cache, self.labels, self.clips = {}, {}, {}
        self.colors = {"A": self.glow(theme["a"]), "B": self.glow(theme["b"])}
        self.backdrop = self.make_backdrop(theme["wall"])
        step = rate / FPS
        self.energy = np.array([np.sqrt((voice[int(i * step):int((i + 1) * step)] ** 2).mean()) if int(i * step) < len(voice) else 0 for i in range(self.frames + 1)])
        self.mouths = self.lip_sync()
        self.gaze, self.talk, self.blinks = self.acting()

    @staticmethod
    def glow(side):
        return tuple(int(255 * min(1, 0.15 + 0.85 * c)) for c in side["glow"]) + (255,)

    @staticmethod
    def make_backdrop(wall):
        base = np.array([wall[2], wall[1], wall[0]]) * 255
        ramp = np.linspace(1.5, 3.0, H)[:, None, None]
        return np.clip(base[None, None] * ramp + 8, 0, 255).astype(np.uint8).repeat(W, axis=1)

    def layer(self, name):
        if name not in self.cache:
            image = cv2.imread(f"{self.folder}/{name}.webp", -1)
            if image is None:
                raise FileNotFoundError(f"Falta a camada {name}.")
            if image.shape[2] == 4:
                pixels = image.astype(np.float32)
                pixels[..., :3] *= pixels[..., 3:] / 255
                image = pixels.astype(np.uint8)
            self.cache[name] = (image, self.box[name])
        return self.cache[name]

    def text(self, *key):
        if key not in self.labels:
            self.labels[key] = label(*key)
        return self.labels[key]

    def lip_sync(self):
        """O relógio dos fonemas só avança enquanto há voz. É uma aproximação: o modelo de voz não dá tempos exatos."""
        mouths = [(None, 0)] * self.frames
        for s in self.spoken:
            sounds = [c for c in s.phonemes if c in VISEMES or c in ",.?!"]
            if not sounds:
                continue
            first, last = int(s.start * FPS), min(int(s.end * FPS), self.frames)
            weights = np.cumsum([1.7 if c in VOWELS else 2.6 if c in ",.?!" else 1 for c in sounds])
            weights = weights / weights[-1]
            energy = np.minimum(self.energy[first:last], 0.05) + 0.004
            clock = np.cumsum(energy) / energy.sum()
            for f in range(first, last):
                sound = sounds[min(len(sounds) - 1, int(np.searchsorted(weights, clock[f - first])))]
                mouths[f] = (s.seat, 0 if self.energy[f] < 0.012 else VISEMES.get(sound, 0))
        return [mouths[f - 1] if f % 2 and mouths[f][0] == mouths[f - 1][0] else mouths[f] for f in range(self.frames)]

    def acting(self):
        gaze, talk, blinks = {}, {}, {}
        random = np.random.RandomState(3)
        for seat in "AB":
            g, k, value, level = np.zeros(self.frames), np.zeros(self.frames), 7.4, 0.0
            for f in range(self.frames):
                t = f / FPS
                current = next((s for s in reversed(self.spoken) if s.start - 0.12 <= t), self.spoken[0])
                if t > self.spoken[-1].end + 0.25:
                    target = 1.0
                elif current.seat == seat:
                    target = 2.2 if int((t - current.start + 0.4) / 1.9) % 2 == 0 else 5.6
                else:
                    target = 7.4
                value += (target - value) * 0.17
                level += ((1 if self.mouths[f][0] == seat else 0) - level) * 0.14
                g[f], k[f] = value, level
            closed, t = set(), 1.2 + random.rand()
            while t < self.duration:
                closed |= set(range(int(t * FPS), int(t * FPS) + 4))
                t += 2.1 + 2.4 * random.rand()
            gaze[seat], talk[seat], blinks[seat] = g, k, closed
        return gaze, talk, blinks

    def person(self, frame, shot, seat, f):
        t, scale, phase, talking = f / FPS, 1 if shot == "wide" else 1.75, 0 if seat == "A" else 1.7, self.talk[seat][f]
        bob = math.sin(t * 1.7 + phase) * 3.2 * scale
        body, b = self.layer(f"{shot}_{seat}_body")
        put(frame, body, b[0], b[1] + bob * 0.45)
        turn = min(8, max(0, int(round(self.gaze[seat][f]))))
        dy = bob + talking * (math.sin(t * 5.3 + phase) * 3.4 + math.sin(t * 3.1) * 2.2) * scale
        dx = math.sin(t * 1.1 + phase) * 2.4 * scale
        rotation = math.sin(t * 0.9 + phase) * 1.3 + talking * math.sin(t * 2.7 + phase) * 2
        speaker, mouth = self.mouths[f]
        for part in ("head", "ec" if f in self.blinks[seat] else "eo", f"m{mouth if speaker == seat else 0}"):
            image, b = self.layer(f"{shot}_{seat}_y{turn}_{part}")
            put(frame, image, b[0] + dx, b[1] + dy, rotation, (image.shape[1] / 2, image.shape[0] * 0.8))
        for i, side in ((0, -1), (1, 1)):
            power = talking * (1 if (i == 0) == (math.sin(t * 0.8 + phase) > 0) else 0.45)
            image, b = self.layer(f"{shot}_{seat}_hand{i}")
            put(frame, image, b[0] + side * power * (8 + 6 * math.sin(t * 2.3 + i)) * scale,
                b[1] + math.sin(t * 1.9 + i * 1.3 + phase) * 3.5 * scale - power * (20 + 13 * math.sin(t * 3.4 + i * 0.8)) * scale, side * power * (-9 + 9 * math.sin(t * 3.7 + i)))

    def studio(self, shot, f, elapsed):
        frame = self.layer(f"{shot}_plate")[0][..., :3].copy()
        for seat in ("AB" if shot == "wide" else shot[-1]):
            self.person(frame, shot, seat, f)
        desk, b = self.layer(f"{shot}_desk")
        put(frame, desk, b[0], b[1])
        zoom = 1 + (0.006 * min(elapsed, 9))
        return cv2.warpAffine(frame, cv2.getRotationMatrix2D((W / 2, H * 0.44), 0, zoom), (W, H), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REFLECT)

    def board(self, shot, elapsed):
        frame, seat = self.backdrop.copy(), self.spoken[shot.line].seat
        title = self.text(shot.heading, 84, "Bold", (255, 255, 255, 255), 1560)
        heights = [title.shape[0]] + [self.text(item, 54, "SemiBold", (232, 236, 250, 255), 1480).shape[0] + 28 for item in shot.items]
        y = max(150, (H - sum(heights) - 40) // 2)
        k = smooth(elapsed / 0.35)
        put(frame, fade(title, k), 170, y + 26 * (1 - k))
        y += title.shape[0] + 40
        pace = min(1.1, (shot.end - shot.start) * 0.6 / max(1, len(shot.items)))
        for i, item in enumerate(shot.items):
            k = smooth((elapsed - 0.5 - i * pace) / 0.35)
            image = self.text(item, 54, "SemiBold", (232, 236, 250, 255), 1480)
            if k > 0:
                put(frame, fade(self.dot(self.colors[seat]), k), 182, y + 24)
                put(frame, fade(image, k), 240 + 30 * (1 - k), y)
            y += image.shape[0] + 28
        return frame

    def dot(self, color):
        key = ("dot", color)
        if key not in self.labels:
            self.labels[key] = card(26, 26, lambda d: d.ellipse((1, 1, 24, 24), fill=color))
        return self.labels[key]

    def clip(self, shot, elapsed):
        if shot.clip not in self.clips:
            video, frames = cv2.VideoCapture(shot.clip), []
            rate = video.get(cv2.CAP_PROP_FPS) or 24
            while len(frames) < 300:
                ok, image = video.read()
                if not ok:
                    break
                scale = max(W / image.shape[1], H / image.shape[0])
                image = cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_CUBIC)
                y, x = (image.shape[0] - H) // 2, (image.shape[1] - W) // 2
                frames.append(cv2.imencode(".jpg", image[y:y + H, x:x + W], [cv2.IMWRITE_JPEG_QUALITY, 95])[1])
            if not frames:
                raise ValueError("O clipe gerado está vazio.")
            self.clips[shot.clip] = (frames, rate)
        frames, rate = self.clips[shot.clip]
        # Se a fala for mais longa do que o clipe, a imagem abranda em vez de repetir.
        speed = min(1, len(frames) / rate / max(0.1, shot.end - shot.start))
        return cv2.imdecode(frames[min(len(frames) - 1, int(elapsed * rate * speed))], 1)

    def frame(self, f):
        t = f / FPS
        shot = next((s for s in reversed(self.shots) if s.start <= t), self.shots[0])
        elapsed = t - shot.start
        frame = self.board(shot, elapsed) if shot.kind == "card" else self.clip(shot, elapsed) if shot.kind == "clip" else self.studio(shot.kind, f, elapsed)
        for seat, name in self.names.items():
            first = next((s for s in self.shots if s.kind == "cu" + seat), None)
            if first and first.start <= t < min(first.end, first.start + 3):
                k = min(smooth((t - first.start) / 0.35), smooth((min(first.end, first.start + 3) - t) / 0.3))
                put(frame, fade(self.text(name, 46), k), 96, 850)
        brand = self.text(self.plan["brand"], 32)
        put(frame, brand, W - brand.shape[1] - 60, 40)
        ending = self.spoken[-1].end + 0.7
        if t > ending:
            k = smooth((t - ending) / 0.5)
            frame = cv2.convertScaleAbs(frame, alpha=1 - 0.75 * k)
            title = self.text(self.plan["title"], 64, "Bold", (255, 255, 255, 255), 1500)
            put(frame, fade(title, k), (W - title.shape[1]) // 2, 480 - title.shape[0] // 2)
            note = self.text("As personagens são virtuais e as vozes são geradas por IA.", 32, "Medium", (210, 214, 236, 255))
            put(frame, fade(note, k), (W - note.shape[1]) // 2, 620)
        if t < 0.4:
            frame = cv2.convertScaleAbs(frame, alpha=smooth(t / 0.4))
        if t > self.duration - 0.5:
            frame = cv2.convertScaleAbs(frame, alpha=smooth((self.duration - t) / 0.5))
        return frame

    def thumbnail(self, path):
        f = int((self.spoken[0].start + self.spoken[0].end) / 2 * FPS)
        frame = self.studio("wide", f, 0)
        shade = np.zeros((H, W, 4), np.uint8)
        shade[..., 3] = (np.linspace(0, 1, H) ** 1.6 * 235).astype(np.uint8)[:, None]
        put(frame, shade, 0, 0)
        title = self.text(self.plan["title"], 104, "Bold", (255, 255, 255, 255), 1700)
        put(frame, title, 90, H - title.shape[0] - 70)
        cv2.imwrite(path, cv2.resize(frame, (1280, 720), interpolation=cv2.INTER_AREA), [cv2.IMWRITE_JPEG_QUALITY, 90])

    def encode(self, audio: str, target: str, beat=lambda: None):
        temporary = target + ".part.mp4"
        command = ["ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-", "-i", audio,
                   "-c:v", "libx264", "-crf", "18", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-shortest", "-movflags", "+faststart", temporary]
        process = subprocess.Popen(command, stdin=subprocess.PIPE)
        try:
            for f in range(self.frames):
                process.stdin.write(cv2.cvtColor(self.frame(f), cv2.COLOR_BGR2RGB).tobytes())
                if f % 60 == 0:
                    beat()
            process.stdin.close()
        except BaseException:
            process.kill()
            raise
        if process.wait() != 0:
            raise RuntimeError("O FFmpeg não conseguiu codificar o vídeo.")
        os.replace(temporary, target)
