"""ForgeControl's 3D generator: runs on this PC only, with its own graphics card.

    forge_generate.py download                       fetch the models (setup)
    forge_generate.py image --prompt TEXT --out PNG  a picture of the thing to make (Stable Diffusion XL)
    forge_generate.py shape --image PNG --out STL    the picture as a printable mesh (Hunyuan3D-2 mini, shape only)

The last line on stdout is one JSON object: {"ok": true, ...} or {"ok": false, "error": "..."}.
"""
import argparse
import json
import os
import sys
import time

SDXL = "stabilityai/stable-diffusion-xl-base-1.0"
HUNYUAN = "tencent/Hunyuan3D-2mini"
HUNYUAN_SUB = "hunyuan3d-dit-v2-mini"

STYLE = ("a single {what}, full body, the whole figure in frame, centered, standing on the ground, "
         "three-quarter front view, highly detailed realistic sculpture, physically based materials, "
         "soft even studio lighting, plain pure white background, no shadow")
NEGATIVE = ("cropped, cut off, out of frame, multiple objects, text, watermark, busy background, scenery, "
            "harsh shadows, blurry, low detail, deformed, extra limbs")


def say(obj):
    print(json.dumps(obj), flush=True)


def log(msg):
    print(msg, file=sys.stderr, flush=True)


def sdxl_dir():
    return os.path.join(os.environ["FORGE_MODELS"], "sdxl")


def download(_args):
    import torch  # noqa: F401  (fails early if PyTorch is broken)
    from huggingface_hub import snapshot_download
    # Plain folders (local_dir), not the Hugging Face cache: its symbolic links need admin rights on Windows.
    log("Downloading the picture model (Stable Diffusion XL)...")
    snapshot_download(SDXL, local_dir=sdxl_dir(),
                      allow_patterns=["model_index.json", "*/config.json", "*.txt", "*/*.json",
                                      "*/diffusion_pytorch_model.fp16.safetensors", "*/model.fp16.safetensors",
                                      "tokenizer*/*"])
    log("Downloading the 3D model (Hunyuan3D-2 mini)...")
    # hy3dgen looks in HY3DGEN_MODELS/<repo>/<subfolder> first, so put it there.
    snapshot_download(HUNYUAN, local_dir=os.path.join(os.environ["HY3DGEN_MODELS"], HUNYUAN),
                      allow_patterns=[f"{HUNYUAN_SUB}/config.yaml", f"{HUNYUAN_SUB}/model.fp16.safetensors"])
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline
    Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(HUNYUAN, subfolder=HUNYUAN_SUB, variant="fp16")
    log("Downloading the background remover...")
    from hy3dgen.rembg import BackgroundRemover
    BackgroundRemover()
    import torch
    gpu = torch.cuda.get_device_name(0) if torch.cuda.is_available() else None
    say({"ok": gpu is not None, "gpu": gpu, "error": None if gpu else "PyTorch can't use the graphics card"})


def image(args):
    import torch
    from diffusers import StableDiffusionXLPipeline
    start = time.time()
    pipe = StableDiffusionXLPipeline.from_pretrained(sdxl_dir(),torch_dtype=torch.float16, variant="fp16", use_safetensors=True)
    pipe.enable_model_cpu_offload()   # fits an 8 GB card
    prompt = STYLE.format(what=args.prompt.strip())
    gen = torch.Generator("cpu").manual_seed(args.seed)
    img = pipe(prompt=prompt, negative_prompt=NEGATIVE, num_inference_steps=args.steps, guidance_scale=6.5,
               width=1024, height=1024, generator=gen).images[0]
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    img.save(args.out)
    say({"ok": True, "png": args.out, "seconds": round(time.time() - start, 1), "prompt": prompt})


def shape(args):
    import numpy as np
    import torch
    import trimesh
    from PIL import Image
    from hy3dgen.rembg import BackgroundRemover
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline

    start = time.time()
    img = Image.open(args.image)
    if img.mode != "RGBA" or np.asarray(img)[..., 3].min() == 255:
        img = BackgroundRemover()(img.convert("RGB"))
    cut_out = os.path.splitext(args.out)[0] + "-cutout.png"
    img.save(cut_out)

    pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(HUNYUAN, subfolder=HUNYUAN_SUB, variant="fp16")
    mesh = pipe(image=img, num_inference_steps=args.steps, octree_resolution=args.octree, num_chunks=20000,
                generator=torch.manual_seed(args.seed), output_type="trimesh")[0]
    del pipe
    torch.cuda.empty_cache()

    # The biggest piece only (loose specks fall off), facing out.
    parts = mesh.split(only_watertight=False)
    if len(parts) > 1:
        mesh = max(parts, key=lambda m: len(m.faces))
    mesh.merge_vertices()
    mesh.fix_normals()

    # Made as Y up, facing +Z: turn to Z up (the bed), facing -Y (the front).
    mesh.apply_transform(trimesh.transformations.rotation_matrix(np.pi / 2, [1, 0, 0]))
    lo, hi = mesh.bounds
    mesh.apply_scale(args.height / max(hi[2] - lo[2], 1e-9))
    lo, hi = mesh.bounds
    mesh.apply_translation([-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -lo[2]])

    # A flat base: cut off the lowest sliver and close the cut.
    if args.flat_base > 0:
        cut = args.height * args.flat_base
        try:
            flat = mesh.slice_plane([0, 0, cut], [0, 0, 1], cap=True)
            if flat is not None and len(flat.faces) > 0:
                mesh = flat
                mesh.apply_translation([0, 0, -cut])
        except Exception as e:  # no cap possible: keep it as made
            log(f"no flat base: {e}")

    if len(mesh.faces) > args.max_faces:
        try:
            mesh = mesh.simplify_quadric_decimation(face_count=args.max_faces)
        except Exception as e:
            log(f"not simplified: {e}")

    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    mesh.export(args.out)
    lo, hi = mesh.bounds
    say({"ok": True, "stl": args.out, "cutout": cut_out, "triangles": int(len(mesh.faces)),
         "watertight": bool(mesh.is_watertight), "size_mm": [round(float(v), 1) for v in (hi - lo)],
         "seconds": round(time.time() - start, 1)})


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("download")
    p = sub.add_parser("image")
    p.add_argument("--prompt", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--seed", type=int, default=0)
    p.add_argument("--steps", type=int, default=30)
    s = sub.add_parser("shape")
    s.add_argument("--image", required=True)
    s.add_argument("--out", required=True)
    s.add_argument("--height", type=float, default=50)
    s.add_argument("--seed", type=int, default=0)
    s.add_argument("--steps", type=int, default=30)
    s.add_argument("--octree", type=int, default=380)
    s.add_argument("--flat-base", dest="flat_base", type=float, default=0.02)
    s.add_argument("--max-faces", dest="max_faces", type=int, default=400000)
    args = ap.parse_args()
    try:
        {"download": download, "image": image, "shape": shape}[args.cmd](args)
    except Exception as e:  # one readable line for ForgeControl
        import traceback
        traceback.print_exc()
        msg = str(e) or type(e).__name__
        if "out of memory" in msg.lower():
            msg = "the graphics card ran out of memory (close games or other GPU apps and try again)"
        say({"ok": False, "error": msg})
        sys.exit(1)


if __name__ == "__main__":
    main()
