# Changelog

## 0.15.1

- **Tests for stage 7 of the NPC module (no change to the package itself).** The sub-brains with parameters and the heirs of NPCs that override, disable and add states are put into one flat program by the server when it builds, so the runtime needed nothing new; what is added is the proof, from the build to the tick. Two builds of one Loreman project, `Tests/Fixtures/npc-stage7.lorebuild` and `npc-stage7-edited.lorebuild` (the same project after its sub-brains and base brain were edited), and `npc-stage7-limits.lorebuild` (a program of exactly 1000 states made by an override), all written by Loreman's own tests and read here by `NpcBuildReader`.
  - `NpcLayersTests`: one sub-brain (that holds another twice) walks three NPCs along three routes with three rests, and the laps come back to the memory of each (an `InOut` parameter); an heir that overrides the states that hold the hour of sleep, an heir that disables a state and adds one of its own (with memory it added to the brain), an heir that overrides the “any state” of the brain (it heeds one event and not the other, and an event nothing in its program listens to is refused by `world.Send`); after the edit the new state of the sub-brain is walked by every NPC that uses it, also by those that override the state that holds it, a changed default reaches those that take it, the states the heirs kept follow the base, the overrides that still fit still work and what the base dropped does not trouble the heirs, and the save keys of the states that both files have are the same; the program of 1000 states is read and runs.
- Fixes in Loreman that these tests came from: a transition an heir added into a state that a base above it switched off is now told as a problem (it did nothing before and nothing said so), and every problem of a layer has a line that says what to do.

## 0.15.0

- **NPCs in a scene (preview).** An NPC of Loreman is now an object. Put an **`NPC Brain`** on it (*GameObject → Loreman → NPC* makes an object with a brain and a body): pick the NPC from a list with a search box, and when the object is enabled the NPC is spawned in the world of the game (`NpcWorlds`), when it is disabled or destroyed it is taken out. No `Update` runs for an NPC: one **`NpcWorldRunner`**, made by itself, ticks the world. `NpcBrain` has the persistent **instance id** (made by the editor, kept in the scene, a copy of the object gets a new one), the **start class**, **parameter overrides** (a typed value for a parameter of the brain, by its stable key), **marker bindings**, the events `OnSpawned` and `OnStateEntered(path)`, and `Send("Alarm")` (from a UnityEvent), `Send(NpcEvent)` and the typed `Send(new AlarmEvent(true))`; `Instance`, `World`, `Definition`, `Attach` and `Detach` for code.
  - **`NpcMarker`**: put it on the object that is a marker of Loreman for every NPC (a door, a forge, a bed) and pick the marker; an NPC that is sent there goes to the nearest. A binding on the `NPC Brain` (an object for a marker, for that NPC only) goes first. `NpcMarkerReference` is the field with a list of the markers of the project.
  - **`TransformMovement`**: the simplest body (`IMovement`): it slides the transform to a marker, an object or a point; it has an `Update` only while it moves. For a NavMeshAgent or an animator write another `IMovement` (three methods). `NpcBodylessMovement` is the body of an NPC that has none: it walks in the core by distance and speed (or teleports), tells where it is and how long it will take, and an NPC that sleeps is woken when it arrives.
  - **`NpcWorlds`**: the default world, made on the first ask (`await NpcWorlds.GetAsync()`), with the classes of the game: `NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries)` once, before the first NPC starts (the table the code generator wrote; no reflection, safe for IL2CPP stripping). `NpcWorlds.Created` is the place to set the schedule or the inventory; `UseQuestsAsync`, `Use`, `Add`, `CreateWorld`, `Tick`, `Release`. Entering Play Mode without a domain reload and closing the application are handled.
  - **Adapters**: `NpcQuestAdapter` and `NpcDialogueAdapter` pass `QuestChanged` and `DialoguePlayer.Ended` to the NPCs as the built-in events `QuestChanged` (`quest`, `state`) and `DialogueEnded` (`dialogue`, `completed`); both can limit the NPCs that hear it to a radius. `NpcHearing.Within(point, radius)` / `NpcFilters.Within` make the filter for `world.Broadcast(event, filter)`: who hears what is the game's decision.
- **The scheduler** (in the core, no Unity inside). Every instance has a `TickClass`: **Active** every update, **Near** 5 times a second, **Far** once in 2 seconds, **Asleep** not at all; the rates are in `world.Schedule` (`ActiveInterval`, `NearInterval`, `FarInterval`). Instances of a class are **spread over its interval** (each has a phase), so a crowd does not tick in one frame; the rate does not sag by a frame at each tick. An instance that is Asleep is woken by an **event** sent to it, by a **timer** (the end of a `Wait`, a condition on the time in the state, the cooldown of a transition that waits, a movement that tells how long it takes: `NpcInstance.NextWake`, `NpcAction.SecondsToWake`) or by a change of its class. The time it did not run is given to the action as one longer `dt`. `world.Schedule.BudgetMilliseconds` stops an update when its budget is spent: the instances that did not get their turn go first in the next one (`LastTicked`, `LastDeferred`). `INpcLodPolicy` is the game's choice of classes; `NpcDistanceLod` (and `NpcLods.Around(() => player)`) is a ready one by distance, with a **hysteresis** so that an NPC on a border does not flap; the policy is asked about a few instances in each update, all of them within `LodInterval`. The heap of the next ticks is an array: a tick of a world with every class, a policy, a budget and sleepers allocates nothing (tested). `world.Update(now)` with every instance Active is what it was.
  - An instance needs **no GameObject**: far NPCs live only in the core. What `MoveTo` means without a body is up to its `IMovement`: `NpcBodylessMovement`, or your own. `INpcLocated` (movement or body) tells an instance's position to a policy or a filter. `NpcInstance.StateEntered` tells when an instance enters a state.
- **In the editor.** The inspector of `NPC Brain`: the NPC picker, the parameters of the brain (tick a box to override), the markers its brain needs with what stands for each (*bound*, *an NPC Marker of the scene*, *no object*, *nothing in the scene*), the classes of the game for its actions and queries (from the table of the generated code), a help box when no NPCs are imported or the NPC is not in the project, and in Play Mode the state and the class. *Tools → Loreman → NPC → Check Scene* lists what is wrong in the open scenes (no NPC picked, an NPC that is missing, a marker with no object, an action with no class, an override of a parameter that is gone, two NPCs with one instance id, a marker that is not declared). Gizmos: a ring and the name for a marker, lines from a selected NPC to what its markers are bound to.
- **Samples.** *NPC From Loreman*: a guard patrols between two places of the scene, an alarm and a talk interrupt him and he goes back to it, at night the guards sleep; the components above, a demo build of its own (`NpcGuard.lorebuild`) and the classes of the game written by hand. *NPC Basics* mentions where to go next.
- Sleeping and waking in detail: an instance that is Asleep is also woken at the expiry of a kept event that nothing took (so an old event cannot fire when something wakes the NPC much later), and for the next tick when a tick spent its 8 transitions (a long chain of instant states goes on); a condition on a long time in the state (a minute, an hour) wakes it two floats after the time, which a `float` and a strict comparison can tell. `TransformMovement` implements `INpcMovementEstimate` (a body that moves by itself must, for the NPCs that sleep). Giving a level-of-detail policy again lets one that failed try again. `NpcWorlds.UseTables` with a table it already has is nothing (a scene loaded twice). The instance id is not made for a prefab asset or in a prefab stage, and a new id marks the scene dirty. A quest adapter whose start failed may try again.
- Core additions: `NpcSpawn.TickClass`, `NpcDefinition.FindMarkers`, `NpcInstance.TryGetPosition`.
- Tests: the scheduler (rates, phase spread, a class change, budget and carry-over, the longer `dt`, sleeping and waking by event, by `Wait`, by time in the state, by a cooldown, by the end of a movement, hysteresis and the policy of the world, a policy that fails, the filter of who hears, no allocations with every class), the component (spawn and take out, the class, the id, overrides, markers, the body, the guard of the build walking between objects, events), the world of the game, the adapters, and the inspection and the check of a scene.
- Not tested here: loading `NpcWorlds.GetAsync()` from built Addressables in a player, a player build and IL2CPP, the drawing of the inspector by hand.

## 0.14.0

- **NPCs are imported into the project.** A sync makes, for each Loreman project with NPCs, one `NpcCatalog` asset (Addressable `loreman/npc/{project}`, label `loreman.npc`, group *Loreman NPCs*) that holds `npc/npc.bin` of the build, and one Unity Localization string table `LoremanNpc_{project}` with the names, descriptions and lines of the NPCs, a string for each language. They are remade only when the code of the NPC part of the build changed (like the quests); a build without NPCs takes those of an older build away; NPC data that breaks a rule of the core is refused before anything is written. The importer of `.lorebuild` is version 4, so builds that are already in a project are imported again after the update and their NPCs appear. The sync report, the Loreman window (*NPCs in the project*: the NPCs, brain programs, declarations, the size of the data) and the settings (*NPCs*: group, code folder, namespace, *Generate NPC Code*) show them.
- **`LoremanNpcs.GetAsync()`** returns the shared `NpcDatabase` (as `LoremanQuests.GetAsync` does the quest system): `Actions`, `Queries`, `Events`, `Markers`, `Shared`, `Programs`, `Npcs`, `DataOf(projectId)`, `Get` / `TryGet` / `Find`, `NameOf` / `DescriptionOf` / `SpeakerNameOf` / `TextOf` in the language the player has, `Bind`. The token given to `GetAsync` ends only the waiting of that caller (the shared loading goes on), and entering Play Mode lets the database of the last run go. `NpcDefinition.Spawn(world)` makes an instance. **`NpcReference`** is a serializable field with a searchable picker, like `QuestReference`.
- **Code generation** (*Tools → Loreman → NPC → Generate code*, the button in the window, `LoremanCli.GenerateNpcCode`, and after a sync that brought other NPCs) writes C# into `Assets/Loreman/Npc` (setting): `Generated/<Name>ActionBase.g.cs` for each declared action (an abstract class with the parameters as typed properties and the named outcomes as an enum, `[LoremanAction(id, signature)]`), `NpcQueries.g.cs` (abstract query classes), `NpcEvents.g.cs` (event structs: `world.Send(npc, new AlarmEvent(true))`), `NpcMemory.g.cs` (typed keys of markers and variables), `NpcActionRegistry.g.cs` (the table id → class and the `ProjectId` it is for, no reflection, safe for IL2CPP stripping) and `codegen.json` (the C# names pinned to ids); `Actions/<Name>Action.cs` and `Queries/<Name>Query.cs` are made **once**, with a TODO, and never touched again. The output is deterministic, so a file that did not change is not written (no recompile).
  - A rename in Loreman keeps the C# names until *Apply renames*; an added parameter is a new property; a removed one takes its property with it; a changed type changes the type; a deleted declaration keeps its base class as `[Obsolete]` while a class of yours stands on it, until *Clean up* (which removes your class too only if you never changed it). *Rebind ids* takes the code over to a copy of a project (new ids) by name and shape. A dry run (`NpcCodeGenerator.Plan`, `NpcCodegenEditor.DryRun`) lists the files to write and to leave alone; *Apply renames*, *Rebind ids* and *Clean up* ask first.
  - **Where the code lives** is found by the project id in `Generated/codegen.json`: the root folder, or a folder below it. A project with no code takes the root when it is free, else a folder (and namespace) of its own, so a second project never moves the first and a renamed project is found again. After a sync the code of *another* project (a copy has new ids) is not written over: the Console and the window say to use *Rebind ids* (or *Generate code* for a really different project), and `SyncAll` exits with 1. *Rebind ids* also takes over entries whose class the generator made and nobody wrote in.
  - **Names are checked.** A name in the build that is no C# identifier (the server only takes those) makes the generator refuse and write nothing; a pin in `codegen.json` that is no name, or is used twice, is made again with a warning; stems that differ only in case never make files that differ only in case; every line terminator of C# (also U+0085, U+2028, U+2029) is taken out of comments and escaped in strings; the arguments of an event's constructor are unique and never equal to a property (`this.Foo = foo;`).
  - A mistake in a setting of the NPCs stops only the NPC part of a sync; a namespace part may not be a keyword; a failed or refused code generation makes `LoremanCli.SyncAll` exit with 1.
- **Binding.** `NpcActionRegistry.Register(registry, npcs.Actions, npcs.Queries, log)` (`NpcBinder`) puts the classes behind the declarations by id and signature. A declaration without a class, or with one made for another shape, is told **once** (an error) and its states fail; the game does not stop. What is not found by id is looked for by name and shape, with a warning (`Rebound`). The Loreman window shows the table *declaration — class — status* (`NpcBindReport`).
- Core additions (`Loreman.Npc`, still no Unity inside): `NpcParam.Id`, `NpcActionType.OutcomeIds`, `Signature` of queries and events; `NpcQuery` (base of a query class), `INpcEvent` and `NpcWorld.Send<TEvent>` / `Broadcast<TEvent>` (a typed event is written straight into the queue, nothing is allocated), `NpcVarKey<T>` with `npc.Get/Set` and `world.Get/Set`, `NpcMarkerId`, `NpcArgs.Marker` / `Line`, `NpcShape`, `NpcRegistry.MarkReported`. The world does not tell again what the binder told.
- Tests: golden files of the generator (`Tests/Editor/NpcGame/Generated`, compiled with the tests, with the classes of a game filled in: the guard of the fixture build runs on them), the rules of the table (rename, added / removed / retyped parameter, deleted declaration, clean up, a class of the game never overwritten, a copy of a project), the binder, the import (rebuilt by hash), the database, and a compile of everything the generator makes with the compiler of Unity.
- Not there yet: the `NpcBrain` and marker components, level of detail and saving.

## 0.13.1

- **Sample "NPC Basics".** The smallest NPC example, for a start: a cube patrols between two points, rests at each, and runs to a spot when the *Alarm* button is pressed, then goes back to what it was doing (an interrupt with a way back). About 100 lines in three steps, written for a beginner: describe the brain with `BrainBuilder`, make a `NpcWorld` and spawn, call `world.Update(time)` every frame. It brings `TransformMover`, a minimal `IMovement` that slides a Transform (no NavMesh), and needs no build, no input package and no UI package. Its EditMode tests ship inside the sample (`Tests/`): the brain builds, the NPC reaches the first point and then the second, the alarm sends it away and back.

## 0.13.0

- **NPCs from a `.lorebuild` (preview).** The build of Loreman now carries the NPCs of the project (`npc/npc.bin`, a table of their texts for each language `texts/{language}/npc.bin`; the format is in `Documentation~/BUILD_FORMAT.md`), and `NpcBuildReader` reads it into the core's own types (`Loreman.Npc`, no Unity inside):
  - the **declarations** the game implements as `NpcActionType` / `NpcQueryType` / `NpcEventType` (with the signature of the shape, so a class made for another shape is told from the one of the build), markers and shared variables: `NpcBuildData.FindAction("Sleep")`;
  - the **programs**: each brain is already expanded by Loreman (sub-brains put in with their arguments worked in, the layers of the bases laid over it, equal programs shared), and goes through the same checks of the core as one built with `BrainBuilder`; one that breaks a rule is refused as damaged data (`DialogueFormatException`);
  - the **NPCs** (`NpcDefinition`): id, name, description, speaker, tick class (`NpcTickClass`), template flag, the program and the values they give to its parameters and memory (`NewSpawn()`, `Spawn(world)`).
  - Keys of states, transitions and variables are made of ids, so they survive renames and overrides of an heir. Fields a later version adds at the end of a record are skipped.
  - Damaged data cannot ask for more than it holds: a count is held to the bytes left of its record, and a value an NPC gives must be for a variable its program has, of its type.
- `NpcSpawn.SetKey(key, value)` gives a value to a variable by its key (how the NPCs of a build give theirs).
- The inspector of a `.lorebuild` counts its NPCs; the importer is version 3, so builds already in a project are imported again. Importing the NPCs into Addressables, code generation and the `NpcBrain` component come later.
- Tests: `NpcBuildReaderTests` read `Tests/Fixtures/npc.lorebuild` (the build of Loreman's “NPC Basics” sample) and run its guard for a few ticks (a patrol by a sub-brain with parameters, sleeping at night, an alarm and a talk that interrupt and return); damaged data is refused.

## 0.12.0

- **NPC brains: the core (preview).** The first part of the NPC module: a state graph runtime with no Unity inside (namespace `Loreman.Npc`, in `Loreman.Dialogues.Core`). Brains are built in code with `BrainBuilder`; reading them from a `.lorebuild`, code generation, the scene component, level of detail and saving come in later versions, and the API may still change until then. See *NPC brains (core, preview)* in the README.
  - States: action, composite (may *resume*), parallel (2–4 branches, the first is the main one), sub-brain with local memory and named exits, exit.
  - Transitions: local, global (*from any state*) and finish (by status, outcome or named exit), with priorities, events, conditions, cooldowns, limits of fires, effects on memory, uninterruptible states and forced transitions, interrupts with a way back (up to 4).
  - One shared `BrainProgram`, a small `NpcInstance` for each NPC; parameter, local, NPC and world-wide memory; a typed event queue; a random generator for each instance.
  - Actions (`NpcAction`) and queries of the game; built in: `Wait`, `SetMemory`, `SendEvent`, `MoveTo` / `StopMoving` (through `IMovement`), the quest actions (through `IQuestActions`), `GiveItem` / `TakeItem`.
  - A tick of a running world allocates nothing.
- The old BehaviourMachine package is not changed and there is no compatibility layer: its graphs are written again with `BrainBuilder`.

## 0.11.2

- **The Loreman window shows every setting.** The voice-over settings (*Optimize Voice Overs*, *Voice Quality*, *Force Mono*, *Stream Larger Than KB*), the Addressables group of the items and *Compress Item Icons* were only on the settings asset. They are in the window now, with the same tooltips; changes are saved and can be undone.
- The settings are grouped the same way in the window and in the inspector: *General*, *Dialogues & voice-overs*, *Items*, *Quests*, *Languages* (*Create Missing Locales* is under *Languages* now). Saved settings are not affected.
- **An empty Addressables group of the items is reported** as an error, like the other groups, and stops the sync.

## 0.11.1

- **Removed** the menu item *Tools → Loreman → Settings*: it opened the same window as *Tools → Loreman → Window*, where the settings are the *Settings* section. *Select Settings Asset* stays and shows the asset with all the settings.

## 0.11.0

- **The Quest Monitor shows the quests of the open scenes before Play Mode.** Chain by chain and quest by quest: the objects that refer to it, the component, what it does (*completes on zone enter*, *starts chain*, *listens*, ...), *once* / *only when active* / *inactive object* / *disabled*; a click selects and pings the object.
  - Looks through all loaded scenes (inactive objects and prefab instances too) and the open Prefab Mode: triggers (your subclasses too), State Listener, Quest System, and every `QuestReference` / `QuestChainReference` / `QuestCommand` field your components serialize.
  - Problems: empty references, ids that no catalog has, chains or quests that two catalogs have, damaged catalogs.
  - *Show not wired* lists also what nothing in the scene refers to. Refreshes after changes of the hierarchy, components, scenes, undo / redo and imports, and with the *Refresh* button; nothing is looked through in Play Mode.
- **Moved:** the menu item is now *Tools → Loreman → Quest Monitor* (it was under *Window → Loreman*). The items of *Tools → Loreman* have a fixed order.

## 0.10.0

- **Quest Monitor** (*Window → Loreman → Quest Monitor*, or the button in the Loreman window): an editor window that shows, in Play Mode, which quests are locked, available, active, completed, failed or cancelled.
  - Quests grouped by chain, each with a coloured state, *optional* / *manual* marks and, when locked, what it waits for.
  - Counts per state that switch the states on and off, a search by name, *Only active*, and a log of the last 50 changes with their time.
  - Debug buttons: *Start / Fail / Reset* a chain, *Start / Complete / Fail* a quest, enabled only while the call would change something.
  - Shows the shared quest system and any other that is alive (a list to pick from), selects the `QuestSystemComponent` or the catalog asset, and offers to load the shared system when nothing has asked for it.
  - Editor only: nothing of it is in a player build.
- `QuestSystem.QuestsIn(QuestState)` and `QuestSystem.ChainsIn(QuestChainState)`.

## 0.9.0

- **Quests.** The package reads the quest chains of a `.lorebuild` (`quests/quests.bin`) and runs them:
  - **Import:** one `QuestCatalog` asset for each Loreman project (Addressable `loreman/quests/{project}`, label `loreman.quests`, group *Loreman Quests*) and one string table for the words (`LoremanQuests_{project}`). Quests are remade only when their code changed; a build without quests removes those of an older one. The window, the inspector of a `.lorebuild` and the sync report show them. Builds that are already in a project are imported again after the update, so their quests appear.
  - **`QuestJournal`** (no Unity inside): the states of quests and chains, parallel quests, All / Any joins, manual starts, optional quests, failure branches. `IQuestActions` never throws; events `QuestChanged` / `ChainChanged` may be handled by calling it again. `Save` / `Load` (`QuestSave`) work a save of an older build out again.
  - **`QuestSystem`** (`await LoremanQuests.GetAsync()`): definitions with localized names and descriptions, predecessors and successors; `Find`, `Get(reference)`, `StateOf`, `ActiveQuests`; `TextsChanged`; JSON save and load. `QuestSystemComponent` gives a scene UnityEvents and saving to PlayerPrefs.
  - **`QuestReference` / `QuestChainReference`** fields with a searchable picker.
  - **Triggers:** zone (3D, 2D), interaction, timer, dialogue, item count, event, and a state listener.
  - Sample **Quests**: a scene that plays by itself, with a quest log. Needs no input and no UI package.
- `DialoguePlayer` has `CurrentDialogueId` and a new event `Ended(dialogueId, completed)`, raised after `Finished` (and, with `completed` false, when another dialogue replaces the one that plays). `Finished` is as before.
- The pickers of the inspector share one window class.

## 0.8.0

- **Items.** The `.lorebuild` of Loreman now carries the items of the project (names, descriptions, number and text parameters, folders, pictures), and the package turns them into a ready system:
  - **Import:** one `ItemCatalog` asset for each Loreman project (all items in one small Addressable), one string table for their words (a language each, the base language fills what is not translated), and the pictures as sprites (Addressables, one bundle, identical pictures are one file). Items are remade only when their code changed; a build without items removes the items of an older one.
  - **`ItemDatabase`** (`await LoremanItems.GetAsync()`): every item at hand, by id, by `ItemReference`, by name, by folder (`InFolder`) or by search (`Search`); `ItemDefinition` has `Name`, `Description`, `Folder`, `GetStat("Damage")`, `Stats`, `GetField("Lore")`, `LoadIconAsync()` and follows the language of the player.
  - **`ItemReference`**: a field of a component with a picker that has a search box and shows the pictures. The window lists the items too.
  - **`Inventory`** (no Unity inside) and **`InventoryComponent`**: slots, stacks, `Add` / `Remove` / `Move` / `Split` / `Sort` / `TransferTo`, `TryAdd` / `TryRemove` (all or nothing), events, JSON save and load that survives items deleted in Loreman. A number parameter called **Max Stack** sets how many fit in a slot.
  - Sample **Inventory** (uGUI): slots with pictures, details, moving, adding, sorting, saving, language; played in Play Mode by the tests.
- The demo build of the samples has seven items now (the same project and dialogue ids as before, so a project that has the old demo is synced in place).
- A build inside a package (the package's own test fixtures) is no longer synced into the project; only the builds in `Assets` are.

## 0.7.0

- **A dialogue clip is as long as its dialogue** when the dialogue goes on by itself. Picking the dialogue or changing *Auto Advance* / *Seconds* sets the length of the clip (and the **Fit Clip To Dialogue** button in the inspector does it on demand). The inspector shows how long the dialogue takes: lines count their time (*After Voice Over*: the longest recording of the line among the languages, plus the pause), a choice counts only its longest answer, a loop is counted once round. The clip gets half a second of slack.
- `DialogueLengthEstimator` (pure, tested) and `DialogueLengthMeasure` (reads the imported dialogue and its audio tables) are public, in case a game wants the length of a dialogue.

## 0.6.1

- **Timeline sample showed magenta objects in URP/HDRP projects** (the primitives carried the Built-in pipeline's material). The sample now paints its objects at run time with the default material of the render pipeline in use, so it looks right in Built-in, URP and HDRP.

## 0.6.0

- **Unity Timeline integration.** A *Loreman/Dialogue Track* takes *Dialogue Clips*: when a clip starts, the `DialoguePlayer` bound to the track plays the dialogue and the timeline waits there until it is over (or goes on and stops the dialogue at the end of the clip). The dialogue is picked from the searchable list and the clip shows its name. Optional: the assembly exists only where `com.unity.timeline` 1.6 or newer is installed.
- **Automatic advance** for cutscenes: `DialoguePlayer.SetAutoAdvance(Manual | AfterSeconds | AfterVoiceOver, seconds)`. A choice always waits for the player; with `AfterVoiceOver` a line goes on when its recording has been said.
- New sample **Timeline Dialogue** (scene, timeline asset, animation clips), played in Play Mode by the tests: the timeline is held while the dialogue runs and goes on after it.

## 0.5.3

- The package is named **Loreman** in the Package Manager (it was "Loreman Dialogues") and the author is **Ousiron**. Samples are imported to `Assets/Samples/Loreman/<version>/…` now. The package id `com.loreman.unity` and the code namespaces are unchanged.

## 0.5.2

- **UI Toolkit sample drew no text.** Its Panel Settings pointed at the default theme of the project that made the sample, a file that does not exist anywhere else (Unity warned: *No Theme Style Sheet set to PanelSettings DialoguePanelSettings, UI will not render properly*). The sample now ships its own theme, `DialogueTheme.tss` (it imports Unity's default runtime theme), and the Panel Settings use it.
- The UI Toolkit sample makes an `EventSystem` with the Input System's UI module when the scene has none (found by name, so it compiles without the Unity UI / Input System packages).
- The sample scenes are now also played in a project that uses **only the new Input System**, clicking the Talk buttons with a virtual mouse (Canvas and UI Toolkit), and the test fails on the theme warning.

## 0.5.1

- **UI Toolkit sample showed nothing** in projects where Unity does not make default Panel Settings for you: the scene was saved without its Panel Settings reference (the generator loaded the asset before `NewScene`, which unloaded it). The scene references `DialoguePanelSettings` now, and the screen warns and falls back to defaults if the reference is ever missing. (It worked in the clean test projects only because of that default.)
- The automatic sync after a recompile now **waits** until the editor is free instead of giving up when it is still compiling or importing (after a package update nothing was synced until you ran Sync by hand).

## 0.5.0

- **Builds of different Loreman projects live side by side.** Each build has a catalog of its own (`Catalogs/{project}.asset`, label `loreman.catalog`) and a speakers table of its own; a sync reads, writes and removes only its own project's dialogues. Before, one catalog served the whole Unity project and syncing a second build (for example a sample's demo build) **removed the dialogues of the first**. The first sync after the update removes the old catalog and speakers table and re-syncs each build into its own (dialogue assets are adopted, nothing is lost).
- API: `DialogueService.Catalog` is now `Catalogs` (all of them) and `Dialogues` (all dialogues); `IAssetLoader.FindAddressesAsync`, `IDialogueTextSource.InitializeAsync(catalogs)` and `GetSpeakerText(projectId, key)`; the dialogue picker, the window and the auto-sync work over all catalogs.
- **Voice-overs are imported as game audio** (Vorbis 50%, mono, streamed when long): on two real 4–5 minute recordings 8.2 MB → 3.0 MB in the build and about 75 MB less RAM. Settings in the window; applied once per recording.
- Samples choose their own dialogue (the scene stores its id), so they work in a project that has other builds. Fixed the Canvas sample not compiling in projects that use the new Input System (a method named `Type` hid `System.Type`).
- Long streamed clips are played as the clip of the source (`DialoguePlayer`, Basic Dialogue), not with `PlayOneShot`.

## 0.4.0

- **`DialoguePlayer`** component: owns the service, plays a dialogue and its voice-overs, raises `Ready` / `Presented` / `Refreshed` / `Finished` / `Failed`; `Play`, `Advance`, `Choose`, `Stop`. A screen only listens to it.
- Samples: **Canvas Dialogue UI (uGUI)** and **UI Toolkit Dialogue UI** (UXML + USS + Panel Settings), each self-contained with a scene and the demo build. All four sample scenes are verified in Play Mode, clicking their buttons.
- The searchable dialogue picker (0.3.1) is part of this release.
- The import tests refuse to run in a project that already has Loreman data (they would overwrite it).

## 0.3.1

- The dialogue field (`DialogueReference`) opens a **searchable picker**: the search box is focused, every word must match the group or the name, ↑ ↓ Enter Esc work, best matches first, × clears. The search lives in `DialogueSearch` (tested without the editor).
- The dialogue list in the Loreman window has the same search.

## 0.3.0

- **Loreman window** (*Tools → Loreman → Window*): builds and their sync state, add a build file, settings with validation, languages ↔ Unity locales, the dialogues of the catalog.
- **Self-contained samples**: each brings its scene, its script and a demo build (`CityGate.lorebuild`); import, open the scene, press Play. Both are verified in Play Mode.
- The project is synced again after a recompile when it is not at a build (a build imported together with scripts, e.g. a sample, is no longer missed).
- The sync makes the *Localization Settings* asset when the project has none, and notices when a dialogue or the catalog lost its Addressables entry.
- `LoremanCli.SyncAll` / `ForceSyncAll` for build machines; settings are validated before a sync.
- The importer reads the recordings of a dialogue one by one (the matching change in Loreman streams the build).

## 0.2.0

- Voice-overs: imported as audio clips into one Localization asset table per dialogue (a clip per language); `DialogueView.HasAudio`, `DialogueConversation.LoadAudioAsync`, `IDialogueAudioSource` / `LocalizationAudioSource`. Needs a build of format version 2 (graph version 1 files are still read).
- `DialogueReference`: pick a dialogue in the inspector from a list.
- Samples: Basic Dialogue, Preload and Resume.

## 0.1.0

- `.lorebuild` importer: Addressables graphs, one Unity Localization table per dialogue, speakers table, locales, incremental sync.
- Runtime: `DialogueService`, `DialogueConversation`, `DialogueLibrary` (on-demand loading, reference counting), `LocalizationTextSource` (current language with fallback to the base language, live language switch).
