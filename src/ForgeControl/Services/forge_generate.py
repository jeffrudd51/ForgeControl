"""ForgeControl's 3D generator: runs on this PC only, with its own graphics card.

    forge_generate.py download                       fetch the models (setup)
    forge_generate.py image --prompt TEXT --out PNG  a picture of the thing to make (Stable Diffusion XL)
    forge_generate.py image --prompt TEXT --init PNG --out PNG   the same picture, changed (a refine)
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

# Flat colours and simple shapes: the picture is what the model is made from, and a busy, glossy picture gives a
# lumpy mesh with colours that bleed. Crisp edges and a matte surface print well and paint well.
STYLE = ("{what}, the whole figure in frame, standing on the ground, {view}, full body, a single sculpture, "
         "simple rounded shapes, flat solid colours with crisp edges, smooth matte surface, "
         "soft even studio lighting, plain pure white background, no shadow")
VIEWS = {"front": "three-quarter front view", "back": "back view, seen from directly behind",
         "left": "left side view, a side profile, seen from directly on its left side",
         "right": "right side view, a side profile, seen from directly on its right side"}
NEGATIVE = ("cropped, cut off, out of frame, multiple objects, several figures, several views, collage, grid, "
            "product sheet, pattern, repeated figures, text, watermark, busy background, scenery, harsh shadows, "
            "blurry, low detail, deformed, extra limbs, extra heads")


def subject(what):
    """The description with one article in front, so \"a red fox\" doesn't become \"a single a red fox\"."""
    w = what.strip()
    return w if w.lower().startswith(("a ", "an ", "the ")) else "a " + w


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
    from PIL import Image
    start = time.time()
    prompt = STYLE.format(what=subject(args.prompt), view=VIEWS[args.view])
    gen = torch.Generator("cpu").manual_seed(args.seed)
    if args.init:
        # The same picture with a change: the old picture starts it, strength says how much may change.
        from diffusers import StableDiffusionXLImg2ImgPipeline
        pipe = StableDiffusionXLImg2ImgPipeline.from_pretrained(sdxl_dir(), torch_dtype=torch.float16,
                                                               variant="fp16", use_safetensors=True)
        pipe.enable_model_cpu_offload()   # fits an 8 GB card
        init = Image.open(args.init).convert("RGB").resize((1024, 1024))
        strength = max(0.1, min(0.9, args.strength))
        img = pipe(prompt=prompt, negative_prompt=NEGATIVE, image=init, strength=strength,
                   num_inference_steps=args.steps, guidance_scale=6.5, generator=gen).images[0]
    else:
        from diffusers import StableDiffusionXLPipeline
        pipe = StableDiffusionXLPipeline.from_pretrained(sdxl_dir(),torch_dtype=torch.float16, variant="fp16", use_safetensors=True)
        pipe.enable_model_cpu_offload()   # fits an 8 GB card
        img = pipe(prompt=prompt, negative_prompt=NEGATIVE, num_inference_steps=args.steps, guidance_scale=6.5,
                   width=1024, height=1024, generator=gen).images[0]
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    img.save(args.out)
    say({"ok": True, "png": args.out, "seconds": round(time.time() - start, 1), "prompt": prompt,
         "changed_from": args.init})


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

    # Take the small lumps and pinholes out, then cut the base (so the base is cut square after the smoothing).
    mesh = clean(mesh)

    # A flat base: cut off the lowest sliver and close the cut.
    if args.flat_base > 0:
        cut = args.height * args.flat_base
        try:
            flat = flat_base(mesh, cut)
            if flat is not None and len(flat.faces) > 0:
                mesh = flat
                mesh.apply_translation([0, 0, -cut])
        except Exception as e:  # keep it as made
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


def clean(mesh):
    """Takes the small lumps and pinholes out of a made model, and leaves it closed.

    A made model comes out of the shape step with soft lumps and the odd pinhole. Taubin smoothing takes the lumps out
    without shrinking the model (unlike a plain smooth), and close_holes fills a pinhole. If the result is not closed, the
    model is kept as made, because a printer needs a closed model.
    """
    import numpy as np
    import pymeshlab
    import trimesh

    try:
        ms = pymeshlab.MeshSet()
        ms.add_mesh(pymeshlab.Mesh(vertex_matrix=np.asarray(mesh.vertices, dtype=float),
                                   face_matrix=np.asarray(mesh.faces)))
        ms.apply_filter("meshing_remove_duplicate_vertices")
        ms.apply_filter("meshing_close_holes", maxholesize=20)
        ms.apply_filter("apply_coord_taubin_smoothing")
        out = ms.current_mesh()
        done = trimesh.Trimesh(vertices=out.vertex_matrix(), faces=out.face_matrix(), process=True)
        if len(done.faces) > 0 and done.is_watertight:
            return done
        log("clean-up: the model is not closed after it, kept as made")
    except Exception as e:  # keep it as made
        log(f"no clean-up: {e}")
    return mesh


def flat_base(mesh, cut):
    """Cuts the model off at z = cut and fills the cut with flat lids, so it stands on the bed.

    trimesh 5 slices only when shapely is installed, and the generator's setup has no shapely (an installed PC
    would have to download 15 GB again to get it). So the cut is done here: each triangle is clipped against the
    plane, and the outline of each piece left on the plane is filled with a fan. A model with separate feet gets a
    lid under each foot, not a web between them.
    """
    import numpy as np
    import trimesh

    v = np.asarray(mesh.vertices, dtype=float)
    z = v[:, 2] - cut
    vs = [list(map(float, p)) for p in v]
    faces = []

    for tri in mesh.faces:
        d = [z[i] for i in tri]
        if d[0] >= 0 and d[1] >= 0 and d[2] >= 0:
            faces.append([int(i) for i in tri])
            continue
        if d[0] < 0 and d[1] < 0 and d[2] < 0:
            continue
        poly = []
        for k in range(3):
            i, j = int(tri[k]), int(tri[(k + 1) % 3])
            di, dj = d[k], d[(k + 1) % 3]
            if di >= 0:
                poly.append(i)
            if (di >= 0) != (dj >= 0):
                t = di / (di - dj)
                vs.append([float(v[i][0] + t * (v[j][0] - v[i][0])),
                           float(v[i][1] + t * (v[j][1] - v[i][1])), cut])
                poly.append(len(vs) - 1)
        for k in range(1, len(poly) - 1):
            faces.append([poly[0], poly[k], poly[k + 1]])

    if not faces:
        return None
    m = trimesh.Trimesh(vertices=np.array(vs), faces=np.array(faces), process=True)
    m.merge_vertices()

    # The outline the cut left: the edges used by one face only, both ends on the plane. Each loop gets a lid.
    uniq, counts = np.unique(m.edges_sorted, axis=0, return_counts=True)
    border = uniq[counts == 1]
    if len(border) >= 3:
        tol = max(cut * 0.002, 0.01)
        on = np.abs(m.vertices[border, 2] - cut) < tol
        border = border[on[:, 0] & on[:, 1]]
    if len(border) >= 3:
        around = {}
        for a, b in border:
            around.setdefault(int(a), []).append(int(b))
            around.setdefault(int(b), []).append(int(a))
        verts = [list(map(float, p)) for p in m.vertices]
        tris = [list(map(int, t)) for t in m.faces]
        seen = set()
        for start in list(around):
            if start in seen or len(around[start]) != 2:
                continue
            loop, prev, cur = [start], None, start
            seen.add(start)
            while True:
                step = around[cur][0] if around[cur][0] != prev else around[cur][1]
                if step == start or step in seen:
                    break
                loop.append(step)
                seen.add(step)
                prev, cur = cur, step
            if len(loop) < 3:
                continue
            pts = np.array([verts[i] for i in loop])
            centre = len(verts)
            verts.append([float(pts[:, 0].mean()), float(pts[:, 1].mean()), cut])
            fan = [[centre, loop[(k + 1) % len(loop)], loop[k]] for k in range(len(loop))]
            # The lid must face down: which way the fan winds depends on the loop's direction.
            a, b, c = (np.array(verts[i]) for i in fan[0])
            if ((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) > 0:
                fan = [[centre, loop[k], loop[(k + 1) % len(loop)]] for k in range(len(loop))]
            tris.extend(fan)
        m = trimesh.Trimesh(vertices=np.array(verts), faces=np.array(tris), process=True)
        m.merge_vertices()
        m.fix_normals()
    return m


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("download")
    p = sub.add_parser("image")
    p.add_argument("--prompt", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--seed", type=int, default=0)
    p.add_argument("--steps", type=int, default=30)
    p.add_argument("--init", help="an existing picture to change (a refine)")
    p.add_argument("--strength", type=float, default=0.45, help="how much of the old picture may change, 0.1 to 0.9")
    p.add_argument("--view", choices=("front", "back", "left", "right"), default="front",
                   help="front (default), back, left or right: the same figure seen from that side")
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
