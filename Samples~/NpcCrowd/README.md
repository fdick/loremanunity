# NPC Crowd

A thousand NPCs with **no GameObject**: each wanders between two places and rests (a brain of four states), is a few KB in the core, and costs only when it is ticked. Needs no build and no UI package.

1. *Package Manager → Loreman → Samples → NPC Crowd → Import.* Open the scene **NpcCrowd** and press **Play**. The white cube is the player and walks by itself (untick it to steer with WASD, the arrows or the buttons); the camera follows it.
   Every NPC is a small cube: **green Active** (within 15 of the player, ticked every frame), **yellow Near** (40, five times a second), **orange Far** (90, once in two seconds), **grey Asleep** (farther: not ticked, woken by a timer when its walk ends).
2. The panel counts what the scheduler does: NPCs at each update rate, **ticks in the last frame**, **milliseconds in `NpcWorld.Update`** (now, mean, worst of 120), and what was **deferred by the budget**. Try it:
   - *Distance LOD* off: everybody is Active, and the update costs what it costs without a scheduler;
   - *Budget 0.3 ms* on, with LOD off: the update stops when its time is spent and the NPCs that did not get their turn go first in the next one (deferred > 0);
   - the buttons 100 / 500 / 1000 / 2000 respawn the crowd.
3. **Save** keeps the crowd in memory and in `Application.persistentDataPath/npc-crowd.json`; let them walk on and press **Load**: the laps counter (a memory variable of each NPC) goes back, and the line under the buttons says the save made again at once is the same.
4. Read in this order: `CrowdWorld.cs` — the brain (`BrainBuilder`; the places and the rest are parameters, given at `Spawn`), `NpcBodylessMovement` (a walk is a place computed from the time), `NpcDistanceLod.Around`, `world.Update` and `world.CountOf`, and **`Save` / `Load`** (what the package saves and what the game must: the places of the bodies; the parameters are made again from the seed);
   `NpcCrowdDemo.cs` — drawing with `Graphics.RenderMeshInstanced` and the panel.
5. **NPC Monitor**: *Tools → Loreman → NPC Monitor* in Play Mode lists this world (`NpcWorlds.Watch`); search `crowd-17` to see its state, its transitions and its memory (an NPC that is Asleep or Far answers only when it is ticked).

Measured on 2026-12-07 in the Editor on this machine (i7-13700KF), not a benchmark — mean `NpcWorld.Update` over 2000 updates of 0.02 s, simple brain: **500 NPCs all Active 0.11 ms; 1000 all Active 0.24 ms; 1000 with the distance policy 0.015 ms (about 36 ticked)**.
A save of 1000 NPCs is **744 KB** of JSON (about 760 bytes an NPC): `Save` takes 12 ms and `Load` 22 ms with the crowd spawned again (2000: 1.5 MB, 27 and 41 ms), so save in a quiet moment (`NpcCrowdTests` prints the numbers on your machine). `Tests/` holds EditMode tests for the crowd: classes, laps, budget, the save and the load, a text that is no save.
Before a save every NPC is ticked once: one with a slow update rate that has arrived does not know it until its next tick, and the save would say it still walks. Bodies are not saved by the package; the sample's `CrowdSave` keeps their places beside the NPCs'.

**Render pipeline.** The sample is made for **URP**: its materials are in `Materials/` (*Universal Render Pipeline/Lit*). In a Built-in or HDRP project the scene is magenta until you press **Play**, when `SampleMaterials` replaces them with materials of your pipeline in the same colours. URP is not required by the package.
