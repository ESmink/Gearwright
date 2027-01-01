# Gearwright sound decisions

The maintainer reviews sound in-game. Implement the best current choice, build,
and install it so feedback comes from normal play. Standalone audition clips
are optional diagnostics.

| Kind | Maximum range | Design |
| --- | ---: | --- |
| Constant noise | 2 blocks | Audible at normal head height beside the machine, while still fairly quiet. Avoid persistent tones, sharp textures, and annoying repetition. At least 180 seconds of varied source content before repeating. Examples: Automatic Bellow, water streaming, airflow. |
| Irrigation water | 5 blocks | Quiet but audible below overhead sprinklers and irrigators and across nearby crops. Full near-field gain through 2.5 blocks, then a gentle fade. At least 180 seconds of varied source content. |
| Informational | 5 blocks | Restrained volume, distinct textures, softened transients, and enough duration to represent the whole visible mechanism. Follow actual motion and pause when it stalls. Examples: pressure creaks and Sender or Receiver work. |
| Warning | 20 blocks | Normal volume, with a somewhat sharper attack. A future pipe burst belongs here; this rule does not add pressure damage. |

Use original synthesis or sounds from the installed Vintage Story game. You
may trim, layer, filter, pitch-shift, time-stretch, or reshape a game sample's
envelope to match a machine's materials, motion and timing. For example, the
irrigation sounds use filtered excerpts of the game's watering and pouring
recordings. Keep the existing Pixabay recordings out of new sound work and
preserve their public asset codes, files, and attribution until removal is authorized.

Keep range and playback defaults in `code/Audio/MachineSoundPolicy.cs` aligned
with this table. Long loops need actual varied content; changing pitch or volume
on a short recording is not enough. Continuous playback must fade near the
range boundary and stop when the player moves outside it. Release audio on
unload and removal. Play informational cues only for authoritative work that
actually proceeds, and rate-limit pressure creaks.

## Cartography Table

The approved D mechanism uses finite material contacts, with no idle
hum or continuous loop. Arm teeth have short iron/brass seating and softer
wood/leather bearing detail; the helical cam has a lower, damped loaded contact.
Clutch handoffs are small dry seats. The stamp is a rounded paper/wood thump
with a short settling tail, allowed to finish across the following clutch.
Four independently composed variants per action avoid identical repeated
contacts without changing pitch or animation timing.

`CartographyTableSoundController` follows the same authoritative frame and
waypoint plan as the rig. Angular contact spacing follows its eased arm/cam
motion; the paper strike occurs only at the end of forward stamp descent.
Reverse withdrawal emits reversed-motion contacts without a new paper strike.
New or late work establishes a baseline; skipped frames, distant work and
returning into range never enqueue past contacts. Stalled or parked work,
session reset, unload and replacement release voices and decoded clips.

The table uses the informational gain of 0.34 and a single five-block fade,
with the source at the facing-transformed desk centre. There are at most two
voices per table and eight loaded table sound banks per client. These short
recordings represent individual contacts, not constant machinery beds.

The shared audio build regenerates the table alongside the other machines.
`tests/audio/test_cartography_sounds.py` checks source variation, decoded
duration, edges, headroom, damping and spectral balance. The C#
`CartographyAudioFixture` checks live timing, reverse and late work, range,
stall/release behavior, source position and voice budgets. In-game listening
remains the check of their naturalness and final mix.

## Worldspike

The selector uses a small brass detent, damped handle contact and wooden
panel response. Its four 0.18-second variants play locally at gain 0.25 when
the player changes a target. Opening the panel and receiving state updates
must not play selection sounds.

The winding train has four 0.32-second recordings of an iron cog loading
its maple wheel, followed by quiet bronze screw-nut contact. Each turn of the
worm advances the bronze wheel by one tooth and triggers one cue while the ram
is winding, about 80 seconds apart at reference speed. Read the signed travel
of the connected axle and count a tooth every 64 input turns. Changing the
charge with the debug command produces no contact sound. Use a two-block range and gain 0.34.

Four 0.65-second release variants follow the lever, the two bronze nut halves
clearing the screw, and the stop at the end of the cam's throw. Impact has four 1.8-second variants: a rounded iron shoe
contact, a deep broadband ground body and irregular wood-and-ground settling.
The release uses a five-block fade at gain 0.34. The impact is a warning
cue with a 20-block fade at gain 0.55.
Play release and impact only at their authoritative motion boundaries; late
arrival or re-entering range must not replay an old strike. The impact tail
may finish while the machine returns to Skeleton.

The shared build also checks these sixteen files. Each variant uses different
recorded material and contact detail. Decoded peaks stay below 0.3 for the
controls and hoist and below 0.8 for the impact. The ground layer carries
most of the energy below 500 Hz.

## Workshop music

*The Last Turn* is a two-minute instrumental made with OpenAI Sound. The
listening revision opens with a 96 BPM clockwork pulse. Wooden cogs and
short iron gear runs from a separate Sound take mark changes of phrase,
then slow to a final latch after the strings fall away. The decoded master
measures about 0.102 RMS with a peak of 0.715. The soundtrack and Resonator
share one 48 kHz stereo Vorbis file, separate from the machine loops.

`WorkshopMusicTrack` uses the client's normal surface music selection,
volume and repeat limits. It allows indoor play at any hour in the main
world. Its starting priority of 1.05 lets it try before ordinary tracks
with priority 1. Its playback priority stays at 1. It skips active music
and checks loaded blocks at most once every 15 seconds when eligible.
Three machines within eight blocks give one chance in ten. Count lines
of machines along one wall and mixed workshops with ordinary gears,
transmissions, drives or powered tools. Exclude filler blocks, axles,
pipes and tubes. After a roll, wait until the engine has played another
track or five minutes have passed. Native cooldowns and repeat rules
still apply. The Resonator reads the same file directly from
`gearwright:tuningcylinder-lastturn` and needs no nearby machinery.

## Workshop sounds

The 2026-12-25 pass adds original Sound recordings of an iron lever and
stop in a wooden gearbox. The edited source `sources/workshop-catches.wav`
contains four 160 ms takes each of the throw, return, latch and heavy bolt,
in that order. The generator selects the corresponding take for each work
variation. It filters and damps each cut separately before mixing it with
the existing frame, leather and gear layers at the original contact times.
No live service or private Sound files are needed to rebuild the effects.

The throw accents the Sender's top stop, Receiver gate closure, Router
gate, Comparator brake and Worldspike release. The return adds the lighter
movement on the other stroke and the settling sound of a dropped casting.
The short latch fits the pump valves, Router preparation, casting gates and
Cartography Table clutch. Only the bloomery door uses the heavier bolt.
The first pass left the continuous layers unchanged. The maintainer
could barely hear a difference during play.

The listening revision uses `sources/mill-gears.wav` from OpenAI Sound.
The bank holds four 360 ms wooden loads, four 360 ms returns and four
680 ms iron rolls. Mix different rolling sections through the four-minute
flywheel and pump recordings. Give the Sender lift, Receiver gate and
roller feed, and Router turn distinct gear travel within their original
timings. Pump valve clicks combine a short wooden load with the latch.

The hub, bellows link and steam crank use the two-block contact player at
up to 0.32 gain. Their two contacts per revolution follow the shaft in
either direction, with a 240 ms minimum interval. The steam piston reverses
at a quarter and three quarters of a turn. Only a fitted or integral engine
plays the stroke. A bare shaft stays quiet. Keep the bellows link out of
the four-minute air layer so the link stops with the drive. Pump closures
use up to 0.32 gain scaled by 0.9 for wet checks and 0.55 for dry reversals.

| Source | Trigger |
| --- | --- |
| Shaking Table | The server reports washing and the deck reverses at a quarter or three quarters of an axle turn. Wood and wet grit land together. |
| Process Vat | A pair of paddle passes per turn while stirring a full batch. A resting or finished batch stays quiet. |
| Clockmaker’s Comparator | The vise seats at frame 12 and the brake releases at 86. Six contacts per driven spindle turn follow the live axle in either direction. A stationary or disengaged spindle stays quiet. |
| Opening bloomery | The door moves during the first 0.6 seconds of heating and feeding. The rake scrapes during the sweep and more softly on return. A bloom hits the anvil only after placement succeeds. |
| Casting | Taps and gates clack on actual changes. A pour starts once at the receiving mold. The hopper sounds only after taking a hardened casting. |
| Heating | A quiet fire follows the furnace fuel or active bloomery heat. A firebox or burner bank plays one fire at its service hatch or inlet. Lighting the bank adds a short rush. |
| Rift machinery | Bearings follow the generator drive. Steam follows the powered fork. The ring sounds on reaching full opening. A breach sounds once on the existing transition to a wreck. |

The deck, paddles and comparator drive use the two-block contact controller
at gain 0.20. Bearings, steam and fire use the existing bounded loop player.
Each loop contains 240 seconds of changing material. The other actions use
the five-block informational range and gain 0.34. Only the breach reaches 20
blocks at normal gain. Keep the four rupture takes near 0.19 decoded RMS,
about 6 dB above their original mix. Limit decoded peaks below 0.80 and
50 ms RMS to 0.43. Play this warning once when the ring ruptures.
Later waves of rifts do not repeat it. All contact variants have the same duration. No audio
state is saved. The client tracks visible movement and the server broadcasts
discrete actions after successful state changes.

## Accepted feedback (existing machinery)

- 2026-10-03: Standalone clips are difficult to judge. Implement the best guess
  and let the maintainer listen in-game.
- 2026-10-03: Adopt the 2/5/20-block categories and the three-minute minimum
  for continuous source content. Keep constant noise quiet and avoid monotone
  or sharp sounds.
- 2026-10-03: Do not use the existing third-party recordings in new audio work.
- 2026-10-03: The first continuous pass was inaudible. Raise close-range
  audibility and remove stacked attenuation while retaining the two-block cap.
- 2026-10-03: Informational sounds were slightly loud, much too short, and
  did not represent the models. Lower their gain and synthesize full mechanical
  phases from the approved models and animations rather than generic clicks.
- 2026-10-03: The revised timing was better, but air still sounded like static
  and was slightly loud; other machines mostly sounded like constant rubbing.
  Lower airflow and replace sustained broadband mechanical textures with
  damped material contacts, stick-slip gate movement, roller compression,
  quiet gaps, and several variations of each work sequence.
- 2026-10-03: The contact-based pneumatic/hydraulic revision is passable for
  now. Keep it as the provisional baseline and add the Small Flywheel,
  Reciprocating Pump and Overrunning Transmission. Extending the generator
  retains the accepted synthesis seeds and playback settings.
- 2026-10-07: Improve the current generated effects substantially and give
  them more detail. Refine the original synthesis throughout the catalogue:
  distinct material bodies, quiet surface motion, contact rebounds, frame
  settling, changing air pressure and layered liquid motion. Keep existing
  action timing, playback gains and range limits. This is a new implementation
  for in-game evaluation; it has not yet received listening approval.
- 2026-10-07: Irrigation is inaudible and its range is too small; ordinary
  pipe flow sounds like creaking at low pressure. Extend only sprinkler and
  irrigator water to five blocks, strengthen their water body, and remove
  pitched cavity sweeps from ordinary pipe flow. Creaks require two continuous
  seconds strictly above 100 kPa and stop when pressure falls to 100 kPa or
  below. Exactly 100 kPa and brief pressure spikes produce no creak.
- 2026-10-07: A loaded Overrunning Transmission can falsely report freewheeling
  after shaft speeds synchronize or during loaded tooth recovery. The tooltip,
  pawl pose and sound must use the server solver's engagement state. Independent
  speed comparisons must not release a pawl that is still carrying load.
- 2026-10-07, later listening pass: Creaks still start too early; transmission
  and irrigation have artificial tones, harsh repeated clicks and too much
  constant noise. Supersede the 100 kPa/two-second setting with five seconds
  strictly above 500 kPa, full intensity at 2000 kPa, lower gain and a 20–90
  second pressure-dependent cooldown. Replace irrigation bubble synthesis with
  filtered, recomposed installed watering/pouring detail. Replace the ratchet's
  resonant brass and flex layers with short dry contacts and quieter intermittent
  bearings. Keep the server engagement source and the existing ranges.
- 2026-10-08: The new mix is much better. Make irrigator pouring quieter and
  less frequent, and remove the rapid start/stop effect; the sprinkler does
  not have this problem. The irrigator recording itself fell below 20% of
  its overall RMS 3.84 times per second, spending 32.8% of its duration there.
  Replace its separated short pours with overlapping 1.8–3.4-second watering
  excerpts. Compensate their overlap so boundaries do not pump the volume.
  Add independent, quiet 0.22–0.48-second pour accents every 7–14 seconds.
  Keep the sprinkler composition, runtime gains and range unchanged.

- 2026-12-12: Remaster all active mod sounds to remove artificial chirps.
  Include missing sounds for the previous workshop additions. Replace the
  pitched contact bank, gate sweeps and bubble oscillators with processed
  Vintage Story material. Keep the approved irrigation arrangement and apply
  a light treble cut at matched level. Preserve the existing playback gains,
  source durations and motion phases. Listen to the decoded assets in matched
  groups and check the actual mix in game with the maintainer.

Record subsequent feedback here, update the rules in `AGENTS.md`, and adjust
the relevant sounds, policy constants, and tests together. Listening judgment
belongs to the maintainer; automated checks establish signal and playback
properties, not realism or pleasantness.

## Current motion and gain mapping

Continuous playback uses gain 0.5, with airflow reduced to 0.4. Flywheel,
pump mechanism and transmission bearings use 0.32, 0.36 and 0.16 respectively.
It has full
near-field gain through 1.25
blocks and a smooth fade to silence at two blocks. The engine reference
distance is 1.9 blocks, so it does not apply another fade throughout the
audible near field. A small outer interval keeps engine distance models valid.
Irrigation instead retains full near-field gain through 2.5 blocks and fades
to silence at five, with a 4.9-block engine reference distance. Its source
level is about 0.05 RMS for sprinklers and 0.043 for irrigators, with playback
gain 0.5: lower than the rejected
0.075–0.080 synthetic beds, with recorded wet detail and no added hiss floor.
An active sprinkler or irrigator uses its dedicated water layer instead of
also loading the ordinary pipe bed, preserving nearby voice capacity.
Machine audio uses the sound-effects volume setting. Informational work uses
gain 0.34; pressure creaks use gain 0.03–0.16 after five seconds above 500 kPa.
Their severity rises gradually to 2000 kPa. They stop at 500 kPa or below and
repeat every 60–90 seconds just above onset, or 20–30 seconds at full severity.
These are listening thresholds; they do not add pressure damage.

The Small Flywheel follows its live network speed and eight-spoke phase,
including coasting on its standalone network. Its four-minute source combines
diffuse rim air, wooden bearing motion and short rolls of damped iron.
The pump bed has leather and iron motion. Transmission bearings use sparse,
soft bearing movement without discrete modal pings. These beds have no fixed pitched hum or independent valve
or pawl rhythm. Runtime still supplies recurring contacts from live motion.

The Reciprocating Pump reads the same presentation frame as the piston and
checks. A four-minute dry mechanism bed follows piston travel; the shared
water and air recordings are mixed only for actual intake or delivery throughput.
Dry-side stroke reversal and wet-check closure produce one softened contact
cluster, with four variations. A stalled piston fades its mechanical layer;
actual intake or discharge can keep flowing through an open displayed wet
check, including paused filling and stored-pressure release. Remaining
wet-check movement can still close once. Recurring valve contacts
stay within two blocks.

The Overrunning Transmission has a quiet four-minute intermittent bearing source.
Freewheeling clicks follow the drop at each relative tooth boundary. Three
120-degree-spaced pawls on the 15-tooth ring share that phase, so they sound
as one cluster, not three unrelated rhythms. Equal-speed shafts have no
ratchet clicks. The tooltip, pawl pose and sound share a transient server lock
snapshot, including its handedness and both network IDs. Changes are limited
to ten updates per second; a one-second heartbeat initializes late observers.
Missing, expired or mismatched state suppresses contacts until a current
snapshot arrives. Loaded phase correction cannot create freewheel clicks.
Engagement/release changes use a separate four-variation,
0.4-second cue at up to five blocks, with gain 0.17 and a softer release.
The seating contact decays within 0.17 seconds; the rest of that compatible
cue is quiet. Freewheel ticks include a 30 ms codec lead-in, decay before
0.07 seconds and
use gain at most 0.12, scaled by relative shaft motion. Engagement cues have
a 0.75-second cooldown so repeated state changes cannot form a rattle.
Direction changes, missing networks and frames over 0.25 seconds rebase
instead of replaying missed contacts. Sources skip excess events, retain at
most one active contact voice, and release cached variations after two idle
seconds or on leaving range; at most eight contact sources are retained per
client alongside the existing eight-loop limit. All playback is client-only
presentation and adds no saved fields; the transient lock packet is described
in `COMPATIBILITY.md`.

Recurring contact clusters supplement the four-minute continuous source
content; their rate is set by visible motion rather than looping a short
recording. The source build checks contact resonance and softened peaks.

| Mechanism | Content duration | Audible motion |
| --- | ---: | --- |
| Sender | 1.6 seconds | About five eased tooth contacts follow each rack stroke, with a frame stop, a low air launch, and a lighter empty return. Frames: rise 0–150, launch 180–240, return 250–360. |
| Receiver | 1.6 seconds | Fourteen geared contacts over the cam cycle, short gate flexes, an item catch and soft leather roller compression. Frames: gate opening through 110, arrival 115–145, fall 145–190, feed from 190, gate closure 235–355. |
| Router preparation | 0.4 seconds | Gate movement and carriage alignment follow preparation. An already aligned carriage has no invented turning sound. |
| Router transit | 1 second | Catch, gate closure, indexed carriage turn, gate opening and launch follow `PneumaticRouterMotion`. |
| Plain outlet arrival | 0.9 seconds | Sliding and settling after committed chest insertion; it does not imitate a powered gate or tray. |
| Pressure creak | 1.8 seconds | A longer irregular strain texture, with a soft attack and rate-limited playback. |

The source timings come from the approved model definitions, their review
frames, and the runtime progress calculation. Client work audio reads the
replicated mechanism phase, including Sender empty return. It resumes at
the current phase after a stall or range change and releases on parking or
unload. It never drives simulation or creates a new saved field.

Air and bellows combine original pressure swells with recorded breaths,
leather and frame detail. Filtered creek and waterwheel passages overlap
inside pipes. Outlet water has more open splashes. Sprinklers and irrigators
use `survival:sounds/effect/watering-loop.ogg` and
`survival:sounds/effect/water-pour.ogg`. The generator removes rumble and bright
spray hiss, then composes different excerpts, lengths, overlaps and wet impact
groups. Sprinklers have crossing ribbons of fine spray; irrigators have
continuous overlapping water with much quieter occasional pouring accents.
The irrigator body is leveled separately from its sparse pours, which use
0.008–0.012 RMS locally and are not normalized across their silent intervals.
Neither adds synthetic bubble pitches
or a continuous noise floor. All continuous sources contain four minutes
of actual evolving content, with a soft peak ceiling to keep sparse droplets
from overwhelming their quieter detail.

The material bank in `workshop_foley.py` takes short cuts from the installed
game. Gear faces, the body carrying the load and the stop are separate
layers. Gate strain uses pieces of a creaking frame. The ratchet keeps a
short, dry pawl edge. A book closing and turning pages give the stamp its
paper contact. Stone fragments and heavy metal sit over a low, unpitched
ground layer for the Worldspike. Every variation changes the recorded detail
while keeping its mechanical timing.

The build audits clipping, seams, short-term loudness, high-frequency energy,
airflow variation and contact dynamics. It also measures the share of total
energy carried by the strongest bin at or above 250 Hz in overlapping 40 ms
windows. This follows a moving whistle that a full-file spectrum can hide.
A fraction above 0.18 fails the build. The decoded tests apply a tighter
limit to recurring contacts that sounded especially pitched. Short
Vorbis cues use 20 ms pages to retain encoder preroll timing and their full
decoded duration. Work contacts are clipped at the end of a cue; only loop
content wraps. All assets are encoded and checked in staging before promotion.

`python -m unittest discover tests/audio -v` checks the decoded catalogue's
sample counts, softened edges, varied long content, distinct work variations
and Sender launch/return phases. Irrigator checks also bound decoded quiet
gaps and short-term surges, plus the pour layer's gain and spacing.
`python tools/audio/inspect_loop_continuity.py <recording.ogg>` reports the
50 ms envelope independently of the playback controller. Runtime contracts
verify that a minute of ten-per-second irrigation state updates starts and
seeks only once, brief pressure dips retain that voice, and sustained loss
of pressure or leaving range still releases it.
`tools/Test-Project.ps1` includes these checks.
They do not establish how natural or pleasant the result sounds in-game.

The two Large Flywheel mounts use the same local bearing loop as the Small
Flywheel, with six spoke passages per turn. The optional bell is a quieter
60-block warning. The client follows the rendered shaft below the selected
RPM and plays one strike when the rocker returns to the skirt in either
direction. A stopped wheel cannot trigger a strike. The sound fades with
distance from the bell itself. Other warnings retain their 20-block range.

`python tools/audio/flywheel_bell.py --build --preview` synthesizes a single
padded contact and a 2.4-second metal decay with a dominant mode near 423 Hz.
The preview comes from decoding the shipped Ogg. Check its attack and tail
by ear. The generator checks the onset, peak, dominant frequency, high band
and late energy separately because this bell deliberately sustains a note.
The Guided Roller Clutch stays seated when a branch stalls. Its light rubbing
and periodic attempts to regain grip make no extra sound. The existing quiet
bearing loop follows shaft travel.

For a matched-gain comparison, run
`python tools/audio/review_machine_sounds.py --capture` once before rebuilding.
It preserves the machine folder under `generated/workshop-audio-review/current/before/`
and refuses to overwrite an existing baseline. Run the same script without
arguments after building for matched WAV reels and a cue timeline. The
`--inspect` option takes the installed assets directory and names relative
to `survival/sounds/` without the extension. It reports source envelopes and
exports short listening excerpts. The `--profile` option takes the same
directory and compares finite cue measurements with the captured baseline.

Rebuild all three catalogs with `tools/audio/Build-MachineSounds.ps1`. The script
discovers Vintage Story or accepts `-VintageStoryPath`. To rebuild one family
directly, pass `--build --game-assets <assets-directory>` to that generator.
Each manifest records the logical source references and hashes it used.
Verification with `-Verify` needs the audio dependencies and the packaged
recordings. It does not read the installed sources.
