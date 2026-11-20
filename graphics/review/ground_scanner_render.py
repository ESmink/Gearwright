"""Matched Worldspike phase stills and a timing-accurate review clip."""

import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gearwright_graphics.animation import apply_animation
from gearwright_graphics.geometry import bounds, triangles
from gearwright_graphics.photoshoot import build_parser, run


BACKGROUND = (36, 42, 49)
FPS = 30
PHASE_LABELS = {
    "rest": "Weights grounded",
    "winding": "Winding",
    "charged": "Charged",
    "release": "Release",
    "impact": "Strike",
    "spent": "Spent drive",
}


def check_envelope(shape, label):
    low, high = bounds(triangles(shape))
    if (low < -1e-6).any() or (high > 3 + 1e-6).any():
        raise ValueError(f"{label} exceeds the three-block envelope: {low} to {high}")


def render_review(root, game, stage, animation_code, review_frames):
    root, stage = Path(root).resolve(), Path(stage).resolve()
    stage.relative_to(root)
    if stage != root / "generated/ground-scanner-review/.current-build":
        raise ValueError("Render Worldspike into its managed staging directory")

    folder = stage / "c-worldspike"
    skeleton = folder / "skeleton.shape.json"
    temporal = folder / "temporal.shape.json"
    skeleton_model = json.loads(skeleton.read_text(encoding="utf-8"))
    temporal_model = json.loads(temporal.read_text(encoding="utf-8"))
    clip = next(clip for clip in temporal_model["animations"] if clip["code"] == animation_code)
    end = clip["quantityframes"] - 1
    phases = {name: review_frames[name] for name in ("rest", "winding", "charged", "impact", "spent")}
    check_envelope(skeleton_model, "Skeleton")
    for frame in sorted({*phases.values(), end}):
        check_envelope(apply_animation(temporal_model, animation_code, frame), f"Frame {frame}")

    parser = build_parser()
    size = 500
    common = [
        "--vintage-story", str(game), "--mod", str(root),
        "--strict-textures", "--orthographic", "--orthographic-scale", "4.75",
        "--camera-target", "1.5,1.5,1.5", "--light-direction", ".6,.8,-1",
        "--background", "#242A31", "--size", f"{size}x{size}",
    ]
    all_views = "isometric,front,back-right,left,right,top"
    skeleton_dir = folder / "fixed-render-skeleton"
    temporal_dir = folder / "fixed-render-temporal"

    def render_temporal(frames, *options):
        # The clip authors every frame. Give the still renderer just the
        # requested keys so its per-image shape copies stay small.
        requested = set(frames)
        keys = [key for key in clip["keyframes"] if key["frame"] in requested]
        if len(keys) != len(requested):
            raise ValueError("Every Worldspike still needs an authored frame")
        preview = folder / ".photoshoot-frames.json"
        preview.write_text(json.dumps({
            **temporal_model, "animations": [{**clip, "keyframes": keys}],
        }), encoding="utf-8")
        try:
            return run(parser.parse_args([
                *common, "--model", str(preview), "--animation", animation_code,
                "--frames", ",".join(map(str, frames)), *options,
            ]), root)
        finally:
            preview.unlink()

    run(parser.parse_args([
        *common, "--model", str(skeleton), "--views", all_views,
        "--output", str(skeleton_dir),
    ]), root)
    render_temporal(tuple(phases.values()), "--views", all_views, "--output", str(temporal_dir))

    def temporal_still(view, frame):
        return temporal_dir / f"{view}-{animation_code}-{frame:g}.png"

    panels = [("Skeleton", skeleton_dir / "isometric.png")]
    panels.extend((PHASE_LABELS[name], temporal_still("isometric", frame)) for name, frame in phases.items())
    make_sheet(stage / "worldspike-phases.png", panels, columns=3, size=size)
    drive_stills = render_temporal(
        (phases["winding"], phases["charged"]), "--views", "left",
        "--camera-target", "1.3125,1.85,1.94", "--orthographic-scale", "2.4",
        "--light-direction=-1,.85,-.25",
        "--ghost", "raked-buttress-*=.15", "--ghost", "thrust-crown-*=.15",
        "--ghost", "rear-upright-*=.15", "--ghost", "crown-joint-*=.15",
        "--output", str(folder / "drive-cutaway"),
    )
    make_sheet(stage / "worldspike-drive.png",
               list(zip(("Drive cutaway while winding", "Drive cutaway at full charge"), drive_stills, strict=True)),
               columns=2, size=size)

    # Sample the slow hoist at 6 fps and every frame around the drop.
    impact = phases["impact"]
    release = review_frames.get("release", max(phases["charged"], impact - 14))
    samples = sorted({*range(0, end + 1, 5), *range(release, min(end, impact + 7) + 1),
                      *phases.values(), end})
    clip_dir = folder / "clip"
    files = render_temporal(samples, "--views", "isometric", "--output", str(clip_dir))
    markers = [(0, "rest"), (1, "winding"), (phases["charged"], "charged"),
               (release, "release"), (impact, "impact"), (phases["spent"], "spent")]
    images = []
    font = ImageFont.load_default(size=20)
    for frame, path in zip(samples, files, strict=True):
        name = next(name for threshold, name in reversed(markers) if frame >= threshold)
        images.append(captioned(path, "Worldspike   " + PHASE_LABELS[name], size, font))
    images.append(captioned(skeleton_dir / "isometric.png", "Worldspike   Skeleton", size, font))
    times = [round(frame * 100 / FPS) * 10 for frame in samples]
    durations = [after - before for before, after in zip(times, times[1:])] + [260, 1250]
    images[0].save(stage / "worldspike-cycle.gif", save_all=True, append_images=images[1:],
                   duration=durations, loop=0)


def captioned(path, label, size, font):
    image = Image.new("RGB", (size, size + 40), BACKGROUND)
    ImageDraw.Draw(image).text((16, 9), label, font=font, fill=(248, 236, 215))
    with Image.open(path) as still:
        image.paste(still.convert("RGB"), (0, 40))
    return image


def make_sheet(path, panels, *, columns, size):
    font = ImageFont.load_default(size=21)
    rows = (len(panels) + columns - 1) // columns
    sheet = Image.new("RGB", (columns * size, rows * (size + 40)), BACKGROUND)
    for index, (label, image_path) in enumerate(panels):
        tile = captioned(image_path, label, size, font)
        sheet.paste(tile, (index % columns * size, index // columns * tile.height))
    sheet.save(path)
