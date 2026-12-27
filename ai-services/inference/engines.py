"""Motores de geração: Wan 2.2 na GPU, ou um cartão de teste para verificar o circuito sem GPU."""
import os
import subprocess


class Cancelled(Exception):
    pass


class WanEngine:
    """Wan 2.2 TI2V 5B (Apache 2.0). O modelo só entra na memória ao primeiro pedido."""

    name = "wan2.2-ti2v-5b"
    FPS = 24

    def __init__(self):
        self.pipeline = None

    def _load(self):
        import torch
        from diffusers import AutoencoderKLWan, WanPipeline

        model = os.environ.get("WAN_MODEL", "Wan-AI/Wan2.2-TI2V-5B-Diffusers")
        vae = AutoencoderKLWan.from_pretrained(model, subfolder="vae", torch_dtype=torch.float32)
        self.pipeline = WanPipeline.from_pretrained(model, vae=vae, torch_dtype=torch.bfloat16)
        if os.environ.get("WAN_OFFLOAD", "1") == "1":
            self.pipeline.enable_model_cpu_offload()
        else:
            self.pipeline.to("cuda")

    def generate(self, prompt, seconds, seed, target, cancel):
        import torch
        from diffusers.utils import export_to_video

        if self.pipeline is None:
            self._load()

        def on_step(_pipeline, _step, _time, values):
            if cancel.is_set():
                raise Cancelled()
            return values

        # O Wan pede um número de fotogramas da forma 4n + 1.
        frames = int(seconds * self.FPS) // 4 * 4 + 1
        generator = None if seed is None else torch.Generator("cuda").manual_seed(seed)
        try:
            output = self.pipeline(
                prompt=prompt, height=704, width=1280, num_frames=frames, guidance_scale=5.0,
                num_inference_steps=int(os.environ.get("WAN_STEPS", "50")), generator=generator, callback_on_step_end=on_step)
            export_to_video(output.frames[0], target, fps=self.FPS)
        finally:
            torch.cuda.empty_cache()


class TestCardEngine:
    """Produz barras de cor. Não é geração por IA e só serve para testar a ligação."""

    name = "cartao-de-teste"

    def generate(self, prompt, seconds, seed, target, cancel):
        if cancel.is_set():
            raise Cancelled()
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", f"smptebars=size=1280x704:rate=24:duration={seconds}",
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", target], check=True, timeout=120)


def create_engine():
    name = os.environ.get("INFERENCE_ENGINE", "wan")
    engines = {"wan": WanEngine, "teste": TestCardEngine}
    if name not in engines:
        raise ValueError(f"INFERENCE_ENGINE tem de ser um destes: {', '.join(engines)}.")
    return engines[name]()
