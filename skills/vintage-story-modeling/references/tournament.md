# Sol model and animation tournament

Use when the maintainer requests competing Sol designers and agent judging. Follow the modeling skill's review-only boundary and repository graphics rules throughout.

## Entrants and rounds

- Start three independent Sol entrants, using the current available Sol model unless the maintainer names a version. Use fresh, compact contexts containing the brief, repository guidance, API entry points and owned source path. Keep at most three worker instances and three competing branches active. Do not add a fourth entrant in another wave. Refine, replace or split branches within those three slots.
- Give each entrant a materially different design question, leaving room for invention. Share dimensions, purpose, visual references, material ladder, animation timing and constraints. Avoid four variations of the same silhouette.
- Each entrant owns one Python module under `graphics/review/`. One coordinator owns compilation, the fixed managed review directory and the score ledger. Never have designers overwrite one another's files or rebuild a shared directory concurrently.
- Run at most five judged rounds. After each, reject unworkable branches, retain strong ideas, and send precise feedback to fresh Sol instances or split a promising design into two different feedback directions. A new round requires implemented changes and new evidence; rereading or rescoring unchanged work is not a round.
- Stop early when there are convincing, distinct finalists and further rounds would mostly polish or converge them. Do not fill the round limit for its own sake.

## Evidence and judging

Score each dimension from 0 to 5. Give modeled mechanism a weight of two and each other dimension a weight of one, for a maximum of 40. Record the seven raw scores, weights, weighted total, evidence and decision in a compact ledger. Preserve historical scorecards under their original rubric rather than silently rescoring them.

| Criterion | What earns a high score |
| --- | --- |
| Implementation creativity | A distinctive mechanism and silhouette that explain the feature's purpose and can be built with the engine's cuboids. |
| Modeled mechanism (double weight) | A complete modeled path from power source through transmission, guides and actuators to the useful action. Shafts, meshing teeth, cams, followers, links and bearings have correct connections, motion ratios and support. |
| Execution quality | Deliberate proportions, inspected textures, stable hierarchy, supported mechanisms and consistent detail scale. |
| Interesting without clutter | A clear focal point, readable negative space and details that reward a closer look without hiding function. |
| Adherence to existing designs | Gearwright's timber structure, justified wear materials, Vintage Story texture density and familiar construction cues. |
| Clipping and clearances | Sampled transformed geometry clears independent mechanisms and frame, with explicit justified bearing/contact exceptions. |
| Animation quality | Purposeful phases, plausible anchoring and transmission, slow travel, holds, settling and a clean loop. |

Use identical cameras, scale, lighting and sampled phases. Inspect front, back, both sides, top and oblique views. Review animation at actual speed as well as meaningful static phases. Score implemented evidence, not the entrant's explanation. A still image cannot establish animation quality.

Require a normal assembly view and a mechanism view with removable covers or a cutaway. Trace the source-to-action path and check the actual modeled contacts and phase relationships. An enclosed box labeled "transmission" does not supply missing internals. Independently moving parts without a modeled drive do not pass this check. Keep the normal silhouette restrained by placing working detail where it belongs, rather than covering an incomplete mechanism with decorative gears.

Treat an incomplete modeled drive, missing textures, unsupported geometry, destructive path ownership and unresolved moving-part collisions as blocking defects regardless of score. Bound and sample complete cycles, including interpolated extrema and the loop boundary. Distinguish intended bearing contact, stationary construction joints and invalid interpenetration; do not suppress a whole group to make a collision report pass. State sampling limits instead of claiming engine validation.

Save the ledger with candidate identity, round, parent lineage, exact source digest, animation duration, scores, observations, failure gates and keep/revise/reject decision. Preserve the brief and refined feedback sufficiently to repeat the next round without inheriting every entrant's history. Keep generated evidence under the one managed `generated/<feature>-review/current/` directory; do not make a directory per round. If eliminated source is needed for reproducibility, keep it explicitly marked as eliminated in the ledger, outside the finalist catalog.

## Delivery

Publish only candidates the coordinator would plausibly recommend for selection. One strong finalist is acceptable; do not show weak designs to make the tournament look productive. The final review catalog, comparison and motion previews contain only finalists. A short ledger can explain why the others were cut without showing their designs.

State what differs between finalists and what each tests, give an honest recommendation and ask the maintainer to choose or revise. Agent grading does not approve runtime promotion. Launch the existing reviewer for the maintainer after generating and checking the final package, without operating its UI. Run the required project and graphics checks; keep unrelated working-tree changes untouched.
