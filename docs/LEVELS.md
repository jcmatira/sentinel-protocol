# Level Design

## Level structure (course framework)

Each mission is designed around the level-structure model from the course:
**objectives, flow, duration, availability, relationship, and progression**.

| Mission | Objectives | Flow | Duration | Availability | Relationship | Progression |
|---|---|---|---|---|---|---|
| **1. Foundry** | Destroy the production-line defenders | Two lanes + a lower flank; one-way descent | 15–20 min | Linear | Introduces the round loop | Scouts + Troopers |
| **2. Observatory** | Clear the command uplink array | Pit → ramp → balcony; vertical push | 15–25 min | Linear | Raises stakes, adds elevation | Snipers + first Enforcers |
| **3. Depot** | Seize the supply hub | Yard → corridors → catwalk; sector lockdowns | 20–25 min | Linear | Resource pressure | Heavies + mixed waves |
| **4. The Core** | Destroy SENTINEL | Three shield platforms → defense grid → core | 20–30 min | Linear | Finale | Elite mix + boss |

**Flow.** After a sector is cleared, a gate seals it so the squad cannot
backtrack. This is a one-way barrier that signals progress and keeps players in
the encounter.

**Availability.** Missions unlock in sequence, one at a time. The course notes
that a single available level works well for first-person immersion; this also
keeps the lobby simple.

**Relationship.** The missions are episodic and story-connected: each is
self-contained, but each removes one SENTINEL advantage and leads to the next.

**Progression.** Difficulty rises through enemy count, health, damage, accuracy,
reaction time, fire rate, and new archetypes.

## Time and space

- **Time.** Real-time gameplay with time-limited rounds (2:00 live, 3 s freeze,
  5 s round end). The mission clock adds pressure; there is no altered time.
- **Camera and perspective.** First-person, matching the shooter sub-genre.
- **Terrain and materials.** Industrial metal, concrete, grating, hazard
  stripes, warning lights.
- **Radiosity and effects.** Baked lighting, emergency lighting, fog, dust,
  sparks, and damage VFX.
- **Scale.** Human-scale arenas sized for four players, with cover lanes and
  vertical routes.
- **Realism.** Stylized realism, not simulation.
- **Style.** 1980s industrial science fiction, consistent across levels and UI.

---

## Implemented — four-mission co-op campaign

```
IntroMenu -> LEVEL 1 · FOUNDRY (Level01_Foundry) -> LEVEL 2 · OBSERVATORY (Level02_Observatory) -> LEVEL 3 · DEPOT (Level03_Depot) -> LEVEL 4 · THE CORE (Level04_Core) -> WinScene
```

| | Level 1 — FOUNDRY | Level 2 — OBSERVATORY | Level 3 — DEPOT | Level 4 — THE CORE |
|---|---|---|---|---|
| Scene | `Assets/FPS/Scenes/Level01_Foundry.unity` | `Assets/FPS/Scenes/Level02_Observatory.unity` | `Assets/FPS/Scenes/Level03_Depot.unity` | `Assets/FPS/Scenes/Level04_Core.unity` |
| Theme | Underground foundry / dungeon | Multi-floor observatory with pit and balcony | Loading yard + corridor wings, red emergency lighting | SENTINEL arena: pit ring, core dais, shield platforms, cyan glow |
| Bots | 2 (HoverBot + Turret) | 3 (2 × HoverBot + Turret) | wave of 10 (Trooper/Heavy/Sniper mix) | 14 placed boss parts + wave of 6 (20 total) |
| Time | 150 s | 180 s | 210 s | 300 s |
| Pickups | 2 × health | 6 × health, Shotgun, Grenade Launcher | 2 × health | — |
| Next | Level02_Observatory | Level03_Depot | Level04_Core | WinScene |

All four levels are assembled entirely from the Microgame prefab kits
(`Assets/FPS/Prefabs`): Floors, Walls, Dungeon, Rooms, Catwalk, Steps,
MainLvl sections, `Enemy_*`, `Pickup_*`, `Player`, `GameManager`, `VFX_*`,
`Directional Light`.

### Setup

1. Open Unity.
2. Run **Tools ▸ Levels ▸ Setup Two-Level Campaign**.
   - Adds a configured `Game Mode Manager` to both original scenes.
   - Registers the scenes in the Build Profiles scene list.
3. Run **Tools ▸ Missions ▸ Setup Mission Spawns** (Levels 1–2) and
   **Tools ▸ Missions ▸ Build Mission Levels 03 + 04** (Levels 3–4).
   - The Level 03/04 tool assembles both scenes from kit prefabs, re-bakes
     and persists their NavMesh, validates every spawn marker and boss part
     on reachable NavMesh, creates their BotProfiles, points Level02 at
     Level03 and registers the scenes in the Build Settings.
4. Build Profiles scene list order:
   `IntroMenu, WinScene, LoseScene, Level01_Foundry, Level02_Observatory,
   Level03_Depot, Level04_Core`.

---

# Planned — four-mission co-op arc

The single-player campaign becomes the first draft of a four-mission
Counter-Strike-style co-op campaign.

| # | Mission | Map | Source | Character |
|---|---|---|---|---|
| 1 | COLD START | FOUNDRY | existing `Level01_Foundry` | Tight dungeon, close-range scouts |
| 2 | DEAD SIGNAL | OBSERVATORY | existing `Level02_Observatory` | Vertical, mixed ranges |
| 3 | SUPPLY LINE | DEPOT | new — Dungeon + Rooms kit | Corridors + open yard, heavies |
| 4 | JUDGMENT | THE CORE | new — MainLvl Section3 + Steps kit | Open arena, boss encounter |

## Per-map requirements

Every mission scene needs:

- **4–8 human spawn points** (`NetworkStartPosition` or custom `SpawnPoint`)
- **6–10 bot spawn points**, grouped by archetype
- **Cover**: crates, walls, machinery — enough for 4 players to fight from
- **NavMesh baked** (server-side AI)
- **Lighting**: one directional light + baked or realtime GI; consistent exposure
- **Audio**: ambience + combat mix
- **Boundaries**: no falling out of the map, no unreachable bots

## Mission design notes

### FOUNDRY
- Existing layout is the tutorial.
- Add a main arena and two flank routes so four players are not stacked.
- Bots: SCARAB scouts and HOUND troopers.
- Keep the lower dungeon as a risk/reward flank.

### OBSERVATORY
- Existing vertical layout: pit, ramp, steps, balcony.
- Good for snipers; add sightline breaks so WATCHER turrets are not oppressive.
- Bots: mix of HOUND and WATCHER, one ENFORCER.

### DEPOT (built)
- Central loading yard (`Floor_9x9` + `Room_Medium` with N/E/S/W doors) with
  three corridor wings (`Dun_Hall` + `Floor_3x3` slabs): north annex, east
  annex, and a west `Cat_Hall_Mix` gallery. Sealing `Wall_4m` pieces keep the
  gallery's far end closed.
- `HighStep` / `HighStep_Double` cover in the yard are the chokepoints for
  the Heavy archetype; the wings are the flank routes.
- Ten bot markers across yard, wings, annexes and gallery; 2 health pickups.
- Theme: red emergency lighting, floor/door signs, dust volume.

### THE CORE (built)
- Arena shell from the MainLvl Section3 kit: `Base_Floor` + `Base_Wall`
  (45 m footprint) around a closed `Pit_Walls` ring.
- Core dais (`HighStep`) in the pit plus three shield-node platforms at the
  pit's north/east/west edges.
- Boss parts, all placed `EnemyController`s gated by `BossEncounter`:
  1. three ShieldNodes (dormant until the wave starts)
  2. four DefenseTurrets + four DefenseDrones (wake when the nodes die)
  3. the Sentinel_Core (250 HP) + two FinalDrones when the grid falls
- Eight wave markers on the arena edge spawn the 6-bot profile wave
  (20 enemies total); cold cyan lighting, dust over the pit.

## Prefab usage (rubric note)

Every level is built from the Microgame prefabs. No custom meshes are required.
New maps should continue that rule so the project stays consistent and the
"made with prefabs" requirement is visible in every scene.

## Build settings

```
IntroMenu
WinScene
LoseScene
Level01_Foundry        <- FOUNDRY
Level02_Observatory   <- OBSERVATORY
Level03_Depot         <- SUPPLY LINE
Level04_Core          <- JUDGMENT
```
