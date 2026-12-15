# Multiplayer Architecture — 4-Player LAN Co-op

> Target: **Sentinel Protocol** — 1–4 players, host/client over LAN, PvE
> elimination rounds across four missions.

---

## Phase 0 status (implemented)

Phase 0 is in the repository:

| Item | Where |
|---|---|
| Packages | `Packages/manifest.json` — Netcode for GameObjects **2.13.3**, Transport **2.7.4**, Multiplayer Play Mode **1.6.3**, Multiplayer Tools **2.2.12** |
| Session manager | `Assets/FPS/Scripts/Multiplayer/NetworkSession.cs` |
| Host / Join UI | `Assets/FPS/Scripts/Multiplayer/HostJoinUI.cs` (auto-added to IntroMenu) |
| Connected-player limit | 4 (host + 3 clients), enforced in connection approval |
| Network player prefab tool | `Assets/FPS/Scripts/Editor/MultiplayerSetup.cs` |
| Player ownership script | `Assets/FPS/Scripts/Multiplayer/NetworkPlayer.cs` |

### How to test Phase 0

1. Open Unity and let the packages import.
2. Run **Tools ▸ Multiplayer ▸ Setup Network Player Prefab** once.
3. Open `Assets/FPS/Scenes/IntroMenu.unity` and press **Play**.
4. In one instance (or a standalone build), click **HOST**.
5. In another instance, enter the host IP and click **JOIN**.
6. Both should show the same player count, up to `4`.

The panel is additive — the normal **START** button still launches the
single-player campaign.

### Phase 0 limitations

- The mission scene is **not** loaded through NGO yet. Clicking START after
  hosting only changes the host's local scene. Networked scene loading and
  player spawning are Phase 1/4 work.
- The networked player prefab is prepared but not yet spawned, positioned, or
  given per-player HUDs.

---

## Phase 1 status (implemented)

- The host's **START** button now loads the mission through
  `NetworkManager.SceneManager`; every connected client follows automatically.
- The level's single-player `Player` is stripped at runtime (controller, input,
  camera, audio and visuals disabled) and one **NetworkPlayer** is spawned per
  connected client at the level's original spawn point.
- `NetworkTransform` uses **owner authority**: each client moves its own player
  and sees the others through replication.
- Only the owning client keeps the camera, audio listener, input, movement and
  weapons; remote copies are visual proxies.
- The network player prefab is created automatically at
  `Assets/FPS/Resources/Network/Player_Networked.prefab`.

### Phase 1 limitations

- Bots, objectives, the mission timer and the game HUD are still **local** to
  each peer. Killing bots on a client does not count on the server yet.
- The stock HUD still binds to the disabled single-player Player, so health and
  ammo may look static.
- Enemy replication, shared objective progress and the round system are Phase 2/3.

---

## Phase 2 status (implemented)

- **Server-owned enemies:** clients disable the local enemy AI, navigation,
  detection and weapons. The server sends enemy position/rotation/alive/health
  snapshots at 10 Hz through NGO custom messages.
- **Shared damage and kills:** every hit a client lands on a local enemy is
  forwarded to the server as a damage claim, attributed to the sending player
  so bots pursue the attacker. The server applies it to the authoritative
  enemy, so its health bar matches on every screen. A client kill also sends a
  kill claim, which updates the objective, score and kill count for everyone.
- **Synced timer and score:** the server broadcasts `TimeRemaining`, `Kills` and
  `Score` at 4 Hz. Clients stop ticking their own clock and display the
  server's values.
- **Shared mission endings:** the server loads the next level / WinScene /
  LoseScene through `NetworkManager.SceneManager`, so every client follows.
  Clients can no longer trigger a local end scene.
- The client's `ObjectiveManager` is removed so a local objective completion
  cannot desynchronise the match.

### Visible teammates and per-client HUD

- The stock player is first-person only and has no third-person mesh, so remote
  copies used to show only the projected blob shadow. Remote copies now build a
  simple robot avatar from primitives (body, head, visor, shoulders, arms and a
  chest light); owners do not see their own avatar.
- The stock HUD binds with `FindAnyObjectByType` to the level's single-player
  Player. In a network session that copy is stripped, which is why clients lost
  the crosshair and health/ammo appeared static. `LocalPlayerLocator` now finds
  the **owned NetworkPlayer**, and the HUD scripts retry until that player
  spawns. This covers the crosshair, health bar, damage flash, weapon/ammo
  panel, stance, jetpack, compass, notifications and pause menu.

### Phase 2 limitations

- Player health and damage between humans and bots are **not** replicated yet;
  each player's own health is still local.
- Enemy animations, muzzle flashes and weapon effects are not replicated;
  client-side enemies are frozen proxies moved by snapshots.
- Joining mid-mission is not supported: a client that connects while a level is
  running only picks the session up at the next round or mission boundary.
  See the Phase 6 status section for what happens instead.

## Phase 3 status (implemented)

- **Deterministic bot waves:** while a mission scene is still loading,
  `GameModeBootstrap` — and, defensively, `NetworkSession` right before it
  builds the enemy list — call `BotDirector.EnsureSpawned(sceneName)`. The
  wave is derived only from scene content and the mission profile (no random
  state), so server and clients spawn the same bots with the same names in the
  same order. The index-based enemy wire IDs stay identical on every peer, and
  the new bots go through the usual `ConfigureClientEnemies` path, which
  disables their AI on clients.
- **Spawn points:** `SpawnManager` collects candidates from `SpawnPoint`
  markers, falling back to the enemies already placed in the level (then the
  players), sorted by hierarchy path exactly like the enemy list. Spawn poses
  snap to the NavMesh and use a golden-angle ring offset so bots never stack.
- **Profiles:** `Assets/FPS/Resources/BotProfiles/<scene>.asset` bakes the
  Veteran baseline per mission (Foundry: 4 bots Scout+Trooper; Observatory: 5
  Scout+Trooper+Sniper; Depot: 10; Core: 20 = 14 placed boss parts + 6
  spawned, counting the enemies placed in the scene).
  `BotDifficultyTier` (Recruit / Veteran / Elite / Nightmare) scales bot
  count, health, damage, accuracy, reaction time and fire rate on top;
  `BotDirector.Difficulty` is the hook the lobby will set.
- **Archetypes:** stat variants over the two existing prefabs — Scout (fast,
  fragile, spray), Trooper (prefab baseline), Heavy (slow, tanky, hard
  hits) and Sniper (stationary turret, long range, slow high-damage shots).
  A per-weapon `WeaponController.DamageMultiplier` applies damage scaling to
  the spawned projectile only, so shared projectile prefabs are never mutated.

### Phase 3 limitations

- Levels had no `SpawnPoint` markers yet; spawn candidates were synthesised
  from the enemies placed in the scene. *(Resolved in Phases 4–5 — all four
  mission levels now carry authored markers.)*
- The wave composition is a weighted cycle of the profile's archetype mix,
  not a hand-authored slot-by-slot layout.
- Bot waves are spawned fresh on every round reload (the scene reload
  destroys them with the level), which is intended.

## Phase 4 status (implemented)

- **Authored spawn markers:** `Tools ▸ Missions ▸ Setup Mission Spawns`
  creates `Mission Spawns/Player` (four markers laid out on the exact grid
  `NetworkSession` used to hard-code at the level start) and
  `Mission Spawns/Bot` (one per enemy placed in the level) in both mission
  scenes. The tool is idempotent and snaps every marker onto the ground with
  a downward probe that skips triggers, the level start's controller and the
  placed enemies themselves — the levels' single-player start sits *below*
  the floor mesh, and a marker inheriting that Y would spawn avatars inside
  geometry, where the character controller depenetrates sideways as well as
  up.
- **Role-aware markers:** `SpawnPoint` carries `Role { Bot, Player }` and
  `FindPlayerSpawns()` returns the Player markers sorted by hierarchy path.
  `SpawnManager.Build()` reads only Bot markers (then the old fallback
  chain); `NetworkSession.ServerSpawnPlayers` places each client on a
  Player marker (index-wrapped) and keeps the scene-start + grid fallback
  for levels that have no markers yet.
- **Round HUD:** the match line shows `ROUND n   x - y`, the intermission
  banner counts down to `NEXT ROUND n+1`, and the round result banner shows
  `ROUND WON` / `ROUND LOST` with the running match score.
- **Bug fix:** the directional light's `FollowPlayer` re-acquires its
  target instead of throwing `NullReferenceException` when a round reload
  swaps the player under it (previously hundreds of exceptions per campaign).
- **Verified in build:** the flag-gated smoke tests `-sentinel-mission
  <SceneName>` (one round of one mission) and `-sentinel-rounds` (the whole
  campaign) both pass on the standalone build with zero exceptions; the
  rounds test asserts squad avatars standing on the authored markers, wave
  size vs profile, bots on the baked NavMesh, HUD lines, score credit and
  the round reload for all six rounds.

### Phase 4 limitations

- A level without markers still falls back to the scene start plus the
  hard-coded grid.
- Re-running the setup tool re-snaps marker heights to the ground but keeps
  marker X/Z (and never re-creates markers), so hand-placed positions
  survive.
- The automated runs use a single host player; the 2–4 machine LAN test is
  covered by `-sentinel-lan` in Phase 6 (four instances on one PC).

## Phase 5 status (implemented)

- **Two new mission scenes:** `Level03_Depot` and `Level04_Core` are
  assembled from Microgame kit prefabs by `Tools ▸ Missions ▸ Build Mission
  Levels 03 + 04` (`MissionLevelSetup`), cloned from the Foundry template so
  they inherit the networked round plumbing. The tool re-bakes and persists
  each scene's NavMesh and fails the build if any spawn marker or boss part
  is off reachable NavMesh.
- **Four-mission chain:** `Level02_Observatory` now routes to
  `Level03_Depot`, which routes to `Level04_Core`, which ends on WinScene.
  The flag-gated `-sentinel-mission` / `-sentinel-rounds` self-tests cover
  all four scenes.
- **Boss encounter (`BossEncounter`):** the Core's 14 boss parts are
  pre-placed `EnemyController`s (three ShieldNodes, four DefenseTurrets,
  four DefenseDrones, the Sentinel_Core, two FinalDrones). The component
  derives phase transitions locally by observing their deaths, so no extra
  wire messages are needed: AI mutations apply on non-remote clients only,
  while the core's vulnerability (`Health.Invincible`) updates on every peer
  so clients never deadlock on a host-only state.
- **Profiles:** Depot spawns a 10-bot wave, Core a 6-bot wave on top of the
  14 placed parts (20 total), both with the Veteran Trooper/Heavy/Sniper mix.
- **Verified in build:** `-sentinel-mission Level03_Depot`,
  `-sentinel-mission Level04_Core` and the full `-sentinel-rounds` campaign
  (Foundry → Observatory → Depot → Core → WinScene, 123 checks) pass on the
  standalone build with zero exceptions.

## Phase 6 status (implemented)

- **`MatchFlowManager`** (`Assets/FPS/Scripts/Gameplay/GameMode/MatchFlowManager.cs`)
  is the single source of truth for the campaign: a static four-entry mission
  table (scene, level number, codename, map, target, difficulty, briefing line,
  time limit and the three radio beats) plus `NextSceneAfter`, which returns the
  next mission or `WinScene` after the last one. It also holds the session
  record — one `MissionResult` per scene, written idempotently so a replay of
  the same scene replaces rather than stacks — which survives the scene
  reloads a round causes because it is plain static state. `GameModeManager`
  reads its per-level defaults and its win routing from the table, so the
  rotation lives in exactly one place.
- **Intro card:** the mission briefing card now carries the codename, difficulty
  and target (`COLD START · RECRUIT · TARGET drone assembly line`) above the
  quoted briefing line, so each level opens with its identity instead of a bare
  scene name.
- **Radio chatter (`MissionChatter`):** opening lines when the level opens,
  a mid-fight beat once half the wave is down (45 s fallback), and the
  victory/defeat line when the *mission* is decided — not when a single round
  is. Lines come from the campaign table and go out over the Microgame's own
  `DisplayMessageEvent`, the same channel `BossEncounter` uses, so they appear
  as toasts on every peer with no networking of their own.
- **End banner detail + results:** the mission banner gains a detail line
  carrying the match tally and where the squad goes next (`MATCH 3 - 0   NEXT
  DEAD SIGNAL · OBSERVATORY`, or `OPERATION BLACKOUT COMPLETE` after the last
  mission), and `EndSceneSummary` builds a three-column MISSION/RESULT/SCORE
  table on WinScene and LoseScene with `n / 4 MISSIONS CLEARED` and the session
  score.
- **Squad roster and deployment (`SquadHUD`):** a top-left `SQUAD n/4` panel
  showing who is in the fight and who is deploying next round, plus a
  full-screen deployment screen while the local player has no avatar. Created
  by `StartHost`/`StartClient` and torn down by `Shutdown`.
- **Join at boundaries, not mid-mission:** `TickRespawn` respawns missing
  avatars while a round is in Warmup, and `ServerSpawnPlayers` skips clients
  that already have a live one, so a client that connects between rounds or
  between missions picks up its avatar at the next boundary without disturbing
  anyone already fighting.
- **Disconnect handling:** the host keeps playing when a client leaves — the
  roster updates, no exceptions are thrown, and the mission continues. A client
  that loses the host (either through the disconnect callback or a belt-and-
  braces `Update` check) shuts down and returns to `IntroMenu` instead of
  freezing in a level with no snapshots. `SessionLeaveButton` adds a
  **LEAVE SESSION** entry to the pause menu that does the same deliberately.
- **4-instance LAN test (`-sentinel-lan host|client|leaver`):** four standalone
  instances over `127.0.0.1`. The host waits for all three clients, loads
  `Level01_Foundry` through NGO and asserts four squad avatars; the leaver then
  leaves from inside the mission and the host must stay online and in the level
  with the roster at 3/4; the two remaining clients wait for the host to end
  the session and must land back on `IntroMenu`. Each instance prints
  `[LAN] PASS/FAIL` per check and a final `[LAN] RESULT`.

### Phase 6 limitations

- A client that connects **mid-round** still waits for the round or mission
  boundary to get its avatar; there is no full join-in-progress that drops a
  player into a running round.
- The radio beats are sequenced on a fixed timer, so in a very short round the
  second opening line can be cut off by the round ending.
- The 4-instance test runs on one PC over loopback; it does not exercise
  real-network latency or a second machine's firewall.

---

## 1. Goals

- 1 host + up to 3 clients on the same network
- Server-authoritative gameplay (bots, damage, rounds, scene flow)
- Counter-Strike-style rounds, no bomb objective
- Four missions with per-mission bot difficulty
- A listen server is acceptable (the host also plays)

## 2. Stack

| Package | Purpose | Required |
|---|---|---|
| `com.unity.netcode.gameobjects` | Networking core | yes |
| `com.unity.transport` | UDP transport (bundled with NGO) | yes |
| `com.unity.multiplayer.playmode` | Test multiple players in the editor | testing |
| `com.unity.multiplayer.tools` | Network profiler / stats | optional |

Relay, Lobby and Authentication are **not** required for LAN.

## 3. Topology

```
HOST (listen server)                      CLIENT
┌────────────────────────────┐           ┌────────────────────────────┐
│ NetworkManager             │◄── UDP ──►│ NetworkManager             │
│ Unity Transport :7777      │           │ Unity Transport            │
│                            │           │                            │
│ Server authority:          │           │ Owns only its local player │
│  • bots / AI               │           │  • movement, camera, input │
│  • damage, health, pickups │           │  • HUD                     │
│  • round + match state     │           │  • spectator camera        │
│  • scene loading           │           │                            │
│ + local player             │           │ Remote players are proxies │
└────────────────────────────┘           └────────────────────────────┘
```

## 4. Authority model

| System | Authority | Replication |
|---|---|---|
| Player movement | Client owner | `NetworkTransform` (owner authority) |
| Camera / input | Client owner | none |
| Health / damage | Server | `NetworkVariable` |
| Weapons / ammo | Server | RPC for fire requests |
| Projectiles | Server | `NetworkObject` + interpolation |
| Enemies / AI | Server | `NetworkTransform` + `NetworkAnimator` |
| Pickups | Server | despawn replication |
| Round / match / score | Server | `NetworkVariable` + `ClientRpc` |
| Scene loads | Server | `NetworkManager.SceneManager` |

Trade-off: owner-authoritative movement is simpler and fine for a LAN school
project; it is not cheat-proof. Server-authoritative movement with prediction is
out of scope.

## 5. New systems

| Script | Responsibility |
|---|---|
| `NetworkBootstrap` | Host / join, connection approval, max players |
| `MatchFlowManager` | 4-mission rotation, intermission, results, session score |
| `RoundManager` | State machine, timers, round/match score, win checks, respawns |
| `BotDirector` | Reads the mission profile, spawns the wave at scene load |
| `BotDifficultyProfile` | ScriptableObject: counts, stats, archetype mix |
| `SpawnPoint` / `SpawnManager` | Bot spawn markers and candidate selection |
| `SpectatorController` | Free-cam / follow teammate after death |
| `RoundHUD` | Round timer, alive counts, score, mission name |
| `Scoreboard` | Optional post-round summary |

### Round state machine

```
WAITING ──► FREEZE (3 s) ──► LIVE (2:00) ──► ROUND_END (5 s)
                ▲                                  │
                └──────────── next round ──────────┘
                                   │
                             match over → next mission
```

Win checks (server only):
- bot team alive count == 0 → humans win the round
- human team alive count == 0 → bots win the round
- round timer == 0 with bots alive → bots win the round

## 6. Existing scripts to change

| File | Change |
|---|---|
| `PlayerInputHandler.cs` | Enable only on the locally owned player |
| `PlayerCharacterController.cs` | Owner-only control; network transform |
| `Jetpack.cs` | Owner-only |
| `Health.cs`, `Damageable.cs` | Server-authoritative health + death |
| `PlayerWeaponsManager.cs`, `WeaponController.cs` | Server-validated fire + ammo |
| `ProjectileStandard.cs` | Server-spawned networked projectiles |
| `EnemyController.cs`, `EnemyManager.cs` | Server-only; replicated transforms |
| `EnemyMobile.cs`, `EnemyTurret.cs`, `NavigationModule.cs`, `DetectionModule.cs` | Server-only |
| `Objective*.cs`, `ObjectiveManager.cs` | Server-only; HUD via RPC |
| `GameFlowManager.cs` | Networked scene loading |
| `EventManager.cs` / `Events.cs` | Local UI events only; no gameplay authority |
| `GameModeManager.cs` | Becomes server-authoritative or is replaced by `RoundManager` |
| `GameModeHUD.cs` | Per-client HUD from synced state |
| `GameModeBootstrap.cs` | Disabled in multiplayer |
| `InGameMenuManager.cs` | No `Time.timeScale` pause; disconnect instead |
| `Pickup*.cs` | Server consumes and despawns |
| `ActorsManager.cs` | Server-only registry |

## 7. Scene & prefab setup

- `NetworkManager` prefab/object with Unity Transport and `MaxConnections = 8`.
- Player prefab: `NetworkObject`, `NetworkTransform`, network health/weapons.
- Both current scenes + the two new mission scenes in Build Settings.
- Register mission scenes with NGO scene management.
- Add human/bot spawn points to every mission scene.
- Bake NavMesh for every mission scene.

## 8. Testing

1. **Editor:** install Multiplayer Play Mode, add virtual players, host in one,
   join `127.0.0.1` in the other.
2. **LAN:** build a Linux/Windows standalone, run it on 2–4 machines.
   Host IP: `hostname -I` (Linux) or `ipconfig` (Windows).
3. Watch NGO logs for scene-sync, spawn and ownership errors.
4. **Automated:** the standalone build ships flag-gated self-tests
   (`-sentinel-mission <SceneName>`, `-sentinel-rounds`, `-sentinel-lan
   host|client|leaver`) that play a round, the whole campaign, or a full
   four-instance session and assert spawns, NavMesh, HUD, score, roster and
   disconnect handling — see `BUILD_AND_TEST.md` §4.

## 9. Known traps in this codebase

- `FindAnyObjectByType` picks up remote players and enemies — guard with
  `IsOwner` / `IsServer`.
- Static `EventManager` leaks UI events across players.
- Two `AudioListener` and `EventSystem` instances appear when players spawn.
- `GameFlowManager` loads scenes locally — must become network scene loads.
- `PlayerPrefs` score is machine-local — move to server session state.
- `Time.timeScale = 0` pauses the whole listen server.
- Cursor lock is per client; the host must not force it globally.
- Bots and objectives must be disabled on clients, or clients will simulate
  their own copy.

## 10. Phases and acceptance criteria

| Phase | Deliverable | Done when |
|---|---|---|
| 0 | Repo, packages, host/join UI | Project compiles with NGO |
| 1 | Networking foundation | 4 players walk around together |
| 2 | Round loop | A round can be won/lost with dummy bots |
| 3 | Bot director | 4 players clear a bot round on Foundry |
| 4 | Convert missions 1–2 | Best-of-5 playable on both existing maps |
| 5 | Build Depot + Core | All four missions playable |
| 6 | Match flow + polish | Full 4-mission session, verified with the 4-instance `-sentinel-lan` test |

## 11. Effort and risks

Rough part-time estimate: **3–5 months** for the full four-mission version;
**6–8 weeks** for a one-mission vertical slice.

Risks, in order:

1. **Level authoring** — two new maps is more work than the networking.
2. **Bot quality** — the Microgame AI is basic; aim for readable archetypes.
3. **Round edge cases** — simultaneous last deaths, time expiry, double ends.
4. **Scope creep** — economy, bomb, PvP, ranked stats.
