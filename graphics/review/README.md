# Review sources

The maintainer approved the folding waypoint arm and exposed gearbox for integration. `graphics/models/parts/cartography_table.py` records the exact reviewed assembly/source hashes and owns the runtime partitions, with reusable geometry in `cartography_arm.py`, `cartography_gearbox.py` and `cartography_frame.py`. Runtime targets and timing come from the server; the client evaluates only joint transforms on its existing mesh. Review builders remain confined to generated decision packages. The preceding drafting-underframe source is retained as `_cartography_drafting_parked.py` for historical review reproduction.

`cartography_astra_gearbox.py` builds the current Astra cartography revision at `generated/cartography-astra-review/current/`. A bronze 12-tooth pinion drives three 24-tooth oak wheels beneath the table. Independent clutches and brakes select the shoulder, forearm and stamp-cam outputs; retained shafts and three direct belts carry their motion to the preserved arm. The exposed state includes the complete lower mechanism, and `gear-mesh.json` records a repeating tooth-period contact sweep. With `PYTHONPATH=tools/graphics`, run `python -m graphics.review.cartography_astra_gearbox --prepare --step .5`, then `python -m graphics.review.cartography_astra_gearbox --vintage-story <installation> --render --motion`, followed by `python -m graphics.review.cartography_astra_gearbox --publish`. Preparation and rendering use `.current-build/`; publication checks the audit digest and replaces the one current review package. This does not promote the model into the mod.

`cartography_astra_arm.py` retains the preceding folding-arm reference and supplies its unchanged waypoint kinematics, upper mechanism and shared audit/render helpers. Its two-axis arm reaches the selected waypoint, presses normally through a supported cam stroke, and parks behind the unchanged live-map surface. Six parameterized demonstrations include all four corners. `cartography_astra.py` retains the earlier Geneva proposal and shared cuboid review primitives.

`cartography_table.py` owns only `generated/cartography-table-review/current/`. It packages the selected finalists of the temporal cartography-table Sol tournament, including the source digests, clearance evidence, comparable stills and full-duration motion previews. Entrant modules `cartography_drafting.py`, `cartography_triangulator.py`, `cartography_atlas.py` and `cartography_wayfinder.py` are design sources, with eliminated branches recorded in `cartography_tournament.json`. The catalog includes only the coordinator's shortlist. Rebuild with `python -m graphics.review.cartography_table --vintage-story <installation> --render --motion` and `PYTHONPATH=tools/graphics`, then open the package with the standard reviewer. This is a model and animation decision package; marker storage, sharing and machine integration await a separate runtime implementation after maintainer selection.

`pneumatic_smart_receiver.py` owns only `generated/pneumatic-smart-receiver-review/current/` and preserves the approved D3 reference. Its approval hash is recorded in `graphics/models/pneumatic_smart_receiver.py`; reusable printer geometry lives in `graphics/models/parts/jonas_printer.py`. Runtime promotion adds the outward 1.35-unit feed and thicker Receiver linkage. Following in-game feedback, `PneumaticPrinterPaper` replaces the illustrative dots with measured item-name prefixes, a smaller x and actual order quantities. Its grain and receipts follow a continuous path over the flat web and octagonal reel faces; ten saved receipts cover that path. Four server-validated sample/target rows follow `PNEUMATIC-TUBES-DESIGN.md` sections 3.6 and 8.2. Every committed order starts its own saved print cycle. The original reference study includes tuning cylinders, resonators, Jonas parts, archive machinery and historical counting/music-roll sources. Rebuild the approval package with `python -m graphics.review.pneumatic_smart_receiver --vintage-story <installation> --study --render` and `PYTHONPATH=tools/graphics`. To inspect the actual dynamic paper, export `--printer-preview generated/photoshoot/smart-receiver-paper` from the contracts and run `python tools/graphics/render_printer_paper.py --vintage-story <installation>`. The runtime model is installed for maintainer feedback in-game; review builders remain confined to their managed output directory.

The router A clearance revision trims the rack above the lower temporal wheel and carries the rotary table on four cardinal supports over crossed base beams. The drive cutaway includes that foundation. Tube guides end at y=12.5 and carriage guides at about y=12.8; full-length slider shoes retain one-third engagement at full lift. Return cartridges sit outside the slider shoes on their own base feet. Complete-cycle gear/frame clearance and guide overlap are checked numerically.

`pneumatic_router.py` owns `generated/pneumatic-router-review/current/`. The maintainer approved A's reinforced single-door carriage, fixed rear stop, shortened guides and repaired temporal-wheel clearance. The manifest records the exact approved reference hash. Its docking shoe raises the aligned sealed tube shutter; passive spring cartridges return it. Two temporal gears drive the table and rack through iron meshes. Matched port frames stand on bolted base supports; the strongest input feeds the low header and every output. Assembly, mechanism, drive, bypass, airflow, wall-mount, two-connections, second-inlet and three-outputs states remain available. Rebuild with `python -m graphics.review.pneumatic_router --vintage-story <installation> --render` and `PYTHONPATH=tools/graphics`.

Approved runtime promotion is in `graphics/models/pneumatic_router.py`. It removes representative cargo and neighbouring context, adds independently controlled butterfly pivots and conditional unused-tee caps, trims base crosspieces to meet the frame and central spine, and recesses base glazing from the brass faces. The common renderer infers roles from pipes, poses the anticipating carriage and passive shutters, draws real cargo, and pulses only the upper temporal gear when holding a lost parcel. Output filters, priorities and round-robin policies are implemented in the mod. Tests freeze the approval hash and runtime semantics, explicitly verify the base repair, audit all table headings and mounts, and retain the complete-cycle gear/frame, shutter-contact and guide-engagement checks. Review builders still write only their managed review directories.

The pneumatic surface repair retains the approved A mechanisms. Its glazing sits 0.04 model units inside the mating metal planes, inventory extensions meet the original rims without duplicating their walls, and terminal cuffs/spigots occupy consecutive axial intervals. The inventory-port review records original approval hashes separately from these requested repairs; its audit now checks fixed glass/metal coplanarity as well as moving-part clearance.

The approved pneumatic A receiver, narrow A sender and full-height A accumulator are now promoted through `graphics/models/pneumatic_transport.py`, together with B's straight and elbow piping. Review builders still write only their managed packages. Runtime promotion removes representative cargo and uses the real hosted stack, preserving the approved hardware and animation tracks. The notes below retain the design-decision history; current runtime behavior is documented in the handbook and Pneumatic Item Transport Wiki page.

`pneumatic_inventory_ports.py` owns `generated/pneumatic-inventory-ports-review/current/`. The maintainer approved **A — brass sleeve**; B's iron shoe is retired. Exact reference hashes live in `PORT_APPROVALS` in the runtime definition. A replaces branch glass with brass, adds spigots reaching 2.25 model units past the block boundary, and uses recessed dark liners to hide inventory surfaces and sender startup. The same fitting mounts on straight/elbow outlets and coexists with either endpoint branch. Receiver back glass now clears the gate shaft/key, and the two closed stops meet the wear edge without overlap; a full-cycle moving/fixed cuboid audit has no intersections. Review states include native chest context when an installation is supplied. Rebuild with `python -m graphics.review.pneumatic_inventory_ports --vintage-story <installation> --render --audit` and `PYTHONPATH=tools/graphics`. Only the runtime compiler writes packaged assets.

Files here build managed human-decision packages. They are development sources, never runtime mod assets.

`pneumatic_accumulator.py` owns `generated/pneumatic-accumulator-review/current/`. Only selected A remains: a larger leather reservoir with 8.75 units of lid travel reaching the full block height, a broad scale guide with a sliding reader, and three compact sockets fitted to the Automatic Bellow. The inspected native spout is 1.5-square, centred at y=10.4 and projects 3 units into the receiver; the new leather-lined sockets match it with small side and tip clearances. The tube outlet retains the 7-unit collar at y=8 and adds a glass neck. Assembly, mechanism, ports and connected-bellow states include empty/half/full poses and the `charge` animation. The connected view reads the actual native body and approved automatic attachment. Run `python -m graphics.review.pneumatic_accumulator --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`, then open `python -m gearwright_graphics.review_model --review generated/pneumatic-accumulator-review/current`. The manifest records selected A's basis; tests cover native fit, full-height travel, fold joints, compact clearance, scale motion, default rest and managed replacement. Runtime integration remains pending.

Sender A's narrowed assembly is now approved at SHA-256 `fee034d4eea28d6a4b379841e6d2b68a853f2a7316d9a43709d3a4e698a661f9`; its manifest and hash regression preserve that exact shape. The branch review described below is closed. It remains useful alongside receiver A1 as the approved style reference while the accumulator is chosen.

Every review builder writes its temporary package below `generated/<feature>-review/.current-build/` and atomically replaces one fixed `generated/<feature>-review/current/` directory. Do not write candidates to `assets/gearwright/`, and do not create a new revision directory for each run. `runtimePromotion: true` in a review manifest means that the approved reference is eligible for a separate, explicit runtime promotion; it does not change the review package's output directory.

`pneumatic_sender.py` owns `generated/pneumatic-sender-review/current/`. Only approved A remains. Its glass branch is 5.2 units wide and deep, with fitted glass shoulders, a full-size tray and supported guides. The tray retains 0.8 units of side clearance, 0.75 units of depth clearance, its 6.2-unit stroke and direct 8:10 temporal-to-iron drive. Assembly, mechanism, drive-detail, installed and pass-through states include the complete `send` animation. Run `python -m graphics.review.pneumatic_sender --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`, then launch `python -m gearwright_graphics.review_model --review generated/pneumatic-sender-review/current`. Tests preserve the exact approved shape, working meshes, tray/cargo clearance and managed output boundary. Inventory handoff, dwell control, sealing and runtime integration remain separate work.

Receiver A1 is now approved at assembly SHA-256 `be424a07b652259f211efecbb0ea8d122def1b7c05d561e16a84abb345d90bb0`. The receiver manifest records the exact approved reference, and a hash test preserves its geometry while the sender is designed. The package remains useful as the approved style reference; runtime integration has not yet occurred.

`pneumatic_receiver.py` owns `generated/pneumatic-receiver-review/current/`. The maintainer selected A1's weighted-return cam and requested compact gearwork with thicker vanilla-style gears. Only A1 remains, with its selected reference hash recorded in the manifest. Inspected native metal, temporal and wooden gear models guide the broad cross spokes, faceted rims, block teeth and temporal lattice body. Gear rims and teeth are 0.80 units thick; new depth extends outward to retain the 0.13-unit temporal hub-to-bearing gap and the cam's 0.138-unit recess into the frame. Native iron/brass plate textures finish the wheels. Its eight temporal teeth directly drive a 14-tooth iron left-roller wheel, which drives the 14-tooth brass right-roller/cam wheel. Both rollers remain powered. The model retains B piping, inspected glass/brass/iron/leather materials, supported keyed shafts, recessed bearings, a fitted glass port, a one-block footprint, and complete gate opening, dwell and weighted return. Assembly, exposed mechanism, cam-detail, installed inventory-cutaway and parked pass-through states remain available; the render board includes a close side view of the housing fit. Native reference renders live under `current/vanilla-reference/`. Run `python -m graphics.review.pneumatic_receiver --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`, then launch `python -m gearwright_graphics.review_model --review generated/pneumatic-receiver-review/current`. Geometry checks cover thick keyed wheels, moving parts against front supports and glass, the marked gaps, compact layers, non-mating temporal/brass clearance, working tooth meshes, cargo, follower, roller direction, bearings, gate reset and managed replacement. This remains a design package; traction, adjustment, sealing and jam behavior still require runtime work.

`pneumatic_direct_line.py` owns `generated/pneumatic-direct-line-review/current/`. The original A timber lift, B rotary pocket and C slide lock compare complete no-junction families: intake, straight/elbow glass tubes, sender and end receiver. Only B piping is now preferred; the active machines remain unapproved and receiver work continues in `pneumatic_receiver.py`. Nine states per family include an assembled line and loading/catch poses. The inventory boxes and cargo cube are schematic context; bellows and storage are existing equipment. Run `python -m graphics.review.pneumatic_direct_line --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`. The comparison and three detail boards accompany strict-texture front/back/side/top/bottom renders. Geometry tests protect the original one-block bounds, empty sender mainline, loading clearance and review-only output path.

`large_bellows_frame.py` owns `generated/large-bellows-frame-review/current/`. The maintainer approved original A with horizontal rails at the top of the native base, retaining A's original brace height, bearing seats and top crosspiece. Runtime geometry is in `graphics/models/parts/large_bellows_frame.py`; `a-braced-uprights/rest.shape.json` is the approved reference. Rejected revisions are removed. The base footprint, oak grain and thin plank construction are retained, with shallow inside relief to clear the leather. The lower chamber now breathes during top drive. The generator checks the frame against the animated body and drive every five degrees, plus the new rails against the other frame boards, and renders seven views at four phases. Run `python -m graphics.review.large_bellows_frame --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`.

`large_bellows.py` owns `generated/large-bellows-review/current/` and reads the bellows body from the installed game. A is approved and promoted: bottom drive uses a reinforced oak pitman, reducing rocker and short lift links. `large_bellows_top.py` adapts the same construction to drive the top board directly, while the lower board follows suction upward and drops to refill on the return stroke. The both-shafts state selects only the lower linkage. Rope and wraparound alternatives are removed. The lower drive's upper reservoir follows incoming air minus nozzle outflow. Review states cover one-sided and through shafts and a shared pump; the generator checks native board attachment points and shaft, frame and chamber clearance every five degrees. Run `python -m graphics.review.large_bellows --vintage-story <installation> --render` with `PYTHONPATH=tools/graphics`. Runtime attachment geometry is owned by `graphics/models/large_bellows.py`; the original game body is never copied into tracked assets. The upper attachment moves inward along the board to clear the shaft throughout the stroke.

`lateral_drive_mount.py` owns only `generated/lateral-drive-mount-review/current/` and reproduces approved A with the requested centering. One rod sits at zero; two, three and four rods use the minimum practical symmetric group at 1.4-model-unit spacing. The runtime source is `graphics/models/parts/reciprocating_drive.py`. States include one pump, opposed and adjacent pairs, three pumps, four pumps and the isolated dry mechanism. Both shaft forms keep rotating pins clear of bearing windows, guides and crossheads. `lateral_drive_clearance.py` checks transformed cuboids against neighboring devices, the shaft and each rod's own crosshead and pressure head; its default sweep samples every degree. The manifest records approval and runtime promotion; B has been removed.

`reciprocating_pump_refinement.py` owns `generated/pump-refinement-review/current/` and reproduces approved A. Its folded copper pipes descend 0.9 model units inboard so the complete terminal collars remain exposed underneath. The continuous wet body removes intersecting walls and the out-of-block inlet shadow; its floor rises 0.495 units to match the simulation's clearance volume. The crank, piston, roof checks and oak cradle retain their geometry. Runtime geometry lives in `graphics/models/parts/reciprocating_pump_wet_end.py`. The review includes a constant-height two-litre surface, displacement-driven discharge/refill, contact poses, neighboring pipes and an illustrative blocked-output hold. Run `python -m graphics.review.reciprocating_pump_refinement` with `PYTHONPATH` set to `tools/graphics`, then open the package with the standard reviewer. B is removed; the manifest records the approval and requested narrower pipes.

`pipe_wood_supports.py` owns only `generated/pipe-wood-supports-review/current/` and reproduces the approved C design from `graphics/models/pipe_wood_support.py`, including the requested single diagonal braces and insulated crate mode. Twelve reusable parts build endpoint collars on pipe faces, one diagonal on each empty side and bottom, a sparse top, inset narrow-board lining, and a frame spanning all six block boundaries. The frame directly meets walls, ground, and adjacent frames. On open frames, a pipe above removes the platform; a terminal upward connection omits its middle plank. Insulated frames have recessed panels with openings sized for pipe ends, nozzles and sprinklers. Eighteen states include runs on both horizontal axes, a vertical elbow, a junction, all six ports, a sprinkler, the actual upward barrel nozzle, and six insulated assemblies. Tests check transformed wood/pipe intersections for all 64 port layouts with and without lining, nozzle clearance on all six faces, matching frame rims and collars across block boundaries, and both open top variants. Run `python -m graphics.review.pipe_wood_supports --render` with `PYTHONPATH` set to `tools/graphics`; this uses the standard photoshoot to produce seven fixed views per state and a labeled contact sheet. Open the package with `python -m gearwright_graphics.review_model --review generated/pipe-wood-supports-review/current`.

`small_flywheel.py` owns only `generated/small-flywheel-review/current/`. It reproduces the four exact 3×3×1 candidates used to choose the completed Small Flywheel. E4 (`model-e4-iron-eight-way-frame`) is the approved runtime design. Omit `--approved` to compare the archived candidates, or pass that candidate ID to reproduce the closed decision package.

The current set keeps E1 through E3 and adds E4: eight straight stripped-oak arms enclosed by a large octagonal iron socket frame, with narrow iron straps continuing along the unbent arms.

`slingshot_workflow.py` owns only `generated/slingshot-review/current/`. Each run replaces that fixed directory, so repeated review rounds do not create new revision trees or orphaned scripts. The generated ownership manifest records the source, candidates, and decision.

`overrunning_coupling.py` owns only `generated/overrunning-coupling-review/current/`. Its locking-interface round keeps the approved A2 frame, four wooden input supports, and three-arm orbit while comparing three complete tooth-and-pawl pairs: a fifteen-position smooth brass ramp with a restored long hook, a twelve-pocket reinforced-oak ring with thin brass glide plates and a broad drop bar, and a nine-point swept wheel with the concept-art crook. Option A now uses one narrow bronze contact stick truncated at the former club shoulder, carries its visible follower cap with that stick, overlaps the oak rim and thin brass tire to hide sectional gaps, and gives the diagnostic tooth pass four explicit recovery frames after its frame-23 peak. The circled clevis side plates are removed, and every flat locking shoulder meets its pawl on an exact shared plane. Full-assembly, isolated-interface, isolated-input, and isolated-output states remain review-only until the maintainer approves one pair.

`lateral_motion_system.py` owns only `generated/lateral-motion-review/current/`. A7 remains the animated double-acting reference, A9 the unframed one-block baseline, and A10 the accepted two-block bottom-fed design. A11 removes A10's lower service block while retaining the three-unit crank throw, six-unit stroke, eight-unit piston, glass chamber, and centered side-face connections at y=-16. It does not enter the chamber through those side walls: each 4-by-4 line turns into a flush shared-wall drop, runs inward at y=-21.25, then turns up through its own uncapped 3-by-3 reservoir-floor port. The slightly recessed inlet check lifts into the chamber on suction without entering the piston envelope, and the outlet check drops into its riser on pressure. A low oak cradle stand now appears only in A11's supported downward-facing pump-bottom, cutaway, and pipe-fit states; side- and upward-facing states show the unframed pump. Broad runners, four short legs, split saddles, horizontal corner struts, stout knees, and local iron plates transfer the vessel load into the block below without surrounding the chamber as a permanent cage. The exact `pipe-fit` state places complete horizontal neighbor blocks at x=-16 and x=16. All three single-acting candidates retain paired output-side air checks, animation, a true one-sided crank, and no visible example liquid. The checks are now vertical and seated directly in two openings on the output half of the split pressure ceiling: the atmospheric intake is nearly flush and opens downward into the chamber, while the exhaust has a short exposed cage and opens upward. The rejected side branches are gone, the output chamber wall is solid, and the complete terminal rim of the main output coupling is bronze, supplying a second restrained direction cue without changing pipe alignment. The recessed rod well keeps its flush bronze stuffing plate; narrowed guides, the inward valve cage, and the piston remain clear through the full stroke. They remain approval-only, and the old automatic-bellows candidate is superseded by the approved large-bellows workflow above.

The normal command reproduces the approved C result. Pass `--open` only to restart the three-candidate workflow test. Approval applies to the fixture, not to a runtime slingshot.

From the repository root:

```powershell
$env:PYTHONPATH = "tools/graphics"
python graphics/review/small_flywheel.py --root .
python -m gearwright_graphics.review_model --review generated/small-flywheel-review/current

python graphics/review/slingshot_workflow.py --root .
.\tools\graphics\Review-Model.ps1 -PythonPath python -ReviewPath generated/slingshot-review/current

python graphics/review/overrunning_coupling.py --root .
.\tools\graphics\Review-Model.ps1 -PythonPath python -ReviewPath generated/overrunning-coupling-review/current

python graphics/review/lateral_motion_system.py --root .
.\tools\graphics\Review-Model.ps1 -PythonPath python -ReviewPath generated/lateral-motion-review/current
```

The slingshot is a test fixture for reviewing models and animations. Do not copy it into `graphics/models/`, `assets/gearwright/`, or gameplay code.

`cartography_drive_options.py` owns `generated/cartography-drive-review/current/`.
It compares three independent temporal source wheels with a main temporal drive
and a second temporal cam selector. Both retain the accepted map and waypoint arm.
The selector exposes its clutch rods, brake rockers and return leaves, with longer
stopped handoffs so the quarter-turn shifts can be inspected. This is a new review
decision; the integrated cartography model stays unchanged pending selection.

`cartography_travelling_source.py` owns `generated/cartography-traveller-review/current/`.
Option C replaces the lower gearbox and archive with three direct shaft sockets
and one travelling temporal gear. Its own power operates a walking rack pinion
and a withdrawal cam through two small onboard belt branches. The accepted upper
map and waypoint arm remain, with the capture clutches latched so the brakes can
hold the direct shafts while the source moves. C remains review-only.

`cartography_meshing_carriage.py` owns `generated/cartography-meshing-review/current/`.
The C3 revision uses two temporal wheels: one walks the carriage along its rack,
and the other stays at a fixed height and freewheels into three toothed rod ends
before taking load. The compact layout restores the map shelf and uses the
existing upper clutches with one shared A/B input belt. It has no cam rail,
follower, vertical guide or lowering mechanism.
Its complete waypoint cycle targets five to six seconds, with quick carriage
shifts, a short stamp contact and immediate return.

`cartography_direct_pulse.py` owns `generated/cartography-direct-review/current/`.
Option D replaces carriage selection with three compact, direct temporal inputs.
It preserves C3 arm-action timing and the map shelf. A reversible helical stamp
cam gives a 0.4-second down/contact/return pulse; source switching takes one frame.
It trades one extra temporal gear for the removal of carriage and engagement delays.
The reinforced revision ties all three pylons into the tabletop underside and
rear frame. Paired mounting blocks, three rear stays and short frame knees have
measured seated joints. D's arm, switching and stamp timing remain unchanged.
The maintainer approved reinforced D for runtime integration. Its exact geometry
is now owned by `graphics/models/parts/cartography_direct.py`; the existing table
shape codes and saved documents remain unchanged. The review builder remains a
historical reference and never writes runtime assets.

`ground_scanner.py` owns `generated/ground-scanner-review/current/`. The package
records the selected C skeleton and the animated Worldspike temporal kit from
`worldspike.py`. Pass `--vintage-story` with the game installation path to render
matched phase stills, a rear drive view and a timed clip before publication.

The maintainer selected B, the gravity ram carrying granite ballast. Rebuild
the approved review from the project root with
`python -m graphics.review.worldspike_winding_review --vintage-story <installation> --motion`
and `PYTHONPATH=tools/graphics`. Open `generated/worldspike-winding-review/current`
in the reviewer. **Wind under load** shows working shaft speeds and a power
interruption. **Charge travel** scrubs the full lift. **Release** shows the
split nuts opening and the striker meeting the ground shoe.

`graphics/models/parts/worldspike_gravity.py` owns the geometry and the selected
reference digest. The runtime mesh samples the same gear ratios and drop.
Fully wound, its input has made more than 28,600 turns. The native renderer
reduces angles after double-precision interpolation. Its short playback buffer
uses work confirmed by the server and holds when updates stop.

### Steam workshop

The approved B greenhouse heater and D brick cooking station have a separate decision package. Run
`python -m graphics.review.steam_consumers --vintage-story <installation>` with
`PYTHONPATH=tools/graphics` to rebuild `generated/steam-consumers-review/current/`.
`heaters.png` shows the header grille on a sealed wall and on the floor.
`cooking.png` shows the brick cooking station and its side and bottom pipe connections.
`cutaways.png` exposes the exchanger and cooking coil. Working GIFs preview their exhaust.
`grates.png` shows the approved G surface and the seated pot. `grate-details.png`
shows the four crosswise slots from above and the five copper passes beneath them.

With `PYTHONPATH=tools/graphics`, run `python -m graphics.review.steam_workshop --vintage-story <installation>` to rebuild `generated/steam-workshop-review/current/`. The approved B kettle starts on one firebox. A row of four kettles uses a single row of four fireboxes. A filled 2×2 kettle merges into a shared chamber. The same footprint accepts a second kettle course. The package compares those layouts and the approved copper, ceramic-clad and riveted iron finishes. It includes the greenhouse radiator, hotplate, vanilla hopper feed and quarter-phased engine cylinders. See `boilers.png`, `cutaways.png`, `materials.png` and `equipment.png`.

For the modular engine design review, run `python -m graphics.review.modular_steam_engine --vintage-story <installation>` with the same Python path.
`generated/modular-steam-engine-review/current/comparison.png` shows the approved B counterweighted webs loose and installed.
`motion.gif` shows a short- and a long-stroke cylinder on the same shaft. `cutaway.gif` exposes the moving piston.
The assembly, sizes, materials and layouts sheets show the placement sequence, the independent bore and stroke choices, the three cylinder finishes and the compound receiver.

Run `python -m graphics.review.boiler_service --vintage-story <installation>` to rebuild the approved service hatch, flush kettle seat and square cylinder union. The open and closed views are in `generated/boiler-service-review/current/hatches.png`.
