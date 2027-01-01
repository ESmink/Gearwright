# Graphics workflow

Gearwright model authoring uses Python 3.11 or newer. Use the `python` command; it must be available to agents. NumPy 2.x and Pillow 10-12 are required for the CPU photoshoot, and PySide6 Essentials is required for the interactive reviewer. The repository does not install Python or its dependencies.

The PowerShell wrappers discover Python in this order: `-PythonPath`, `GEARWRIGHT_PYTHON`, `python` on `PATH`, then `py -3` on Windows. A missing interpreter or library produces one direct error. Set up dependencies outside the repository from `tools/graphics/requirements.txt`.

## Workshop materials

Use the six recipes in `graphics/recipes/` for the common surfaces. Keep the shapes and contact faces specific to the machine. Apply `graphics.models.parts.workshop_finish.finish` once, after assembling the inventory pose and splitting the moving meshes. Match the texture aliases on the block or item that supplies the atlas. The renderer can look up a different atlas from the one used by a standalone shape.

| Surface | Where it belongs |
| --- | --- |
| Oiled timber | Frames, shaft beds and posts. Run the grain along the member. Keep a cut end distinct from a long face. |
| Planed timber | Worktops, guides, handles and other surfaces worn smooth by use. |
| Worked copper | Pipe walls, vessel jackets and the rift ring. Place tarnish in joints and use plate on rolled or rubbed edges. |
| Forged iron | Grates, straps, fire doors and parts carrying a load. Keep the specified steel on pressure fittings. |
| Brushed brass | Instrument rims and small hardware. Leave bronze bearings, gear teeth and steel springs in their own materials. |
| Kiln brick | Furnace and firebox walls. Align courses across adjoining pieces, including the lintel and jambs. |

Keep dynamic plank species, rock choices, liquids, glass and temporal gears intact. Let the moving parts tell the player what the machine is doing. The pale marks travel with the rift ring, for example. Both the ring and its facing lose the same sectors when it breaks.

### Inspect the whole workshop

Run these commands from the repository root after building the graphics. The gallery reads the compiled shapes, the mounted pipe assemblies and the offscreen rift preview. The last check needs a working OpenGL 3.3 context. The CPU photoshoot alone cannot show the live shader.

```powershell
. 'tools/Common.ps1'
$game = Find-VintageStoryInstall ''
$env:PYTHONPATH = 'tools/graphics'
python -m gearwright_graphics.cli inventory --root . > 'generated/model-pass-inventory.json'
python 'tools/graphics/audit_workshop.py' --inventory 'generated/model-pass-inventory.json' --vintage-story $game
python -m graphics.review.waterworks --vintage-story $game
python -m graphics.review.rift_support --vintage-story $game
python -m graphics.review.rift_window --vintage-story $game
python 'tools/graphics/check_rift_window.py' --scene 'generated/rift-window-review/current/B/fixed-render-shop'
python -m graphics.review.workshop_finishes --inventory 'generated/model-pass-inventory.json' --vintage-story $game
```

Open `generated/workshop-finishes-review/current/index.html` for the gallery. The full audit under `generated/photoshoot/whole-workshop/index.html` has six views per visible shape and five poses per clip. The offscreen scene uses the real shaders over a fixed view. Confirm the result in a running world when checking the game’s camera, depth pass and graphics settings.

## Daily loop

Find and inspect source textures before authoring:

```powershell
.\tools\graphics\Find-GameAsset.ps1 -Type Texture -Query "wood/planks/oak"
```

Edit one logical family in `graphics/models/`. The inventory command below lists the current definitions and their outputs. A definition may emit several runtime shapes and named review scenes.

Validate the definitions, inspect the exact owner of every runtime shape, and run the focused tests:

```powershell
python -m gearwright_graphics.cli validate --root .
python -m gearwright_graphics.cli inventory --root .
python -m unittest discover tests/graphics
```

Build textures first and then every model definition:

```powershell
.\tools\graphics\Build-Graphics.ps1 -PythonPath python
```

Build one family with `-Model fluid_pipe` or one project-relative definition with `-Definition graphics/models/fluid_pipe.py`. `-Recipe` remains available for individual texture recipes. Generated shape JSON under `assets/gearwright/shapes/` is reviewable build output; do not hand-edit it. A full build fails if two definitions claim the same output; full validation fails if a runtime shape has no definition owner. Ordinary mod packaging never executes Python.

After a model change is approved, update only its changed semantic fixtures with `python tools/graphics/update_model_contracts.py --model <family> --shape <exact-runtime-shape-path>`. Repeat `--shape` for each approved output. Review the fixture diff; this command does not approve a model or update unrelated shapes.

## Authoring contract

Definitions use Vintage Story model units: 16 model units equal one block. `Vec3` values in definitions are model units. UV rectangles are texture pixels. Animation offsets are model units. Renderer camera coordinates are block units and never appear in model definitions.

The authoring API supports named cuboids, parent/child hierarchies, non-rendering pivots, explicit or automatic box UVs, six faces, quarter-turn UV rotation, glow, shade, gradient shade, render passes, scales, constructive arrays, collars, frames, and copied components. Only cuboid geometry that Vintage Story shape JSON can represent is accepted.

Child cuboids use Vintage Story's local-coordinate convention: their `from`,
`to`, and `rotationOrigin` values are relative to the parent element's `from`
coordinate. A pivot at `(8, 8, 8)` therefore takes children authored around
the local origin. The reviewer applies the same parent translation as the
game.

The compiler supports per-texture sizes; elements, children, bounds, rotations, origins, and scales; face UVs, rotation, glow, and reflective mode; and complete Vintage Story animation metadata. It rejects meshes, curves, booleans, non-finite values, invalid faces, unsupported rotations, missing animation targets, unsafe paths, and duplicate names, codes, or output owners.

## Human review loop

The optional [Sol tournament mode](../skills/vintage-story-modeling/references/tournament.md) starts three independent designs, grades implemented geometry and motion, and refines or eliminates branches for at most five rounds. The modeled source-to-action mechanism has double weight and must be complete, including parts under covers. Only credible finalists enter the final review catalog. The historical cartography-table trial is reproduced with `python -m graphics.review.cartography_table --vintage-story <installation> --render --motion` and opened with `python -m gearwright_graphics.review_model --review generated/cartography-table-review/current`. Set `PYTHONPATH=tools/graphics` before these commands. Its score ledger is `graphics/review/cartography_tournament.json`; those historical scores use the earlier six-criterion rubric and do not certify the newly required internal mechanism.

New model and animation work starts under `generated/<feature>-review/`. Keep a short `README.md` there that names each candidate and explains the meaningful differences. Generate comparable stills with the photoshoot, then use the desktop reviewer to orbit the shapes and scrub animations before choosing one. Only an approved candidate moves into `graphics/models/` and runtime assets.

Before freezing a mechanism for final renders, record the radial support, axial retention and frame load path for each shaft, free pulley, sliding quill and guided carrier. A collision audit cannot detect a missing bearing or retaining collar. Check selector contact and clutch/brake face gaps from the posed cuboids, including handoff frames between integer keyframes. Finish this support review before spending time on dense audits and full motion renders.

Install the reviewed dependencies in the Python environment or virtual environment used for graphics work:

```powershell
python -m pip install -r tools/graphics/requirements.txt
```

Launch the newest slingshot review package, or name another package explicitly:

```powershell
.\tools\graphics\Review-Model.ps1 -PythonPath python
.\tools\graphics\Review-Model.ps1 -PythonPath python -ReviewPath generated/<feature>-review
```

If PowerShell script execution is disabled, start the same app directly:

```powershell
$env:PYTHONPATH = "tools/graphics"
python -m gearwright_graphics.review_model --review generated/<feature>-review
```

The reviewer keeps one OpenGL viewport alive. It loads a shape once, updates animation poses in memory, uses a depth buffer for opaque and cutout geometry, and draws sorted transparent faces afterward. Left-drag orbits, middle- or right-drag pans, the wheel zooms, the view buttons provide exact sides, and Fit model restores framing. Switching candidates preserves the camera and the selected state when that state exists in both candidates, so mounting arrangements can be compared directly. Copy review reference puts the selected package, candidate, state, animation frame, and camera on the clipboard so approval points to an exact view. The candidate list refreshes when shape files change.

The OpenGL preview is closer to the game's depth, culling, nearest-texture sampling, and flat directional lighting than the photoshoot. Vintage Story remains authoritative for atlas behavior, particles, dynamic lighting, and runtime animation startup.

Animation scrubbing prepares the mesh topology and UVs once per shape. Frame changes transform the cached vertices in bulk and update one persistent GPU buffer; transparent triangles retain separate draw ranges for camera sorting. Rapid slider events apply only the latest requested pose before drawing. Restart an already-open reviewer to load tooling changes.

Measure CPU frame preparation against the previous full-rebuild path without opening a window:

```powershell
python tools/graphics/benchmark_reviewer.py --model assets/gearwright/shapes/block/passive-fluid-pump-mechanism.json --animation pressure
```

The benchmark checks three poses against the diagnostic geometry, then reports median and 95th-percentile times for pose evaluation, vertex packing and upload bytes. GPU drawing and UI timing are excluded. Use `--model` with a larger review shape to check complex mechanisms.

## Photoshoot

`tools/vs_photoshoot.py` is the compatibility entry point for the deterministic NumPy/Pillow still renderer. Use strict textures for acceptance; every unresolved game texture must be fixed or supplied through an explicit logical override.

```powershell
python tools/vs_photoshoot.py --vintage-story <game-directory> --mod . --model assets/gearwright/shapes/item/sprinkler-brass.json --strict-textures --views front-right,top --size 640x480 --output generated/photoshoot/sprinkler
python tools/vs_photoshoot.py --vintage-story <game-directory> --mod . --scene passive_fluid_pump:side-tank-active --animation pressure --frames 0,14.5,29 --contact-sheet --output generated/photoshoot/passive-pressure
```

Useful controls include named views, `--camera-position`, `--camera-target`, `--orthographic`, `--orthographic-scale`, `--lighting`, `--labels`, `--only`, `--hide`, `--ghost`, `--explode`, and contact sheets. Manifests record logical assets and review settings without absolute game, mod, output, Python, or user paths. The photoshoot remains useful for comparable fixed evidence; it is not the interactive approval surface.

## Native pose comparison

Compare the CPU review's cuboid corners with the installed SDK's `ShapeElement.GetLocalTransformMatrix` before trusting collision results for a new mechanism. The probe uses the model's animation version, hierarchy, static rotations and animated poses. It diagnoses transform differences; it does not validate animation blending, shaders or live playback.

```powershell
$env:PYTHONPATH = 'tools/graphics'
python tools/graphics/prepare_pose_probe.py --model 'generated/<feature>-review/current/<candidate>/assembly.shape.json' --animation register --frames '0,29.5,59.5,89.5,119' --output 'generated/<feature>-review/sdk-pose-probe.json'
dotnet run --project tests/Gearwright.Contracts/Gearwright.Contracts.csproj -c Release -- --model-pose-probe 'generated/<feature>-review/sdk-pose-probe.json'
```

A mismatch means the CPU render and its clearance audit do not establish the native pose. Keep static axis orientation on a parent and animate an unrotated child pivot when that avoids unsupported transform combinations. Report remaining differences explicitly; do not increase the comparison tolerance to hide them.

For an arm stamp, also supply `--contact-element`, `--contact-frame`, `--target-u` and `--target-v` to the probe preparer. Include that seated frame in `--frames`. The SDK check compares the native sole's centre against the existing runtime map plane and normalized marker coordinates, including the map's viewer-facing horizontal axis. At least four sole corners must seat against the surface, allowing the image's 0.005-model-unit separation from the paper. Use the mechanism's collision and seated-contact audit to verify physical support throughout the dwell.

For a procedurally posed, skinned model, also check the real SDK tessellator's vertex and joint-ID streams after skinning and the renderer's world/facing transform. Keep bind vertices in the same canonical coordinate system as the inverse bind matrices, then apply facing once to the assembled result. Visibility fixtures may stub GPU uploads; deformation fixtures must exercise native tessellation. The cartography regression checks all four facings, six waypoint targets and approach, contact, lift and return poses with:

```powershell
dotnet run --project tests/Gearwright.Contracts/Gearwright.Contracts.csproj -c Release -- --cartography-renderer
```

Its OpenTK references come from the discovered SDK and remain test-only dependencies. Native mesh positions verify deformation; in-game checks still establish final atlas, lighting and appearance.

## Output ownership and cleanup

- `graphics/models/` contains the checked-in source of runtime shape JSON.
- `graphics/review/` contains checked-in, explicitly non-runtime workflow fixtures with fixed managed output paths.
- `assets/gearwright/shapes/` contains checked-in compiler output packaged with the mod.
- `generated/model-review/` contains disposable compiler manifests.
- `generated/<feature>-review/` contains human-review candidates and stays until a decision is recorded.
- `generated/photoshoot/` contains disposable still renders.

List exact runtime ownership with `python -m gearwright_graphics.cli inventory --root .`. Remove only caches with `.\tools\graphics\Clear-GraphicsArtifacts.ps1`; pass `-Scope Photoshoots`, `-Scope Reviews`, or `-Scope All` only when those human-facing artifacts are intentionally disposable. Python packages belong in the selected Python environment, never under `generated/`.

## Delivery

Texture recipes remain under `graphics/recipes/` and use logical `domain:path` references. Package contents include runtime assets only; definitions, tests, requirements, manifests, and review images are development files.

Inspection glass uses a uniform tint at 25% opacity. Split panes reuse or crop the same texture with different UVs, so painted borders, gradients and glints expose their joins. Keep the shared glass texture uniform; frames and face lighting provide its edges and depth.

The approved legacy definitions label glass with shape pass 1; the engine calls this `OpaqueNoCull`, which discards low-alpha pixels. `InspectionGlass.TerrainShape` clones terrain shapes and selects the native `Transparent` pass for glass-only elements. Pneumatic glass uses the native animated OIT shader with an identity joint and the renderer's existing bone transforms. Its OIT callback must preserve the engine's weighted blending and disabled depth writes. The photoshoot cannot verify engine render-pass or SSAO behavior; the SDK contracts check these paths.

Run `tools/Test-Project.ps1 -RequireBuild` and then `tools/Install-Mod.ps1` before delivery. Perform final in-game checks when proportions, UVs, rotations, particles, or runtime behavior matter.
