"""Produz um episódio completo: vozes, planos, música, legendas, vídeo e medições."""
import json
import os
import re
import subprocess
import sys
import time

import requests
import soundfile as sf

from . import captions, compose, music, shots, speech

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FPS = compose.FPS


def layers_for(theme: str, log=print) -> str:
    """Pasta das camadas do tema. Se ainda não existirem, renderiza-as em Blender (cerca de 20 minutos em CPU)."""
    ready = os.path.join(ROOT, "assets", theme)
    if os.path.exists(f"{ready}/box.json"):
        return ready
    folder = os.path.join(os.environ.get("AMN_LAYER_CACHE", os.path.join(ROOT, "cache")), theme)
    if not os.path.exists(f"{folder}/box.json"):
        log(f"A renderizar o tema {theme} pela primeira vez")
        environment = {**os.environ, "AMN_THEME": os.path.join(ROOT, "themes", f"{theme}.json"), "AMN_LAYERS": folder}
        subprocess.run([sys.executable, "-m", "media.layers"], cwd=ROOT, env=environment, check=True, stdout=subprocess.DEVNULL)
    return folder


def generate_clip(prompt: str, target: str) -> str:
    """Pede uma cena ao serviço de inferência e devolve o nome do motor. Fica vazio se não houver serviço."""
    url = os.environ.get("INFERENCE_URL")
    note = f"{target}.motor"
    if os.path.exists(target) and os.path.exists(note):
        return open(note, encoding="utf-8").read()
    if not url or not prompt:
        return ""
    headers = {"Authorization": f"Bearer {os.environ.get('INFERENCE_KEY', '')}"}
    job = requests.post(f"{url}/v1/videos/from-text", json={"prompt": prompt}, headers=headers, timeout=20)
    job.raise_for_status()
    job_id, limit = job.json()["id"], time.time() + 3600
    while time.time() < limit:
        state = requests.get(f"{url}/v1/jobs/{job_id}", headers=headers, timeout=20).json()
        if state["status"] == "completed":
            content = requests.get(f"{url}/v1/jobs/{job_id}/file", headers=headers, timeout=300)
            content.raise_for_status()
            with open(target, "wb") as f:
                f.write(content.content)
            with open(note, "w", encoding="utf-8") as f:
                f.write(state["engine"])
            return state["engine"]
        if state["status"] in ("failed", "cancelled"):
            raise RuntimeError(state.get("error") or "A geração falhou.")
        time.sleep(5)
    raise TimeoutError("O clipe demorou mais de uma hora.")


def probe(path: str, subtitles: int) -> dict:
    data = json.loads(subprocess.run(["ffprobe", "-v", "error", "-show_streams", "-show_format", "-of", "json", path], capture_output=True, check=True, text=True).stdout)
    video = next(s for s in data["streams"] if s["codec_type"] == "video")
    audio = any(s["codec_type"] == "audio" for s in data["streams"])
    top, bottom = map(int, video["r_frame_rate"].split("/"))
    report = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-i", path, "-vn", "-af", "ebur128", "-f", "null", "-"], capture_output=True, text=True).stderr
    loudness = re.findall(r"I:\s+(-?[\d.]+) LUFS", report)
    return {"width": video["width"], "height": video["height"], "fps": top / bottom, "durationSeconds": float(data["format"]["duration"]),
            "hasAudio": audio, "loudnessLufs": float(loudness[-1]) if loudness else None, "subtitleCount": subtitles}


def produce(plan: dict, folder: str, relative: str, beat=lambda: None, log=print) -> dict:
    os.makedirs(folder, exist_ok=True)
    warnings = []
    layers = layers_for(plan["theme"], log)
    theme = json.load(open(os.path.join(ROOT, "themes", f"{plan['theme']}.json"), encoding="utf-8"))
    beat()
    voice, spoken = speech.speak(plan["lines"], {s["seat"]: s["voice"] for s in plan["speakers"]}, plan["language"])
    for line in plan["lines"]:
        if line["visual"] == "Generative":
            target = os.path.join(folder, f"clipe-{line['number']}.mp4")
            try:
                line["engine"] = generate_clip(line["prompt"], target)
                if line["engine"]:
                    line["clip"] = target
                else:
                    warnings.append(f"Fala {line['number']}: sem serviço de GPU, ficou em estúdio.")
            except Exception as error:  # uma cena de apoio que falha não deve perder o episódio
                warnings.append(f"Fala {line['number']}: o clipe falhou ({error}); ficou em estúdio.")
            beat()
    duration = spoken[-1].end + 0.8 + compose.OUTRO
    film = compose.Film(layers, theme, plan, spoken, shots.plan(plan["lines"], spoken, duration), voice, speech.RATE)
    raw, audio = os.path.join(folder, "mistura.wav"), os.path.join(folder, "audio.wav")
    sf.write(raw, music.mix(voice, film.duration, seed=int(plan["episodeId"].replace("-", "")[-4:], 16)), music.RATE)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-af", "loudnorm=I=-14:TP=-1.5:LRA=9", "-ar", "48000", "-ac", "2", audio], check=True)
    os.remove(raw)
    items = captions.cues(spoken)
    for name, text in (("legendas.srt", captions.srt(items)), ("legendas.vtt", captions.vtt(items))):
        with open(os.path.join(folder, name), "w", encoding="utf-8") as f:
            f.write(text)
    film.thumbnail(os.path.join(folder, "miniatura.jpg"))
    film.encode(audio, os.path.join(folder, "video.mp4"), beat)

    own = "Produção própria"
    files = [
        ("video", "video.mp4", "video/mp4", "AI Media Engine: Blender, Kokoro e FFmpeg", own),
        ("thumbnail", "miniatura.jpg", "image/jpeg", "AI Media Engine", own),
        ("legendas", "legendas.srt", "application/x-subrip", "Guião aprovado", own),
        ("legendas-web", "legendas.vtt", "text/vtt", "Guião aprovado", own),
        ("audio", "audio.wav", "audio/wav", "Vozes Kokoro-82M e música sintetizada pelo projeto", "Apache 2.0 e produção própria"),
    ]
    files += [("clipe", os.path.basename(line["clip"]), "video/mp4", f"{line['engine']}: {line['prompt'][:120]}", "Apache 2.0" if line["engine"].startswith("wan") else own) for line in plan["lines"] if line.get("clip")]
    return {"files": [dict(kind=k, path=f"{relative}/{n}", mimeType=m, origin=o, license=x) for k, n, m, o, x in files],
            "probe": probe(os.path.join(folder, "video.mp4"), len(items)), "warnings": warnings}
