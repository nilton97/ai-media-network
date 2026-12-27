"""Consome media.render, produz o episódio e responde em media.results. Uma tarefa de cada vez."""
import json
import logging
import os
import threading
import time

import pika

from media import render

logging.basicConfig(level=logging.INFO, format='{"time":"%(asctime)s","level":"%(levelname)s","message":%(message)s}')
logging.getLogger("pika").setLevel(logging.WARNING)
log = lambda text: logging.info(json.dumps(text, ensure_ascii=False))
STORAGE = os.path.abspath(os.environ.get("AMN_STORAGE", "../../data/storage"))


def inside_storage(relative: str) -> str:
    full = os.path.abspath(os.path.join(STORAGE, relative))
    if not full.startswith(STORAGE + os.sep):
        raise ValueError("Caminho fora do armazenamento.")
    return full


def run(job: dict) -> dict:
    started, answer = time.time(), {"stepId": job["stepId"], "leaseToken": job["leaseToken"], "succeeded": False, "error": ""}
    try:
        answer |= render.produce(job["plan"], inside_storage(job["outputFolder"]), job["outputFolder"], log=log) | {"succeeded": True}
    except Exception as error:
        logging.exception(json.dumps(f"Falha no episódio {job['plan'].get('episodeId')}", ensure_ascii=False))
        answer["error"] = f"{type(error).__name__}: {error}"[:1500]
    return answer | {"renderSeconds": round(time.time() - started, 1)}


def handle(connection, channel, method, _properties, body):
    try:
        job = json.loads(body)
        job["plan"]["lines"], job["stepId"], job["leaseToken"]
    except (ValueError, KeyError, TypeError):
        channel.basic_reject(method.delivery_tag, requeue=False)
        return
    log(f"Início do episódio {job['plan']['episodeId']}")
    # O trabalho corre noutra thread para a ligação continuar a responder ao RabbitMQ.
    result = {}
    worker = threading.Thread(target=lambda: result.update(run(job)), daemon=True)
    worker.start()
    while worker.is_alive():
        connection.process_data_events(time_limit=1)
    channel.basic_publish("amn", "media.results", json.dumps(result).encode(), pika.BasicProperties(delivery_mode=2, content_type="application/json"), mandatory=True)
    channel.basic_ack(method.delivery_tag)
    log(f"Fim do episódio {job['plan']['episodeId']}: {'ok' if result['succeeded'] else result['error']} em {result['renderSeconds']} s")


def main():
    while True:
        try:
            connection = pika.BlockingConnection(pika.URLParameters(os.environ["RABBIT_URI"]))
            channel = connection.channel()
            channel.confirm_delivery()
            channel.basic_qos(prefetch_count=1)
            channel.queue_declare("media.render", passive=True)
            channel.basic_consume("media.render", lambda *a: handle(connection, *a))
            log("À espera de episódios")
            channel.start_consuming()
        except (pika.exceptions.AMQPError, OSError) as error:
            log(f"Sem ligação ao RabbitMQ: {type(error).__name__}. Nova tentativa em 5 segundos.")
            time.sleep(5)


if __name__ == "__main__":
    main()
