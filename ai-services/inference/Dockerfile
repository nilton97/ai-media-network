# INFERENCE_ENGINE=teste dispensa a GPU. Para o Wan: --build-arg GPU=1
FROM python:3.12-slim-bookworm
ARG GPU=0
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY requirements.txt requirements-gpu.txt ./
RUN pip install --no-cache-dir -r requirements.txt \
    && if [ "$GPU" = "1" ]; then pip install --no-cache-dir torch --index-url https://download.pytorch.org/whl/cu128 && pip install --no-cache-dir -r requirements-gpu.txt; fi
COPY service.py engines.py ./
RUN mkdir -p /data/output /data/huggingface && useradd --uid 1654 --create-home inference && chown -R 1654:1654 /data
USER 1654
ENV INFERENCE_OUTPUT=/data/output HF_HOME=/data/huggingface PYTHONUNBUFFERED=1
EXPOSE 8000
# Um só processo: a fila vive em memória e a GPU só faz um trabalho de cada vez.
CMD ["uvicorn", "service:app", "--host", "0.0.0.0", "--port", "8000", "--workers", "1"]
