# Build & Multiplayer Test Guide

How to test the LAN mode with one PC, and how to give the build to another PC.

---

## 1. Rebuild first

> **Unity 6 note:** the old **File ▸ Build Settings** window is now
> **File ▸ Build Profiles**. The scene list, target platform and Build button
> all live in that window.

The executable in the project root (`SentinelProtocol.x86_64`) was built
**before Phase 0**, so it does not contain the LAN panel. Always rebuild after a
code change.

**File ▸ Build Profiles** (Unity 6) should list:

```
IntroMenu
WinScene
LoseScene
Level01_Foundry
Level02_Observatory
Level03_Depot
Level04_Core
```

Then **Build** (or **Build And Run**).

---

## 2. Test with one PC (two copies of the build)

The project allows multiple instances (`forceSingleInstance = 0`), and the game
keeps running when unfocused (`runInBackground = 1`).

1. Build to a folder, e.g. `Builds/Linux/`.
2. Run the executable **twice** (double-click twice, or from a terminal):
   ```bash
   ./SentinelProtocol.x86_64 &
   ./SentinelProtocol.x86_64 &
   ```
3. In window **A**, click **HOST**. The panel shows the host IP and
   `Hosting - 1/4 players`.
4. In window **B**, leave `127.0.0.1` in the IP field and click **JOIN**.
5. Both windows should show the same player count (`2/4`).

> Use `127.0.0.1` for two instances on the same PC. Use the host's real LAN IP
> only when testing across two machines.

### Alternative: Multiplayer Play Mode (editor)

1. Open **Window ▸ Multiplayer Play Mode** (package already installed).
2. Add a virtual **Player 2** (and 3/4 if you want).
3. Press **Play**.
4. Host in the main editor player, join `127.0.0.1` in the virtual player.

This is faster for repeated tests, but two real build instances are closer to
what your classmates will run.

---

## 3. Install/play on another PC

A Unity standalone is a **portable folder**, not an installer.

### Build for the other PC's operating system

| Other PC | What to do |
|---|---|
| **Linux** | Build as usual. |
| **Windows** | Switch the platform to Windows and build. |

All three modules are installed in this project's editor: **Linux Standalone
Support**, **Windows Standalone Support** and **WebGL Support**.

### Copy the whole folder

Do **not** copy only the executable. Copy the entire build folder:

**Linux**
```
SentinelProtocol.x86_64
SentinelProtocol_Data/
UnityPlayer.so
libdecor*.so
MonoBleedingEdge/     (if present)
```

**Windows**
```
SentinelProtocol.exe
SentinelProtocol_Data/
UnityPlayer.dll
MonoBleedingEdge/     (if present)
```

Zip the folder and transfer it by USB, Google Drive, or LAN share. The other
player runs the executable; no installation is required.

### Play together on a LAN

1. Both PCs must run the **same build** and be on the **same network**.
2. The host clicks **HOST**; the panel shows the host's IP (e.g. `192.168.1.10`).
3. The other player enters that IP and clicks **JOIN**.
4. Allow the game through the firewall and open **UDP 7777** on the host.

**Linux (ufw):**
```bash
sudo ufw allow 7777/udp
```

**Windows:** when the firewall prompt appears, allow the app on **Private**
networks. If it was dismissed, add an inbound rule for UDP 7777.

### Network gotchas

- **Campus/guest Wi-Fi often isolates clients** (AP isolation), so two laptops
  cannot see each other even on the same SSID. Use a phone hotspot or a home
  router for testing.
- Both machines must be on the same subnet.
- Only the host needs the port open.
- The game does not use the internet, so no port forwarding or router setup is
  needed.

---

## 4. Current scope (Phases 2–6)

- The host's **START** loads the mission through NGO; every connected client
  follows.
- One networked player spawns per client on the level's authored **Player
  markers** (`Mission Spawns/Player`, created and ground-snapped by
  `Tools ▸ Missions ▸ Setup Mission Spawns`); players see each other, move
  independently and show a visible robot avatar (the Microgame player has no
  third-person mesh, so remote copies build one at runtime).
- **Enemies are server-owned:** the server moves them and clients see
  position/health snapshots. Client hits and kills are sent to the server, so
  enemy health bars match on every screen.
- **Bot waves spawn at scene load:** `BotDirector` reads the mission's
  `BotDifficultyProfile` from `Resources/BotProfiles` and spawns the wave
  deterministically on every peer (Foundry: 4 bots total = 2 placed + 2
  spawned, a Scout and a Trooper; Observatory: 5 total). Server-side AI runs
  normally; clients freeze the same bots and drive them with snapshots.
- **Archetypes:** Scout (fast, fragile, spray), Trooper (baseline), Heavy
  (slow, tanky) and Sniper (stationary turret) are stat variants of the two
  stock enemy prefabs; difficulty tiers scale count/health/damage/accuracy/
  reaction/fire-rate on top of the baked Veteran baseline.
- **Best-of-5 round loop on both maps:** rounds run through the full
  state machine (warmup → combat → round end → intermission), the HUD shows
  the running `ROUND n   x - y` match line and the result banner, and
  clearing a mission carries the match score into the next mission.
- **Timer and score are synced** from the server. Finishing a mission loads the
  next level / WinScene / LoseScene for every player through NGO.
- **HUD is per-client:** the crosshair, health, ammo, stance, jetpack, compass
  and pause menu bind to the player owned by that machine, not the stripped
  single-player Player.
- **Still local:** player health/damage, enemy animations and weapon effects.
- **Match flow (Phase 6):** `MatchFlowManager` drives the four-mission
  rotation, each level opens with an intro card (codename · difficulty ·
  target plus the briefing line) and radio chatter, the end banner shows the
  match tally and the next mission, and Win/LoseScene show a session summary
  with every mission's result. A **LEAVE SESSION** button in the pause menu
  ends the session deliberately; losing the host returns clients to
  `IntroMenu` instead of freezing them in the level.

### Two-machine smoke test

1. Host + client join in `IntroMenu`, then the host presses **START**.
2. Each player sees the other as a dark robot with a cyan visor, not just a
   shadow.
3. Both screens show a crosshair, health bar, ammo counter and compass.
4. Shoot an enemy on one PC: its floating health bar drops on **both** screens,
   and the kill count/timer stay in step.
5. Clearing the mission sends both players to the next level together.
6. On Foundry both screens show **4 enemies** (2 placed + `Bot_00_Scout` +
   `Bot_01_Trooper`) moving and shooting; they look identical on host and
   client.
7. Each machine's `Player.log` contains
   `[BotDirector] Level01_Foundry: spawned 2 bots at Veteran (4 total, 2 placed).`
8. Killing all 4 bots wins the round (best-of-5 continues to the next round);
   dying with the squad loses it.

### Automated smoke tests (no second PC needed)

The standalone builds contain three flag-gated self-tests. They do nothing
unless the flag is passed, so a normal launch is unaffected; each prints
`[SMOKE]` / `[ROUNDS]` / `[LAN]` lines and exits 0 only when every check
passed.

```bash
cd Builds/Linux   # or Builds\windows on Windows

# One round of one mission (host only):
./SentinelProtocol -batchmode -nographics -sentinel-mission Level01_Foundry -logFile smoke.log
./SentinelProtocol -batchmode -nographics -sentinel-mission Level02_Observatory -logFile smoke.log
./SentinelProtocol -batchmode -nographics -sentinel-mission Level03_Depot -logFile smoke.log
./SentinelProtocol -batchmode -nographics -sentinel-mission Level04_Core -logFile smoke.log

# Whole campaign: Foundry -> Observatory -> Depot -> Core -> WinScene
# (round tails shrunk to 1s, host invincible, each wave killed at combat start):
./SentinelProtocol -batchmode -nographics -sentinel-rounds -logFile rounds.log
```

- `-sentinel-mission <SceneName>` asserts: host online, mission scene
  loaded, round in combat, squad avatar spawned, wave size matches the
  mission profile, round HUD present with the right match line, every bot on
  the baked NavMesh with a complete path to the squad. Look for
  `[SMOKE] RESULT: PASS`.
- `-sentinel-rounds` additionally asserts, per round: squad avatars standing
  on the authored Player markers, round reload, score credit and banner
  text, the match line advancing (`ROUND 2   1 - 0`, …) and the match score
  resetting when the campaign moves to the next mission. Look for
  `[ROUNDS] RESULT: PASS` and `0` exceptions in the log.

### Four-instance LAN test (`-sentinel-lan`)

Runs a full four-player session over `127.0.0.1` on **one PC** — no second
machine, no clicking. Start the host first, give it a few seconds, then start
the three clients:

```bash
cd Builds/Linux

./SentinelProtocol -batchmode -nographics -sentinel-lan host   -logFile lan_host.log &
sleep 5
./SentinelProtocol -batchmode -nographics -sentinel-lan client -logFile lan_c1.log &
./SentinelProtocol -batchmode -nographics -sentinel-lan client -logFile lan_c2.log &
./SentinelProtocol -batchmode -nographics -sentinel-lan leaver -logFile lan_c3.log &
wait

grep -h "\[LAN\] RESULT" lan_*.log
```

What each role asserts:

| Role | Checks |
|---|---|
| `host` | starts, waits for all **4** instances to connect, loads `Level01_Foundry` through NGO, sees **4 squad avatars**, survives the leaver leaving mid-mission (roster `3/4`, still online, still in the level) |
| `client` ×2 | connects to `127.0.0.1`, scene syncs from the host, gets its own avatar, then — when the host ends the session — returns to `IntroMenu` with **no soft-lock** |
| `leaver` | connects, gets its avatar, then leaves from inside the mission (what **LEAVE SESSION** does) |

All four print `[LAN] PASS` per check and a final `[LAN] RESULT: PASS (n
checks)`; `wait` returns once every instance has quit. Look for four
`RESULT: PASS` lines and `0` exceptions in every log. The host is kept
invincible for the duration so the test cannot fail because the squad wiped
itself while waiting.

---

## 5. WebGL (browser) build

WebGL is supported for the **single-player campaign**. The LAN panel is hidden
in WebGL builds because browsers cannot host a UDP listen server.

1. **File ▸ Build Profiles** → **Add Build Profile** → **WebGL**.
2. Use the same scene list:
   `IntroMenu, WinScene, LoseScene, Level01_Foundry, Level02_Observatory,
   Level03_Depot, Level04_Core`.
3. Build, then **serve the folder over HTTP**. Do not open `index.html` with
   `file://`.
   - Easiest: use Unity's **Build And Run** (it starts a local server), or
   - `python3 -m http.server 8000` inside the build folder, then open
     `http://localhost:8000`.
4. Compression: the project uses Gzip. If a plain static server fails to load
   the build, enable **Decompression Fallback** in
   **Project Settings ▸ Player ▸ Publishing Settings** (it is enabled in this
   project) or use Unity's Build And Run.

### WebGL and multiplayer

- A browser **cannot host** a Unity Transport listen server and cannot use raw
  UDP.
- Browser clients can only join a **desktop/headless server configured for
  WebSockets** (or a Relay/WebRTC service). The current project is UDP/LAN, so
  browser multiplayer is out of scope.
- Keep the **desktop build** for 4-player LAN co-op; use the WebGL build for the
  single-player campaign demo.

### WebGL caveats

- Large project: the template assets plus the 40 MB Observatory scene make the
  first load long and the build large. Test memory and reduce texture quality if
  needed.
- Some template packages (AI Inference, tutorial framework) may increase build
  size or fail to build for WebGL; they are not needed by the game and can be
  removed if the WebGL build complains.

## 6. Troubleshooting

| Symptom | Fix |
|---|---|
| Panel does not appear | You must be in `IntroMenu`, not `Level01_Foundry`. |
| Second instance focuses the first | `Force Single Instance` must stay **off**. |
| Client cannot connect | Check the host IP, same network, UDP 7777 allowed. |
| Host freezes when unfocused | `Run In Background` must stay **on**. |
| Connection succeeds then drops | Make sure both machines run the same build. |
| Can't build for Windows | Windows Build Support is already installed — just switch the platform in Build Profiles. |
