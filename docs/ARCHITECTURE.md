# Road Law LS - architecture

Road Law LS (assembly `CodeRoute.dll`, script type `CodeRoute.LawScript`) gives GTA V story mode a
traffic-law layer modelled on California: the player gets fined or pulled over for speeding, running a red
light and driving the wrong way, but only when a witness (a patrol officer or an automated camera) actually
saw it. It is a ScriptHookVDotNet 3 script (C# 5, .NET Framework 4.x, no external dependency besides SHVDN).

The project rule "restrictions apply to NPCs, never to the player" has one explicit exception here: this mod
fines the player. Everything it does to the player is a consequence (a fine, points, a stop), never a block.

## Problem and approach

GTA V has a wanted system for crimes but nothing for ordinary traffic offences. The mod needs three things
the game does not expose:

1. A speed limit per road. The game has none, so the mod reuses the street-name table of Human Traffic AI
   (the sign that mod draws): `Rules.Classify` maps a street name to `RoadKind`
   (Fwy 105, Hwy/Route 89, Rd 72, Blvd/Ave 64, other 48 km/h; 65/55/45/40/30 mph).
2. The colour of a traffic light. The signal state cannot be read, so the mod infers "red" from NPC drivers:
   a car with `IsStoppedAtTrafficLights` ahead of the player, going the same way, means the light is red.
3. The direction of a lane. It is read from the road graph (`GET_CLOSEST_ROAD` edge + lane counts) and
   self-calibrated against NPC traffic (see "Wrong way").

The code is split into a pure rules layer and an engine layer:

| File | Role |
|------|------|
| `src/CodeRouteRules.cs` | `Rules`: every number and decision, no GTA reference. Classification, limits, fines, points, stop chance, radar geometry, red-light verdict, wrong-way geometry, camera placement hashes, agencies, the stop conduct ladder, save-file format. |
| `src/CodeRouteScript.cs` | `LawScript` core: config, main tick, records, mail and bank debits, save/load, "when the law looks away" (`Blocked`, `Enforceable`). |
| `src/Detect.cs` | Road reading, patrol scan, speeding witnesses, red-light watch, wrong-way detection and calibration. |
| `src/Cameras.cs` | Red-light and speed camera discovery, props, enforcement, flashes. |
| `src/TrafficStop.cs` | The traffic stop state machine and the radar-trap patrol. |
| `tests/CodeRouteTests.cs` | Console bench for `Rules` (110 checks). |

## Main loop

`OnTick` runs every frame and is wrapped in try/catch (a failure logs `TICK_ERROR` and backs the timers off):

1. If a stop is active, `StopTick` runs first, in its own try/catch: a stop that throws is ended, so it can
   never freeze detection, mail or saving.
2. `DrawFlashes` renders camera flashes (`DRAW_LIGHT_WITH_RANGE`).
3. If the player is driving an enforceable vehicle and the law is not looking away, `DetectTick` schedules
   its sub-checks on their own timers: road read 250 ms, patrol scan + speeding 300 ms, red lights 200 ms,
   camera check 200 ms, wrong way 500 ms. Otherwise `ResetDetect` drops half-built evidence.
4. Slow timers: camera discovery 1 s, radar-trap roll 30 s, mail 4 s, save 3 s (only when dirty).

Throttling matters: the target machine has integrated graphics, so nothing heavy runs per frame and the
native out-arguments (`OutputArgument`) are allocated once and reused.

## When the law looks away

`Blocked` disables enforcement when the player is dead, in a mission, has any wanted level, is a cop
(`PedType.Cop`, covers LSPDFR), is on duty according to Rage Bridge V (`RageBridge.OnDuty`), is in a
cutscene or character switch, or Tactical Pursuit is active (`TacticalPursuit.Phase` non-zero).
`Enforceable` excludes bicycles, boats, helicopters, planes and trains, and emergency vehicles running their
siren (CVC 21055 exemption). A wanted level means the real police are already on the player, so no stack-up.

## Offences and witnesses

**Speeding.** Patrols near the player (`ScanAround`, 160 m) are marked or unmarked units with a free cop
driver; persistent cars are skipped unless they are our own trap car. A patrol sees speeding by radar
(Doppler beam, 12 degree half-angle, 150 m, front and rear antennas, reading +/- 1 mph) from 10 mph over, or by
sight (70 degree half field of view, 90 m, pacing with a 2 mph margin) from 20 over. Line of sight is checked with
`HAS_ENTITY_CLEAR_LOS_TO_ENTITY`. Each patrol decides at most once per 20 s; `Rules.StopChance` picks the
clear-cut and the dangerous (25 % at 10 over up to 97 % at 100 mph), scaled by `Strictness`.

**Red light.** `RedLights` arms a watch when NPC cars are waiting at a light ahead in the same direction; only
the head of the queue counts (cars further back stay put for seconds after green). When the player is 4 m
past the front car, it waits 2 s and checks whether those cars are still stopped. `RedLightVerdict` then decides:
straight/left through a red is `RedLight`; right turn after a full stop is legal (CVC 21453(b)), a rolling right
above 15 km/h is `RightOnRed`. Cars in the next lane only count for going straight (separate turn arrows). A dead signal published
by City Works LS (`CityWorks.DeadSignals`, within 45 m) cancels the offence: a dead signal is an all-way stop.

**Wrong way.** Every 500 ms `RoadEdge` reads the closest road edge and its forward/backward lane counts.
`Rules.WrongWay` compares the velocity with the edge (one-way: against the lanes; two-way: on the left of the
centre line by more than 2.5 m). Junctions (`VNP_JUNCTION` flag 128) are ignored. The offence is confirmed after
3 s and 40 m on a one-way, 8 s and 120 m on a two-way (overtaking is legal). `Calibrate` samples up to 3 NPC
cars per tick: if NPCs keep "driving the wrong way" on one-way edges (`FlipLanes`), the lane counts are swapped;
if more than 1 in 10 NPCs looks wrong-sided on two-way roads (`TwoWayUnreliable`), two-way detection is switched
off for that area. Both transitions are logged (`LANES`, `TWO_WAY`).

An offence goes through `Report`: patrols that saw it may stop the player; otherwise a red-light camera within 45 m
of the stop line takes a photo.

## Cameras

- Red-light cameras sit on real traffic-light poles (`prop_traffic_*` models) in the cities that still run them
  in real California: Rockford Hills 35 %, West Vinewood 30 %, Burton 15 %, Morningwood 12 %, Richman 10 %
  (`RedLightCameraRate`, decided by a position hash so the same poles are always equipped).
- AB 645 speed cameras sit on fixed road-graph nodes inside Los Santos city zones, streets and avenues only, never
  on freeways. Placement is a position hash against `SpeedCameraDensity` (`GET_NTH_CLOSEST_VEHICLE_NODE_ID`,
  40 nodes per scan), so the same streets are watched every session.
- The 9 cameras of the third-party "Speed Camera Highway" mod are hard-coded as X/Y points; this mod enforces
  them with the real limits (the user leaves that mod's own limits at 500 to avoid double flashes). The mod is an
  optional companion and is not shipped.
- Props are limited to 6 at once, built within 170 m, removed beyond 320 m (`MaxProps`).
- A shot needs a fine > 0 (AB 645: from 11 mph over, $50/$100/$200, $500 from 100 mph; red light $490), a 60 s
  per-camera cooldown, and the player within 25 m (45 m for highway cameras, 45 m of the stop line for red lights).
- A flashed stolen car sends the notice to its owner (no ticket), unless a red-light photo shows the driver (35 %).

## Traffic stop

`StartStop` makes the patrol turn on its lights (siren muted) and escort the player; `StopTick` runs stages 0 to 8:
lights, parking behind, plate check on the MDT (8-20 s), approach to the window (passenger side on freeways and
highways), licence check through dispatch, writing the citation at the patrol door (20-40 s), delivery (or a verbal
warning, `WarningChance`), dismissal, departure. Night stops add a spotlight and the interior light.

`Watch` feeds `Rules.Judge` an observation (`Obs`) every frame: weapon out or aiming, out of the car, phone, engine
still on after the order (the `EngineOnOff` key cuts the engine), car moving. The ladder is `Calm -> Warned ->
Gunpoint -> Arrest`, with `Fled` (30 m at 40 km/h, failure to yield, 2 stars) and `Assault` (aiming or shooting at a cop,
3 stars) as terminal states. `Escalate` ends the stop and sets the wanted level; officers only aim at the player,
combat tasks are given only on `Assault`. A suspended licence, a stolen-car plate hit, or an open warrant
(`Justice.Warrant` > 0) turn the stop into an arrest. An 8 minute watchdog ends any stop, and so does a mission,
a death, a wanted level or a character switch.

Radar traps: every 30 s, a Poisson roll (`TrapsPerHour`) can place a patrol 320 m ahead on the shoulder facing the
traffic (SAHP motorcycle on divided roads, sheriff in the county, LSPD in town), removed when the player is far away.

## Fines, records and mail

Each protagonist has a `Record` (points with timestamps, suspension end, ticket counter, pending `Notice` list)
saved to `scripts\CodeRoute.dossier` (`R|`, `P|`, `N|` lines, `Rules.Serialize/Parse`). Times are real UTC ticks, so
mail and debits keep going between game sessions. Fines follow the 2024 California bail schedule totals. A camera
notice is delivered by phone message after `MailDelayMinutes`, then debited from the Maze Bank balance after
`DebitAfterMinutes`; if the balance is short, the debit is retried every 10 minutes. The record is saved before the
money moves, so a crash cannot charge twice. Points expire after `PointsLastHours`; `SuspendAtPoints` points within that
window suspend the licence for `SuspensionHours`. A red-light camera notice adds its point on delivery, a speed camera
never does. Writes go through a temp file and `File.Replace`; an unreadable file is copied to `.bak_<date>` before being replaced.

## Interop (AppDomain data)

Reads only; the mod publishes nothing.

| Key | Type | Used for |
|-----|------|----------|
| `RageBridge.OnDuty` | bool | skip the player while on duty |
| `TacticalPursuit.Phase` | int | skip enforcement during a pursuit (non-zero) |
| `CityWorks.DeadSignals` | float[] (x,y pairs) | no red-light offence at a dead signal |
| `Justice.Warrant` | int (stars) | warrant found during the records check |

## Test bench

`tests/CodeRouteTests.cs` compiles `src/CodeRouteRules.cs` alone and runs 110 checks without the game: classification
and limits, fine and point tables, legal codes, stop and warning probabilities, radar and view geometry, red-light
verdicts, wrong-way geometry and self-calibration thresholds, camera placement statistics, agency selection,
the conduct ladder, licence points and suspension, notice texts, save-file round trip (including damaged lines), and
random-draw bounds. It proves the rules, not the engine behaviour.

## Limitations

- Engine behaviour is checked only by play: lane direction from the road graph is not reliable everywhere (hence
  the self-calibration and the automatic two-way shutdown), and red lights are inferred, not read.
- Speed limits come from street names, not from per-road data: unusual names fall back to 48 km/h.
- Only one stop at a time; officers use plain `TASK_*` natives, so odd geometry can stall them (the watchdog covers it).
- Highway cameras have no props and a flat-distance test only; their coordinates are fixed for the base map.
- With SHVDN Enhanced the build currently fails to compile: `Vehicle.Create`, `Ped.Create`, `Prop.Create` are missing.
