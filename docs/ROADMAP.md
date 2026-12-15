# Roadmap

## Done

- [x] **Lab 05 — Gameplay:** Blackout Protocol rules, timer, score, win/lose,
      mission HUD, result banner.
- [x] **Lab 06 — Levels:** Foundry + Observatory linked into a two-level
      campaign with score carry-over and per-level config.
- [x] Level setup tool (`Tools ▸ Levels ▸ Setup Two-Level Campaign`).
- [x] Build fixes: scene-load bootstrap, Build Settings registration, NavMesh
      agent recovery.

## Phase 0 — Project & tooling

- [x] Repository, `.gitignore`, `.gitattributes`
- [x] Documentation set
- [x] Install `com.unity.netcode.gameobjects` (2.13.3)
- [x] Install `com.unity.transport` (2.7.4)
- [x] Install `com.unity.multiplayer.playmode` (1.6.3)
- [x] Install `com.unity.multiplayer.tools` (2.2.12)
- [x] Host / Join UI on the menu
- [x] Connection approval and max-player config
- [x] Network player prefab setup tool
- [x] Networked mission scene loading (Phase 1/4)

## Phase 1 — Networking foundation

- [x] `NetworkManager` + Unity Transport
- [x] Player prefab as `NetworkObject`
- [x] `NetworkTransform` (owner authority)
- [x] Spawn points (level player position + offsets)
- [x] Enable movement/input only on the local owner
- [x] Remote player proxies (no camera, no input, no audio listener)
- [x] Visible remote avatars (runtime robot body for first-person-only player)
- [x] Per-client HUD binding (crosshair, health, ammo, stance, jetpack, compass)
- [x] Test with 2–4 virtual players (rebuild + LAN test)

**Milestone:** four players can join one mission and move around together.

## Phase 2 — Round loop

- [x] `RoundManager` state machine (freeze / live / round end)
- [x] Server-authoritative mission timer/score sync
- [x] Round score and best-of-5 match score
- [x] Respawn all players at round start
- [x] Spectator camera for dead players
- [x] Elimination win checks (server)
- [x] Replicated round state to HUD

**Milestone:** a complete round can be won or lost with dummy targets.

## Phase 3 — Bots

- [x] `BotDirector` spawns bots from spawn points
- [x] Server-only AI; clients see replicated enemy snapshots
- [x] `BotDifficultyProfile` ScriptableObject
- [x] Scout / Trooper / Heavy / Sniper archetypes
- [x] Per-mission profiles
- [x] Server kill claims update the shared objective
- [x] Networked enemy damage and health-bar sync

**Milestone:** four players clear a bot round on Foundry.

## Phase 4 — Missions 1–2 converted

- [x] Human + bot spawns on Foundry
- [x] Human + bot spawns on Observatory
- [x] NavMesh verification in build
- [x] Round HUD integration
- [x] Best-of-5 playable on both maps

**Milestone:** two-mission co-op session on LAN.

Verified in-build: `-sentinel-mission` passes on both maps and
`-sentinel-rounds` plays the whole campaign (Foundry 3-0 → Observatory 3-0 →
WinScene) with 63 checks and no exceptions.

## Phase 5 — Missions 3–4

- [x] Build **DEPOT** from the Dungeon/Rooms/Floors kit
- [x] Build **THE CORE** from the MainLvl/Steps kit
- [x] Spawns, cover, lighting, NavMesh for both
- [x] Boss encounter: shield nodes → defense grid → core

**Milestone:** all four missions playable.

Verified in-build: `-sentinel-mission` passes on both new maps and
`-sentinel-rounds` plays the whole campaign (Foundry → Observatory →
Depot → Core → WinScene) with 123 checks and no exceptions.

## Phase 6 — Match flow & polish

- [x] `MatchFlowManager` mission rotation
- [x] Mission intro cards and radio chatter
- [x] Results screen and final summary
- [x] Join-in-progress / disconnect handling
- [x] LAN test on 4 instances
- [x] Build and run

**Milestone:** full four-mission co-op session.

Verified in-build: `-sentinel-mission` passes on all four maps,
`-sentinel-rounds` plays the whole campaign (Foundry → Observatory → Depot →
Core → WinScene) with 123 checks and no exceptions, and `-sentinel-lan` runs
four instances over `127.0.0.1` (host + 2 clients + 1 leaver) — all four reach
`[LAN] RESULT: PASS` with no exceptions, the leaver dropping out of a live
mission leaves the host online in the level with the roster down to 3/4, and
both remaining clients return to `IntroMenu` when the host ends the session.

## Backlog / ideas

- [ ] Kill feed
- [ ] Damage numbers
- [ ] Headshot multiplier
- [ ] Loadout selection at mission start
- [ ] Difficulty selection in the lobby
- [ ] Stats screen (kills, accuracy, time)
- [ ] Dedicated server build
- [ ] Relay/Lobby for online play
