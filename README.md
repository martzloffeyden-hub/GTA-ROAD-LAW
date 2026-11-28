<p align="center"><img src="docs/media/banner.png" alt="Road Law LS - Speeding, red lights and wrong-way driving get you cited by patrols and cameras" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-ROAD-LAW/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-field--tested-7CFFB2?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-110%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-ROAD-LAW/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">Law & order mods in Los Santos Atelier</a>
</p>

---

**Road Law LS** · Drive like in California and the law answers: a patrol that sees you speeding, running a red light or going the wrong way may pull you over, and speed and red-light cameras flash you and mail a notice to your phone. Fines are debited from your Maze Bank balance and DMV points can suspend your licence.

## Highlights

- Patrols judge speeding by radar (from 10 mph over) or by sight (from 20 over), with a realistic chance of actually stopping you
- Full traffic stop: plate check, officer at your window, citation signed at the door, engine off and hands on the wheel or he draws on you
- Red-light and AB 645 speed cameras on real signal poles and road nodes, with flashes, a delayed phone notice and a Maze Bank debit
- Speed limits reuse the Human Traffic AI street-name table (freeway 105, highway 89, road 72, avenue 64, street 48 km/h)
- Per-character driving record with DMV points, licence suspension and fines that survive between sessions
- Enforces the 9 cameras of the third-party Speed Camera Highway mod by their coordinates (optional companion, not shipped)

## Status

> [!NOTE]
> **Field-tested.** Played in the project owner's game (GTA V Legacy) across several sessions. scripts\CodeRoute.log in the game folder holds 179 lines over 7 game sessions (files dated 2026-11-15 and 2026-11-16, the log itself has times only), with no error or exception line: 38 offences detected, 75 speed-camera flashes, 5 red-light camera events, 18 fines paid, 4 traffic stops. All 4 stops ended in flight or arrest (none reached a citation or a warning), so the full citation path was not seen in the log. The DLL is currently parked in the disabled-scripts folder.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | matching your game build | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |
| Human Traffic AI *(optional)* | any (its speed-limit table is mirrored, no runtime link) |  |
| Speed Camera Highway *(optional)* | any (its 9 camera positions are enforced here; set its own limits to 500) |  |

**2. [Download Road Law LS](https://github.com/martzloffeyden-hub/GTA-ROAD-LAW/releases/latest)** (`GTA-ROAD-LAW-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/CodeRoute.dll
scripts/CodeRoute.ini
```

**3. Play.** Load story mode and press J (configurable, [Keys] EngineOnOff) to cut or restart the engine during a traffic stop (only active during a stop).

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| J (configurable, [Keys] EngineOnOff) | Cut or restart the engine during a traffic stop (only active during a stop) |

## How it works

A SHVDN 3 script splits into a pure rules layer (Rules: limits, fines, probabilities, geometry, save format) and an engine layer. Each tick it reads the road under the player (street name -> limit), finds patrols within 160 m, and checks offences on their own timers: speeding against radar beam and officer field of view, red lights inferred from NPC cars stopped at the light in the player's direction, wrong-way driving from the road-graph lane counts with NPC-based self-calibration. Offences are shown to witnessing patrols (traffic stop state machine with escalation ladder) or to cameras placed by position hashes on real traffic-light poles and fixed road nodes. Notices and points are stored per protagonist in a UTC-timestamped record file written atomically; the record is saved before a debit so a crash cannot charge twice.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| reads | `RageBridge.OnDuty` | from Rage Bridge V | bool: the player is on duty as a cop, so the player is not enforced against |
| reads | `TacticalPursuit.Phase` | from Tactical Pursuit | int: non-zero while a pursuit is active, enforcement paused |
| reads | `CityWorks.DeadSignals` | from City Works LS | float[] of x,y pairs: signals knocked out by a storm, no red-light offence within 45 m |
| reads | `Justice.Warrant` | from Justice LS | int stars of the player's open warrant; > 0 turns a traffic stop into an arrest |

**Player safety.** Nothing in the mod can kill the player. A stop only aims weapons at the player; officers receive combat tasks only if the player aims or shoots at them (Assault). Fines are debited only when the balance covers them, otherwise retried every 10 minutes. Enforcement is paused during missions, cutscenes, character switches, any wanted level, pursuits, on duty as a cop, and for bicycles, boats, aircraft, trains and sirening emergency vehicles. An 8 minute watchdog ends any stop.

## Configuration

Everything lives in `scripts/CodeRoute.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 18 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[General]` `Enabled` | `true` | Master switch for the whole mod |
| `[General]` `Strictness` | `1.0` | Multiplies the chance that a patrol that saw an offence stops you (1.0 realistic, 0 never; clamped 0 to 3) |
| `[Police]` `TrafficStops` | `true` | Allow patrols to pull the player over |
| `[Police]` `SpeedTraps` | `true` | Allow parked radar patrols on the shoulder ahead of you |
| `[Police]` `TrapsPerHour` | `2.0` | Average number of radar traps generated per hour of driving (0 to 20) |
| `[Police]` `MinutesBetweenStops` | `4` | Minimum pause between two traffic stops, in minutes (0 to 60) |
| `[Cameras]` `RedLightCameras` | `true` | Red-light cameras on signal poles in the cities that still use them |
| `[Cameras]` `SpeedCameras` | `true` | AB 645 speed cameras on Los Santos city streets and avenues |
| `[Cameras]` `HighwayCameras` | `true` | Enforce the 9 Speed Camera Highway locations with the real limits |
| `[Cameras]` `ShowCameras` | `true` | Spawn visible camera poles and boxes |
| `[Cameras]` `SpeedCameraDensity` | `0.006` | Share of road nodes fitted with a speed camera in the city (0 to 0.1) |
| `[Fines]` `MailDelayMinutes` | `6` | Delay before a camera notice arrives on the phone, in real minutes (0 to 240) |
| `[Fines]` `DebitAfterMinutes` | `10` | Delay between receiving a notice and the Maze Bank debit, in real minutes (0 to 1440) |
| `[Fines]` `LicencePoints` | `true` | Enable DMV points (1 per violation, 2 from 100 mph, none for automatic speed cameras) |
| `[Fines]` `SuspendAtPoints` | `4` | Points that trigger a licence suspension (0 disables) |
| `[Fines]` `PointsLastHours` | `24` | Lifetime of a point, in real hours |
| `[Fines]` `SuspensionHours` | `6` | Duration of a licence suspension, in real hours |
| `[Keys]` `EngineOnOff` | `J` | Key that cuts or restarts the engine during a stop |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: Vehicle.Create, Ped.Create, Prop.Create (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 110 automated checks in `tests/CodeRouteTests.cs` - Console checks of the pure rules (no game): road classification and limits, fine and point tables, legal codes, stop and warning probabilities, radar and view geometry, red-light verdicts, wrong-way geometry and calibration thresholds, camera placement, agency choice, the stop conduct ladder, licence points and suspension, notice texts, save-file round trip with damaged lines.

## Limitations

- Behaviour in the engine is verified only by play; the unit tests cover the pure rules
- Lane direction from the road graph is not reliable everywhere: the mod self-calibrates against NPC traffic and may switch two-way wrong-side detection off
- Red lights are inferred from NPC cars waiting at the light, not read from the signal
- Speed limits come from street names, so unusual street names fall back to the 48 km/h street limit
- One traffic stop at a time; the full citation path was not captured in the evidence log
- SHVDN Enhanced compile check fails (Vehicle.Create, Ped.Create, Prop.Create)

## Roadmap

- Port the entity creation calls so the mod compiles against SHVDN Enhanced
- Court or traffic-school option to clear points
- Read speed limits from per-road data instead of the street-name table

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- The project owner chose the California model (Los Santos as Los Angeles) and the rule that nothing blocks the player: only consequences, and only when a witness saw the offence
- The project owner set the one explicit exception to the NPC-only restriction rule: this mod pulls over and fines the player
- Speed limits reuse the Human Traffic AI sign table (source comment: the limit enforced is the limit shown)
- The project owner's setup includes Speed Camera Highway; this mod enforces its 9 cameras with the real limits (its own limits are left at 500)
- The project owner played the builds on a mid-range laptop (7 logged sessions), so detection runs on throttled timers

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Road Law LS is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
