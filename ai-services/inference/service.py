"""Serviço de geração de vídeo. Uma GPU faz um trabalho de cada vez e os restantes esperam na fila."""
import hmac
import os
import queue
import threading
import time
import uuid
from contextlib import asynccontextmanager
from dataclasses import dataclass, field

from fastapi import Depends, FastAPI, HTTPException, Request
from fastapi.responses import FileResponse
from pydantic import BaseModel, Field

from engines import Cancelled, create_engine

OUTPUT = os.environ.get("INFERENCE_OUTPUT", "output")
QUEUE_LIMIT = int(os.environ.get("INFERENCE_QUEUE_LIMIT", "20"))
KEEP_SECONDS = int(os.environ.get("INFERENCE_KEEP_HOURS", "24")) * 3600


class TextToVideo(BaseModel):
    prompt: str = Field(min_length=3, max_length=2000)
    seconds: float = Field(default=5, ge=1, le=5)
    seed: int | None = Field(default=None, ge=0, le=2**31 - 1)


@dataclass
class Job:
    request: TextToVideo
    engine: str
    id: str = field(default_factory=lambda: uuid.uuid4().hex)
    status: str = "queued"
    error: str = ""
    created: float = field(default_factory=time.time)
    started: float | None = None
    finished: float | None = None
    cancel: threading.Event = field(default_factory=threading.Event)

    @property
    def path(self):
        return os.path.join(OUTPUT, f"{self.id}.mp4")

    def view(self):
        return {"id": self.id, "status": self.status, "engine": self.engine, "error": self.error, "createdAt": self.created, "startedAt": self.started, "finishedAt": self.finished}


class Runner:
    """A fila vive em memória: se o serviço reiniciar, quem pediu recebe 404 e volta a pedir."""

    def __init__(self, engine):
        self.engine, self.jobs, self.waiting, self.lock = engine, {}, queue.Queue(), threading.Lock()
        threading.Thread(target=self._loop, daemon=True).start()

    def add(self, request: TextToVideo) -> Job:
        with self.lock:
            self._forget_old()
            if sum(j.status == "queued" for j in self.jobs.values()) >= QUEUE_LIMIT:
                raise HTTPException(503, "A fila está cheia.")
            job = Job(request, self.engine.name)
            self.jobs[job.id] = job
        self.waiting.put(job)
        return job

    def stop(self, job: Job):
        with self.lock:
            job.cancel.set()
            if job.status == "queued":
                job.status, job.finished = "cancelled", time.time()

    def _forget_old(self):
        for job in [j for j in self.jobs.values() if j.finished and time.time() - j.finished > KEEP_SECONDS]:
            if os.path.exists(job.path):
                os.remove(job.path)
            del self.jobs[job.id]

    def _loop(self):
        while True:
            job = self.waiting.get()
            with self.lock:
                if job.status != "queued":
                    continue
                job.status, job.started = "running", time.time()
            status, error, partial = "completed", "", f"{job.path}.part.mp4"
            try:
                self.engine.generate(job.request.prompt, job.request.seconds, job.request.seed, partial, job.cancel)
                os.replace(partial, job.path)
            except Cancelled:
                status = "cancelled"
            except Exception as failure:
                status, error = "failed", f"{type(failure).__name__}: {failure}"[:500]
            finally:
                if os.path.exists(partial):
                    os.remove(partial)
            with self.lock:
                job.status, job.error, job.finished = status, error, time.time()


def authorize(request: Request):
    expected = os.environ.get("INFERENCE_KEY", "")
    if len(expected) < 32:
        raise HTTPException(503, "Define INFERENCE_KEY com 32 caracteres ou mais.")
    if not hmac.compare_digest(request.headers.get("authorization", "").encode(), f"Bearer {expected}".encode()):
        raise HTTPException(401, "Chave inválida.")


@asynccontextmanager
async def lifespan(app: FastAPI):
    os.makedirs(OUTPUT, exist_ok=True)
    app.state.runner = Runner(create_engine())
    yield


app = FastAPI(title="AI Media Network: inferência", lifespan=lifespan, docs_url=None, redoc_url=None, openapi_url=None)


def find(job_id: str, request: Request) -> Job:
    job = request.app.state.runner.jobs.get(job_id)
    if job is None:
        raise HTTPException(404, "Trabalho desconhecido.")
    return job


@app.get("/health")
def health(request: Request):
    runner = request.app.state.runner
    return {"status": "ok", "engine": runner.engine.name, "queued": sum(j.status == "queued" for j in list(runner.jobs.values()))}


@app.post("/v1/videos/from-text", status_code=202, dependencies=[Depends(authorize)])
def from_text(body: TextToVideo, request: Request):
    return request.app.state.runner.add(body).view()


@app.get("/v1/jobs/{job_id}", dependencies=[Depends(authorize)])
def status(job: Job = Depends(find)):
    return job.view()


@app.delete("/v1/jobs/{job_id}", status_code=202, dependencies=[Depends(authorize)])
def cancel(request: Request, job: Job = Depends(find)):
    request.app.state.runner.stop(job)
    return job.view()


@app.get("/v1/jobs/{job_id}/file", dependencies=[Depends(authorize)])
def download(job: Job = Depends(find)):
    if job.status != "completed":
        raise HTTPException(409, "O vídeo ainda não está pronto.")
    return FileResponse(job.path, media_type="video/mp4")
