import threading
import time

import pytest
from fastapi.testclient import TestClient

import service
from engines import Cancelled

KEY = "k" * 40
AUTH = {"Authorization": f"Bearer {KEY}"}


class Gate:
    """Motor que só acaba quando o teste deixa, para observar a fila."""
    name = "portao"

    def __init__(self):
        self.open, self.running, self.most = threading.Event(), 0, 0

    def generate(self, prompt, seconds, seed, target, cancel):
        self.running += 1
        self.most = max(self.most, self.running)
        try:
            while not self.open.wait(0.01):
                if cancel.is_set():
                    raise Cancelled()
            if prompt == "rebenta":
                raise RuntimeError("sem memória")
            open(target, "wb").write(b"video")
        finally:
            self.running -= 1


@pytest.fixture
def world(monkeypatch, tmp_path):
    gate = Gate()
    monkeypatch.setenv("INFERENCE_KEY", KEY)
    monkeypatch.setattr(service, "OUTPUT", str(tmp_path))
    monkeypatch.setattr(service, "create_engine", lambda: gate)
    with TestClient(service.app) as client:
        yield client, gate
        gate.open.set()


def ask(client, prompt="um robô a dobrar roupa"):
    answer = client.post("/v1/videos/from-text", json={"prompt": prompt}, headers=AUTH)
    assert answer.status_code == 202
    return answer.json()["id"]


def wait(client, job, *states):
    for _ in range(300):
        view = client.get(f"/v1/jobs/{job}", headers=AUTH).json()
        if view["status"] in states:
            return view
        time.sleep(0.01)
    raise AssertionError(view)


def test_sem_chave_nao_entra(world):
    client, _ = world
    assert client.post("/v1/videos/from-text", json={"prompt": "olá"}).status_code == 401
    assert client.get("/health").status_code == 200


def test_um_trabalho_de_cada_vez_e_ficheiro_no_fim(world):
    client, gate = world
    first, second = ask(client), ask(client)
    wait(client, first, "running")
    assert client.get(f"/v1/jobs/{second}", headers=AUTH).json()["status"] == "queued"
    assert client.get(f"/v1/jobs/{first}/file", headers=AUTH).status_code == 409
    gate.open.set()
    wait(client, first, "completed")
    wait(client, second, "completed")
    assert gate.most == 1
    assert client.get(f"/v1/jobs/{second}/file", headers=AUTH).content == b"video"


def test_cancelar_na_fila_e_a_correr(world):
    client, _ = world
    first, second = ask(client), ask(client)
    wait(client, first, "running")
    assert client.delete(f"/v1/jobs/{second}", headers=AUTH).json()["status"] == "cancelled"
    client.delete(f"/v1/jobs/{first}", headers=AUTH)
    wait(client, first, "cancelled")


def test_falha_fica_registada_e_a_fila_continua(world):
    client, gate = world
    gate.open.set()
    assert "sem memória" in wait(client, ask(client, "rebenta"), "failed")["error"]
    wait(client, ask(client), "completed")


def test_limite_da_fila_e_pedido_invalido(world, monkeypatch):
    client, _ = world
    monkeypatch.setattr(service, "QUEUE_LIMIT", 1)
    wait(client, ask(client), "running")
    ask(client)
    assert client.post("/v1/videos/from-text", json={"prompt": "mais um"}, headers=AUTH).status_code == 503
    assert client.post("/v1/videos/from-text", json={"prompt": "x"}, headers=AUTH).status_code == 422
