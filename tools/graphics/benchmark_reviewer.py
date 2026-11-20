"""Compare frame preparation with the old rebuild path, without opening a UI."""

from __future__ import annotations

import argparse
import json
import statistics
import time
from pathlib import Path

import numpy as np

from gearwright_graphics.animation import apply_animation
from gearwright_graphics.assets import permissive_json
from gearwright_graphics.geometry import triangles
from gearwright_graphics.live_mesh import PreparedMesh


def rebuild_frame(shape, code, frame):
    # Previous viewport work, excluding driver allocations and draw calls.
    posed = apply_animation(shape, code, frame, mode="loop") if code else shape
    rows = []
    for triangle in triangles(posed):
        rows.append(np.concatenate((
            triangle.vertices, triangle.uvs,
            np.repeat(triangle.normal[None, :], 3, axis=0),
            np.full((3, 1), triangle.glow / 255),
            np.full((3, 1), triangle.opacity),
        ), axis=1))
    return np.asarray(np.concatenate(rows), dtype=np.float32).tobytes() if rows else b""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--animation", help="Defaults to the first embedded animation")
    parser.add_argument("--samples", type=int, default=24)
    args = parser.parse_args()
    if args.samples < 2:
        parser.error("--samples must be at least 2")
    shape = permissive_json(args.model.read_bytes(), args.model.name)
    animations = shape.get("animations") or shape.get("Animations") or []
    code = args.animation or (animations[0].get("code", animations[0].get("Code")) if animations else "")
    animation = next((item for item in animations if item.get("code", item.get("Code")) == code), {})
    quantity = float(animation.get("quantityframes", animation.get("QuantityFrames", 1)))
    start = time.perf_counter()
    mesh = PreparedMesh(shape)
    prepare_ms = (time.perf_counter() - start) * 1000

    # Compare the actual packed vertex stream, including normals and UVs,
    # before timing. Mesh storage is material-grouped; the old path was not.
    for frame in (0, quantity * .5, max(0, quantity - .1)):
        expected = np.frombuffer(rebuild_frame(shape, code, frame), dtype=np.float32).reshape(-1, 3, 10)
        mesh.set_pose(code, frame)
        np.testing.assert_allclose(mesh.rows.reshape(-1, 3, 10), expected[mesh.triangle_order], atol=2e-6)

    def prepared_frame(frame):
        mesh.set_pose(code, frame)
        return mesh.rows.tobytes()

    timings = {}
    for name, action in (("previous_rebuild", lambda frame: rebuild_frame(shape, code, frame)),
                         ("prepared_mesh", prepared_frame)):
        action(0)  # warm caches before measuring
        samples = []
        for frame in np.linspace(0, max(0, quantity - .1), args.samples):
            start = time.perf_counter()
            action(float(frame))
            samples.append((time.perf_counter() - start) * 1000)
        timings[name] = {"median_ms": round(statistics.median(samples), 3),
                         "p95_ms": round(float(np.percentile(samples, 95)), 3)}
    print(json.dumps({
        "model": args.model.name, "animation": code, "triangles": len(mesh.rows) // 3,
        "samples": args.samples, "prepare_once_ms": round(prepare_ms, 3),
        "verified_pose_frames": 3,
        "cpu_frame_preparation": timings,
        "median_speedup": round(timings["previous_rebuild"]["median_ms"] / max(.001, timings["prepared_mesh"]["median_ms"]), 1),
        "scope": "CPU pose, vertex packing and upload bytes; excludes GPU and UI timing",
    }, indent=2))


if __name__ == "__main__":
    main()
