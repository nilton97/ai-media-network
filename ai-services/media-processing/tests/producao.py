"""Produz um episódio curto a sério, com voz e vídeo. Uso: python tests/producao.py pasta-de-saida"""
import json
import sys

sys.path.insert(0, ".")
from media import render

with open("tests/plano.json", encoding="utf-8") as f:
    result = render.produce(json.load(f), sys.argv[1], "teste")
print(json.dumps(result, ensure_ascii=False, indent=2))
probe = result["probe"]
assert (probe["width"], probe["height"], probe["hasAudio"]) == (1920, 1080, True), probe
