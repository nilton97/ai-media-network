FROM python:3.13-slim-bookworm
RUN apt-get update && apt-get install -y --no-install-recommends \
      ffmpeg fonts-inter fonts-dejavu-core curl \
      libegl1 libgl1 libglib2.0-0 libgomp1 libice6 libsm6 libx11-6 libxext6 libxfixes3 libxi6 libxkbcommon0 libxrender1 libxxf86vm1 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY modelos.sh .
RUN sed -i 's/\r$//' modelos.sh && sh modelos.sh /models
COPY . .
RUN mkdir -p /data/storage /data/layers && useradd --uid 1654 --create-home media && chown -R 1654:1654 /data
USER 1654
ENV AMN_STORAGE=/data/storage AMN_LAYER_CACHE=/data/layers AMN_MODELS=/models PYTHONUNBUFFERED=1
CMD ["python", "worker.py"]
