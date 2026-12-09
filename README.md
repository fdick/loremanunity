# Loreman

Plays the dialogues of a [Loreman](https://github.com/fdick/Loreman) project in Unity 6.3+, and brings its [items](#items-and-the-inventory) and [quests](#quests). Loreman packs a project into one `.lorebuild` file; this package
turns it into **Addressables** and **Unity Localization** tables, so a dialogue and its words are loaded only when the game plays it, in the language being played.

## Install

Package Manager → Add package from git URL (or *from disk*). It depends on `com.unity.addressables` and `com.unity.localization`, which Unity installs with it.

## Quick look (no Loreman project needed)

*Package Manager → Loreman → Samples → import **Basic Dialogue*** → open its scene → Play. The sample brings a demo build and everything else; see [Samples](#samples).

## The Loreman Settings window

*Tools → Loreman → Settings* (the quests have a window of their own, the [Quest Monitor](#quest-monitor-the-quests-of-a-scene-and-of-the-running-game), and the NPCs the [NPC Monitor](#npc-monitor-the-state-machine-of-an-npc-as-it-runs)): the builds in the project and whether each is synced (Sync / Force sync / Show), **Add a .lorebuild file…** (copies a build into `Assets/Loreman/Builds`, synced at once), all the settings of the importer with problems said as you type (*General*: output folder; *Dialogues & voice-overs*: Addressables group, one bundle per dialogue, how the recordings are imported; *Items*: Addressables group, compressing the pictures; *Quests*: Addressables group; *NPCs*: Addressables group, the folder and namespace of the NPC code, whether a sync makes it; *Languages*: creating missing locales, language mapping), each language with the Unity locale it goes to and how much of it is translated, and the dialogues, items, quests and NPCs of the project (for the NPCs also the table of the classes the game has, and the buttons of the code generator). On a build machine: `Unity -batchmode -quit -projectPath … -executeMethod Loreman.Dialogues.Editor.LoremanCli.SyncAll` (exits with 1 when a sync fails).

## Workflow

1. In Loreman, on the project list, press the hammer on the project (or right click → *Build for the game*). A `my-game.lorebuild` file is saved.
2. Put it anywhere under `Assets/` of the Unity project (or use the window above). Replacing it later is enough: **it is synced when it is imported**, and again after a recompile if the project is not at a build yet (or use *Tools → Loreman → Sync All Builds*). The first sync also makes the *Localization Settings* asset when the project has none.
3. The importer makes, in `Assets/Loreman/Generated` (settings: *Tools → Loreman → Settings*, section *Settings*; the same ones are on the asset, *Tools → Loreman → Select Settings Asset*), only what changed:
   - `Catalogs/{project}.asset` — the small list of dialogues, speakers and languages of **one Loreman project** (Addressable `loreman/catalog/{project}`, label `loreman.catalog`). Every build has a catalog of its own, so **builds of different projects live side by side** (your game's build and the samples' demo build, say); syncing one never touches the other. Two files of the same project replace each other;
   - `Dialogues/{id}.asset` — one graph per dialogue (Addressable `loreman/dialogues/{id}`, a bundle of its own);
   - one Unity Localization **string table per dialogue** (`LoremanDialogue_{id}`) and one for the speakers (`LoremanSpeakers`), with the Unity locales the project lacks;
   - the **voice-overs**: the recordings are imported as `AudioClip`s under `Audio/{dialogue}/{language}/` and put in one Localization **asset table per dialogue** (`LoremanAudio_{id}`), a clip per language. They are imported as **game audio**, not as music: Vorbis, mono, quality 0.5, and streamed from disk when long (see *Size* below).
4. Build Addressables as you do for the rest of the game (*Build Addressables on Player Build* is on by default in Addressables 2.x).

   The items, the quests and the NPCs of the build become a small catalog each, with a string table for their words (see [Items](#items-and-the-inventory), [Quests](#quests) and [Importing the NPCs and generating code](#importing-the-npcs-and-generating-code)).

Do not edit the generated assets: they are remade from the build. Commit them with the rest of the project (or generate them in CI with *Sync All Builds*).

## Play a dialogue

The quickest way is the **`DialoguePlayer`** component (*Add Component → Loreman → Dialogue Player*): it owns the service, loads and plays the dialogue, plays the voice-over, and gives you the events for your screen:

```csharp
player.Presented += view => ShowLineOrChoice(view);   // a line, or a choice
player.Refreshed += view => ShowLineOrChoice(view);   // the language changed: the same, in the new words
player.Finished  += HideScreen;
player.Play();  // or Play(dialogueId);   then player.Advance();  player.Choose(optionIndex);  player.Stop();
```

The same thing by hand, with the service:

```csharp
using Loreman.Dialogues;

var dialogues = DialogueService.CreateDefault();   // Addressables + Unity Localization
await dialogues.InitializeAsync();                 // loads the catalog and the speakers' names, once

using var talk = await dialogues.StartAsync(dialogueId);   // loads this dialogue's graph and words
talk.Presented += view =>                                   // a line, or a choice
{
    ShowName(view.Speaker.Name, view.Speaker.Color);
    ShowText(view.Text);
    foreach (var option in view.Options) ShowButton(option.Index, option.Text);
};
talk.Refreshed += view => Redraw(view);            // the player changed the language: same line, new words
talk.Finished += Close;

talk.Start();
// later: talk.Advance();  or  talk.Choose(option.Index);
```

Voice-overs are loaded when you ask, not with the dialogue:

```csharp
talk.Presented += async view =>
{
    Show(view);
    if (!view.HasAudio) return;
    var clip = await talk.LoadAudioAsync(view);          // for an answer: talk.LoadAudioAsync(view, option.Index)
    if (clip != null) audioSource.PlayOneShot(clip);     // null: nothing recorded in this language
};
```

In the inspector, a field of type `DialogueReference` is a button with the name of the dialogue. A click opens a list **with a search box that has the focus at once**: type part of a name or of a group (several words work, in any order: `town gate`), ↑ ↓ to move, Enter or a click to pick, Esc to close; names that begin with what you typed come first, and the current dialogue is marked. The × clears the field, and a dialogue the catalog no longer has is shown in red as `(missing)`. You never type an id:

```csharp
[SerializeField] private DialogueReference greeting;    // ... await dialogues.StartAsync(greeting);
```

`dialogueId` is the id of the dialogue in Loreman (`catalog.Dialogues[i].Guid`; the ids never change). Disposing the conversation lets the graph and the texts go.
`dialogues.PreloadAsync(id)` loads a dialogue ahead of time and keeps it until the handle is disposed. `view.Note` is the designer's note exactly as typed in
Loreman (conditions, effects…): the package does not read it, your game may. `view.NodeId` can be saved and passed to `talk.JumpTo(id)` to carry on later.

## Items and the inventory

The items of the Loreman project (the Items tool: names, descriptions, pictures, number and text parameters, folders) are in the same `.lorebuild` (the build settings have a switch) and are imported with it.
Everything below works after the first sync.

```csharp
var items = await LoremanItems.GetAsync();            // the shared database, loaded the first time
var sword = items.Find("Iron Sword");                 // by name, in the language of the player (case does not matter)
sword.Name; sword.Description; sword.Folder.Path;     // "Weapons"
sword.GetStat("Damage");                              // 12 (a number parameter; "15 pt" is sword.Stats[i].ToString())
sword.GetField("Lore");                               // a text parameter
var icon = await sword.LoadIconAsync();               // a Sprite, loaded when asked for
foreach (var item in items.InFolder("Consumables")) ...
var found = items.Search("heal pot");                 // for a search box
```

In the inspector an `ItemReference` field is a button with the picture and the name of the item; a click opens a list with a search box (type, ↑ ↓, Enter), the × clears it.

```csharp
[SerializeField] private ItemReference key;            // items.Get(key)
```

**The inventory** is `InventoryComponent` (*Add Component → Loreman → Inventory*): the number of slots (0: no limit), what it starts with, and

```csharp
bag.Add(potion, 3);                       // returns how many did not fit; bag.Add("Health Potion") works too
if (bag.Has("Rusty Key")) OpenDoor();
bag.TryRemove(potion, 1);                 // all or nothing
bag.Inventory.Move(from, to);             // merges onto the same item, swaps otherwise; Split, Sort, RemoveAt, TransferTo…
bag.Changed += change => RefreshScreen(); // once for each operation
PlayerPrefs.SetString("bag", bag.SaveToJson());   // and bag.LoadFromJson(...): items deleted in Loreman since are dropped
```

The inventory logic itself is the plain C# class `Inventory` (it knows nothing about Unity or about what an item is, only how many fit in a slot: `IStackRules`), so a chest, a shop, an equipment panel or a test uses the same code.
**How many fit in a slot** is a number parameter of the item called **Max Stack** (*Stack*, *Stack Size* also work; case and spaces do not matter): give the potion `Max Stack 5` in Loreman and 5 fit. An item without it does not stack. Another rule: `items.StackRule = item => ...`.

Words follow the language: when the player changes the Unity Localization language, `item.Name` is in the new one and `items.TextsChanged` is raised. The pictures are Addressables that are loaded when asked for and let go with the database.

## Quests

The quest chains of the Loreman project (the Quests tool: what the player has to do, in what order, what happens when something fails) are in the same `.lorebuild` (the build settings have a switch) and are imported with it.

```csharp
using Loreman.Quests;

var quests = await LoremanQuests.GetAsync();               // the shared quest system, loaded the first time
quests.QuestChanged += change => Log(change.Quest.Name + ": " + change.State);
quests.ChainChanged += change => { if (change.State == QuestChainState.Completed) Reward(change.Chain); };

quests.StartChain(mainStory);                              // a QuestChainReference field of a component
var meet = quests.Find("Meet the guard");                  // by name, in the language of the player; quests.Get(reference) by a field
quests.CompleteQuest(meet.Id);                             // false (and nothing happens) when the quest is not active
quests.StateOf(meet);                                      // QuestState.Completed

foreach (var quest in quests.ActiveQuests) ...             // for a quest log: quest.Name, .Description, .Chain, .IsOptional, .Successors
quests.QuestsIn(QuestState.Completed);                     // the quests in any state; quests.ChainsIn(QuestChainState.Active) for chains
PlayerPrefs.SetString("quests", quests.SaveToJson());      // and quests.LoadFromJson(...)
```

**States.** A quest is *Locked*, *Available*, *Active*, *Completed*, *Failed* or *Cancelled* (the last three are final); a chain is *NotStarted*, *Active*, *Completed* or *Failed*.

- Starting a chain unlocks its first quests. An unlocked quest becomes *Active*, or *Available* when it has a manual start (`StartQuest`).
- A link is followed when the quest it leaves is completed (or failed, for a failure link). A quest with several incoming links waits for all of them, or for one (*Join*); when its way is closed it is *Cancelled*.
- A failed quest that has a failure link goes down that branch. A failed quest that has none **fails the chain**, unless it is optional.
- A chain is *Completed* when every quest that is not optional is over; the optional ones still open are cancelled. A chain with no such quest is completed when every quest is over (an empty one at once).

The calls (`StartChain`, `StartQuest`, `CompleteQuest`, `FailQuest`, `FailChain`, `ResetChain`: `IQuestActions`) never throw: one that does not fit the state returns `false`. A handler of the events may call them.

**Save and load.** `SaveToJson` / `LoadFromJson` (or `Save` / `Load` with a `QuestSave`, a plain serializable class). A save of an older build is worked out again over the quests as they are now: what the player completed or failed stays, a running chain gets its locked, available, active and cancelled quests from the new links (and may complete at that moment), a chain that had ended stays ended, and what the build no longer has is ignored. A load raises `Restored` (draw everything again; no reward is given twice), then ordinary events only for what the new build changed.

**In a scene, without code.** `QuestReference` and `QuestChainReference` fields are buttons with a searchable list. *Add Component → Loreman → Quests*:

| Component | Sets off when… |
|---|---|
| **Zone Trigger** (3D) / **Zone Trigger 2D** | something enters a trigger collider (filter by tag and layers) |
| **Interact Trigger** | you call `Interact()` from your input; optionally only while somebody is in its trigger collider (`CanInteract`, *Range Entered / Exited* for a prompt). The package reads no input itself |
| **Timer Trigger** | a time has passed (“fail the quest after 60 s”) |
| **Dialogue Trigger** | a dialogue of a `DialoguePlayer` is over, or a given line of it is shown |
| **Item Trigger** | an `InventoryComponent` holds enough of an item |
| **Event Trigger** | a UnityEvent, an animation event or a Timeline signal calls `Fire()` |
| **State Listener** | (the other way round) a quest or chain is active, completed, failed or neither: UnityEvents, applied also when enabled and after a load |
| **Quest System** | the quests for a scene: chains to start, UnityEvents with the names, saving to PlayerPrefs |

Every trigger has a **command** (start a chain, start / complete / fail a quest, fail / reset a chain), **Once** (it reacts a single time; loading a save arms it again) and **Only When Active** (on by default: it reacts only while the command would change something, so a zone passed too early is not spent, and a timer runs only while its quest is active). Triggers that are set off before the quests are loaded do their work when they are. Your own trigger is a class derived from `QuestTrigger` that calls `Fire()`. A zone reacts to *entering*: something that already stands in it when the quest becomes active has to come in again.

The quests live in the shared `QuestSystem` (`LoremanQuests`), not in the scene, so they carry over from scene to scene. The state machine alone is the plain C# class `QuestJournal` (no Unity inside).

### Quest Monitor: the quests of a scene and of the running game

Open *Tools → Loreman → Quest Monitor* (or the **Quest Monitor…** button of the Loreman Settings window) and dock it where you like. It is a window of the editor; nothing of it is in a build of the game.

#### Before Play Mode: what the open scenes do with the quests

- **What is shown:** chain by chain and quest by quest, every object of the open scenes that refers to it: its place in the hierarchy, the component, what it does (*completes on zone enter*, *starts chain on interaction*, *fails after 12 s*, *listens*, *starts chain when loaded*) and the marks *once*, *only when active*, *inactive object*, *disabled*. **Click a row** to select and ping the object.
- **What is looked through:** every loaded scene, inactive objects and prefab instances included, and the prefab that is open in Prefab Mode: the package's triggers (your own subclasses of `QuestTrigger` too), the State Listener, the Quest System, and any `QuestReference`, `QuestChainReference` or `QuestCommand` field your own components serialize, also inside lists and serializable classes. Not followed: references inside other assets a component points at (a ScriptableObject, a prefab that is only referenced), and ids you keep as text. Of one component the first 2000 values that could lead to a reference are looked at (the window says when there were more).
- **Names** come from the imported quest catalogs, in the language of the project. With several builds each chain says its project.
- **Problems** are listed on top: a reference with nothing picked, an id that no catalog has (deleted in Loreman, or the build is not synced), a chain or quest that two catalogs have (the game takes only one), a damaged catalog.
- **Show not wired** lists also the chains and quests of the catalogs that nothing in the open scenes refers to, marked *not wired in this scene*. (A quest may well be moved on by code alone, or by another scene.)
- It looks again a moment after the hierarchy or a component changes, a scene is opened, closed or saved, undo / redo and an import; **Refresh** does it on demand. Nothing is looked through while nothing happens, nor in Play Mode.

#### In Play Mode: the states of the quests

- **What is shown:** every chain with its state and how many of its quests are over, and every quest with a coloured badge: *Locked*, *Available*, *Active*, *Completed*, *Failed* or *Cancelled*. *Optional* and *manual* quests are marked, and a locked quest says what it waits for (“waits for: Meet the guard (completed)”, “waits for any of: …”). Hover a name for the description.
- **Finding:** the coloured buttons on top count the quests in each state; click one to hide or show that state. **Only active** shows just what is going on now. The search box takes words of the name of a quest or of its chain.
- **Moving the quests on (debugging):** *Start*, *Fail* and *Reset* for a chain; *Start*, *Complete* and *Fail* for a quest. A button is enabled only while the call would change something. They act on the running game: its events are raised and its triggers and listeners react. Nothing is saved by the window.
- **Recent changes:** the last 50 changes of states, with the time, from the moment the window began to watch. Leave it open before pressing Play to see the chains start.
- **Which system:** the shared one (`LoremanQuests`) comes first; if the game made other `QuestSystem`s, pick from the list at the top. **Select Component** selects the Quest System component(s) of the scene that use it, **Ping Catalog** the catalog asset(s).
- **Nothing there?** If nothing has asked for quests yet, **Load Quests** loads the shared system (no chain is started).

In Play Mode it draws again only when a quest system reports a change, so it costs nothing while nothing happens.

## NPC brains (preview)

**Where to start:** import the sample **NPC Basics** (*Package Manager → Loreman → Samples*), open its scene and press Play: a cube patrols, and runs to a spot when you press *Alarm*. It is about 100 lines, and shows the core alone. For NPCs made in Loreman and put in a scene see **NPC From Loreman** and [NPCs in a scene](#npcs-in-a-scene). The guide to the whole tool (what a brain is, a first NPC in ten minutes, the words of the web app, troubleshooting) is [docs/NPC.md in the Loreman repository](https://github.com/fdick/Loreman/blob/main/docs/NPC.md).

**NPC samples**

| Sample | Shows | Needs |
|---|---|---|
| **NPC Basics** | `BrainBuilder`, `NpcWorld`, a minimal `IMovement`; a patrol and an alarm that interrupts it, then *Resume* | nothing (no build, no UI package) |
| **NPC From Loreman** | NPCs made in Loreman: `NPC Brain`, `NPC Marker`, `Transform Movement`, the generated classes filled in by hand; alarm, talk, sleep at night | its own build, `NpcGuard.lorebuild` |
| **NPC Talk** | interrupt and return as a conversation: a real `DialoguePlayer` dialogue, `NpcDialogueAdapter`, a quest given by the villager (`StartChain`) and `NpcQuestAdapter`, `StateEntered` | its own build, `NpcTalk.lorebuild` (one dialogue, one quest); the brain is written in code |
| **NPC Crowd** | 1000 to 2000 NPCs with no GameObject: `NpcBodylessMovement`, `NpcDistanceLod`, the counters of the scheduler, a budget, `Save` / `Load` of the whole crowd, NPC Monitor on a world you tick yourself | nothing |

A **brain** is a graph of states that decides what an NPC does. This version brings the engine-free core (`Loreman.Npc`, in `Loreman.Dialogues.Core`): brains are **built in code** or **read from a `.lorebuild`**
(`NpcBuildReader`, below), the NPCs of a build are **imported** into the project and **C# classes are generated** for what the game has to implement ([Importing the NPCs and generating code](#importing-the-npcs-and-generating-code)).
NPCs are put in a scene with the **`NPC Brain`** component ([NPCs in a scene](#npcs-in-a-scene)); a scheduler ticks far NPCs less often; a world of NPCs can be **saved and loaded into a newer build** of the game ([Saving NPCs](#saving-npcs)). The API may still change.

Loreman and the NPC Monitor use other words than the code: *Group* is a composite, *Remember step* is `Resume()` of a composite, *Any time* is `Any(...)` (a global transition), *Resume* is `BrainBuilder.Back`, *Update rate* is `NpcTickClass`, a *Variant* is an NPC with a base, the *Catalog* holds the declarations.

```csharp
using Loreman.Npc;

var attacked  = new NpcEventType("Attacked", new[] { new NpcParam("by", NpcValueType.Entity) });
var fightType = new NpcActionType("Fight", new[] { new NpcParam("enemy", NpcValueType.Entity) });

var b      = new BrainBuilder("Guard");
var gate   = b.Param("gate", NpcValue.Zero(NpcValueType.Marker));
var enemy  = b.Memory("enemy", NpcValue.Entity(null));
var walk   = b.State("Walk").MoveTo(gate);
var rest   = b.State("Rest").Wait(3f);
var fight  = b.State("Fight").Action(fightType, enemy);
walk.OnSuccess(rest);
rest.OnSuccess(walk);
b.Any(fight).On(attacked).Interrupt().Set(enemy, NpcArg.Field("by")); // from any state, with a way back
fight.OnFinished(BrainBuilder.Back);                 // BrainBuilder.Back = Resume
b.Start(walk);
BrainProgram guard = b.Build();                       // one for all guards; throws and lists what is wrong

var registry = new NpcRegistry().Register<FightAction>(fightType);
var world    = new NpcWorld(registry, new UnityNpcLog());
var npc      = world.Spawn(guard, new NpcSpawn { Movement = new GuardLegs() }.Set(gate, NpcValue.Marker(gateId)));

world.Update(Time.timeAsDouble);                      // each frame
world.Send(npc, new NpcEvent(attacked).Set("by", NpcValue.Entity(wolf)));
```

The game writes the actions, the body (`IMovement`) and the log:

```csharp
public sealed class FightAction : NpcAction
{
    // one object serves one active state and is reused: set your fields here
    public override NpcStatus OnEnter(NpcContext ctx) => NpcStatus.Running;

    public override NpcStatus OnTick(NpcContext ctx, float dt) => Args.Entity(0) == null ? NpcStatus.Success : NpcStatus.Running;

    public override void OnExit(NpcContext ctx, NpcExitReason reason) { }
}

public sealed class UnityNpcLog : INpcLog
{
    public void Warning(string message) => Debug.LogWarning(message);

    public void Error(string message, Exception exception) => Debug.LogError(message + (exception == null ? "" : "\n" + exception));
}
```

Quests work through `world.UseQuests(journal)`, or with the shared quest system `world.Quests = quests; world.QuestStates = new NpcQuestJournalStates(quests.Journal);`. Items need an `INpcInventory`, questions to the game are `NpcQueryType` + `registry.Register(query, ...)`.

**One tick of an instance:**

1. The events that wait, one by one: each walks the active path from the root inwards; at every level the global transitions first, then those of the active state, **those that wait for this event and those that wait for none alike**; the first that fits fires and nothing deeper on that path is looked at. Only a transition of the event takes it: after one that waited for none, the event walks again.
2. A walk for the transitions that wait for no event, unless the walk of the last event has looked at them since anything moved.
3. The actions of the active states tick (branches of a parallel in their order), except under a level where a transition has just fired: a state ticks from the tick after the one that entered it.
4. A finished state follows a finish transition (its outcome or named exit, then success / failure, then *any*; within each by priority). When none waits for its result, the level finishes with it and the parent decides; at the root the brain starts again on the next tick (after a failure no step is remembered). When one waits for it but cannot fire (condition, cooldown, limit), the state stays finished and it is tried again.
5. At most 8 transitions a tick, counted for the main path and for each parallel branch (entering a parallel again gives no new ones). A transition there is no room for ends the walk at its level; its event and the rest follow in the next tick.

Worth knowing:

- A **higher** priority is checked first; equal ones in the order they were added.
- A global transition without an event whose condition **still holds while its target is active** keeps the global transitions ranked below it from taking the NPC elsewhere (it would pull it straight back). Not so with `Reenter`, with a condition on a chance or the time in the state, or when its cooldown or limit would not let it fire. A chance in a condition without an event is rolled in every walk, so also once for each event.
- An **interrupt** (global transitions only) puts the path of its level aside; a transition to *Resume* (`BrainBuilder.Back`) restores it. The handler may move on through local and finish transitions and keep the way back. It is given up when the level is left or finishes, when a global transition of that level that does not interrupt fires, or when a plain transition goes to a state that is put aside there. Four interrupts may wait; a fifth does nothing (said once for a brain).
- An **uninterruptible** state holds back, until it has finished, every local and global transition that would leave or suspend it, its own and those of the levels around; `Force()` goes through. In a parallel only the main branch holds back what leaves the parallel. An event held back this way waits, however long, as long as this is what keeps a transition from taking it: until the action has finished or the state is left. Then it walks again and goes like any event (a `keepFor` counts from sending).
- `Remove` or `Restart` asked for during a tick of the instance happens when the tick is over; nothing more is entered, resumed or ticked until then, and after a restart the events not heard yet are still there.
- A condition with a part that cannot be worked out (a quest that is not there, nobody to answer) is **false as a whole**, also under *not*.
- Ids of states are their names and must differ within one brain (give an id to keep a key while renaming). A sub-brain is a C# function that fills a `SubBrain` state; pass it the variables it may write.
- Sizes and speed: a running world allocates nothing per tick; an instance takes about 1 to 4 KB (frames for every state that can be active or suspended, a queue of 16 events). `world.Update` ticks the instances that are due: with every instance Active (the default) that is all of them on every update; see [the scheduler](#the-scheduler).

**Reading the NPCs of a build.** The `.lorebuild` of Loreman holds the NPCs of the project (`npc/npc.bin`; the format is in [Documentation~/BUILD_FORMAT.md](Documentation~/BUILD_FORMAT.md)): what the game has to
implement (actions, queries, events, markers), the programs (the brains of the NPCs, **already expanded**: the sub-brains put in with their arguments worked in, the layers of the bases laid over them, the same
for NPCs that differ only in the values of their parameters) and the NPCs that run them. `NpcBuildReader.Read` turns it into the same `BrainProgram`s `BrainBuilder` makes, through the same checks of the core, so
a program that breaks a rule of it is refused as damaged data (`DialogueFormatException`).

**Sub-brains and variants need nothing else on this side.** The server puts a sub-brain in where it stands (its parameters worked into the states) and lays the layers of the bases and of the NPC over the brain before it writes the program, so a variant (an NPC with states it customizes, disables or adds) is one more program in the file, with the save keys of the base on the states it kept, and the game runs it like any other. An edit of a sub-brain or of a base brain reaches every NPC that has it in the next build. The tests `NpcLayersTests` tick two builds of such a project (`Tests/Fixtures/npc-stage7.lorebuild`, `npc-stage7-edited.lorebuild`) and show the behaviour of each NPC before and after the edit.

```csharp
using (var file = LoreBuildFile.Open(path))                                   // Editor: the .lorebuild is read by the editor tools
{
    NpcBuildData data = NpcBuildReader.Read(file.Read(file.Manifest.npc.catalog));

    // The code behind the declarations: register it for the declared types of the build (their signature says which shape of the action a class was made for)
    var registry = new NpcRegistry()
        .Register(data.FindAction("Sleep"), () => new SleepAction())
        .Register(data.FindQuery("IsNight"), (ctx, args) => NpcValue.Bool(MyGame.IsNight));
    var world = new NpcWorld(registry, new UnityNpcLog());

    NpcDefinition guard = data.FindNpc(guardId);                              // an NPC of Loreman, by its id
    var spawn = guard.NewSpawn();                                             // its id and its values (the gate it guards, ...)
    spawn.Movement = new GuardLegs();
    NpcInstance npc = world.Spawn(guard.Program, spawn);
}
```

The names, descriptions and lines are keys of `texts/{language}/npc.bin` (`StringTableReader`): `NpcDefinition.Name`, `Description`, `SpeakerName` and the lines that actions are given (`Args.Get(0).AsLine`). The keys of
the states, transitions and variables (`BrainState.Key`, `BrainTransition.Key`, `BrainVariable.Key`) are made of the ids of Loreman, so they do not change when something is renamed or a variant customizes a state.

### Importing the NPCs and generating code

**The import.** A sync (a build added or replaced, *Sync*, `LoremanCli.SyncAll`) makes, for each Loreman project with NPCs, in `Assets/Loreman/Generated/Npc/{project}/`:

- `Npc.asset`, an `NpcCatalog`: the declarations, the programs and the NPCs of the build as they are (`npc/npc.bin`), parsed once when the game asks. Addressable `loreman/npc/{project}`, label `loreman.npc`, group *Loreman NPCs* (a setting);
- one Unity Localization **string table** `LoremanNpc_{project}`: the names, descriptions and lines, a string for each language. A language an NPC is not translated into has none, and the game falls back to the language of the project.

They are remade **only when the code of the NPC part of the build changed** (the hash of `npc.bin` and of all the NPC texts); a build without NPCs takes those of an older build away. A build whose NPC data breaks a rule of the core is refused before anything is written.
The Loreman Settings window has the section **NPCs in the project**: the NPCs, how many brain programs and Catalog entries there are, the size of the data, and the table *Catalog — Class — Status* below.

**In the game:**

```csharp
using Loreman.Npc;

var npcs = await LoremanNpcs.GetAsync();                     // the shared NpcDatabase: loads the catalogs and their words once, like LoremanQuests.GetAsync
var registry = new NpcRegistry();
NpcActionRegistry.Register(registry, npcs.DataOf(NpcActionRegistry.ProjectId), UnityNpcLog.Instance);   // the table the generator wrote (below): it binds the build of its own project
var world = new NpcWorld(registry, UnityNpcLog.Instance);

var guard = npcs.Get(guardReference).Spawn(world);           // guardReference: an NpcReference field of a component
Debug.Log(npcs.NameOf(npcs.Get(guardReference)));            // in the language the player has
```

`NpcDatabase` lists `Actions`, `Queries`, `Events`, `Markers`, `Shared`, `Programs` and `Npcs` (of every project; `DataOf(projectId)` is the build of one), finds an NPC by id, `NpcReference` or name (`Get`, `TryGet`, `Find`), and gives `NameOf`, `DescriptionOf`, `SpeakerNameOf` and `TextOf(npc, line)` for the words. An **`NpcReference`** field in a
component is picked from a list with a search box, like a `QuestReference`; it keeps only the id of the NPC in Loreman.

**The code.** After a sync that brought other NPCs (setting *Generate NPC Code*; also *Tools → Loreman → NPC → Generate code*, the button in the Loreman Settings window, and `LoremanCli.GenerateNpcCode` on a build machine) the package writes C# into the *NPC Code Folder* (`Assets/Loreman/Npc`):

```
Generated/   SleepActionBase.g.cs, NpcEvents.g.cs, NpcQueries.g.cs, NpcMemory.g.cs, NpcActionRegistry.g.cs   — written again every time
             codegen.json                         ids → the C# names pinned to them (commit it)
Actions/     SleepAction.cs                       made once, with a TODO, and never touched again
Queries/     IsNightQuery.cs                      the same for a query
```

```csharp
// Generated/SleepActionBase.g.cs
[LoremanAction("0197…", signature: 0x4428F7D130877099L)]
public abstract class SleepActionBase : NpcAction
{
    protected float Hours => Args.Float(0);                                  // the parameter "hours", typed
    protected enum Outcomes { Woke = 0 }                                     // named results: return Succeed(ctx, Outcomes.Woke);
}

// Actions/SleepAction.cs — yours
public sealed class SleepAction : SleepActionBase
{
    public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Failure; // TODO
}
```

- **Properties** are made from the declared types: `bool`, `int` (Int and Enum: the number of the option), `float` (Float and Duration), `string`, `TextKey` (a line), `NpcMarkerId`, `Guid` (NPC, item, quest, chain, dialogue, speaker), `object` (an object of the game), `NpcPosition`.
- **Events** are structs: `world.Send(npc, new AlarmEvent(loud: true))`. **Queries** are classes with a typed `Answer(ctx, out T result)`; their arguments are properties too. **`NpcMemory`** has typed keys: `NpcMemory.Markers.Gate`, `NpcMemory.Vars.Alert`, `NpcMemory.Params.Gate`, `NpcMemory.Shared.Weather`, read and written with `npc.Get(key)`, `npc.Set(key, value)`, `world.Get(key)`.
- **Built-in actions and events** (`Wait`, `MoveTo`, `SetMemory`, `SendEvent`, the quest and item actions, `QuestChanged`, `DialogueEnded`) need no class.
- `NpcActionRegistry` is a table, **no reflection** at run time (safe for IL2CPP stripping), and says which project it is for (`ProjectId`): `Register(registry, npcs.DataOf(NpcActionRegistry.ProjectId))` binds that project's declarations only. A class of yours needs a constructor without arguments. Only C# 9.
- The names in the build must be names in C# (the server only takes those); anything else (a damaged build) makes the generator refuse with an error and write nothing. A name pinned in `codegen.json` that is no name, or is used twice, is made again from the name in Loreman, with a warning.
- **Where the code lives** is decided by what is on the disk: the folder (the root one, or one directly below it) whose `codegen.json` has the id of the project. A project that has no code yet takes the root folder when nobody has put code there, else a folder of its own named after it (and its own namespace below the one of the settings); adding a second project never moves the first, and a renamed project finds its folder again by its id.

**What a change in Loreman does to the code:**

| in Loreman | the code |
|---|---|
| a rename of an action, parameter or outcome | the C# names **stay** (so your code keeps compiling). *Apply renames* (menu, window, `ApplyNpcRenames`) makes them follow; your classes that stand on the old names then stop compiling, which says what to rename |
| a parameter added | a new property; your code keeps compiling |
| a parameter removed | the property goes; the line of yours that used it does not compile, which is the signal |
| a type changed | the type of the property changes |
| an action deleted | the base class stays, marked `[Obsolete]`, **while your class stands on it** (and is not in the table); *Clean up* removes it, and your class too if you never changed it |

A class of yours (`Actions/`, `Queries/`) is **never written again** once it exists, and a class that is somewhere else in the project is not made again. *Tools → Loreman → NPC → Generate code* shows nothing but the Console line; *Apply renames*, *Rebind ids* and *Clean up* ask first.

**A class is missing or out of date.** The game does not crash. When the table is bound (`NpcActionRegistry.Register`, or `npcs.Bind(...)`) a declaration with no class, or with a class made for another shape of it (the signature differs: you synced a newer build and did not generate), is told **once** with an error in the Console; the states that use it fail
and the NPC goes on, a condition that asks a query without a class is false. The table in the Loreman Settings window shows each Catalog entry, its class and the status (*ready*, *no class*, *out of date*, *found by name*, *class could not be made*, *class not in Catalog*) and the report is `NpcBindReport`.

**A copy of a Loreman project** gets new ids for everything, so the ids in your code no longer match. What is not found by id is looked for by its **name and shape** (the types of the parameters, the number of outcomes; exactly one must fit), with a warning, and works. A sync does **not** write over the code of another project (it cannot tell a copy from a second project): it says so in the Console, the window shows a note, and `SyncAll` exits with 1. *Rebind ids* (menu, window, `RebindNpcIds`) takes that code over to the new ids and keeps its C# names and your classes (a class that an earlier run made on its own for the new ids, and nobody wrote in, is dropped for it); *Generate code* by hand asks whether it is a copy, or makes a folder of its own for another project.

A mistake in a setting of the NPCs (the group, the folder, the namespace; a namespace part may not be a keyword) stops only the NPC part of a sync: dialogues, items and quests are synced, the Console says what is wrong, and `SyncAll` exits with 1.

On a build machine: `-executeMethod Loreman.Dialogues.Editor.LoremanCli.GenerateNpcCode` (also `ApplyNpcRenames`, `RebindNpcIds`, `CleanUpNpcCode`); it exits with 1 when it cannot.

### NPCs in a scene

An NPC of Loreman is an object with an **`NPC Brain`**. The steps, from a build with NPCs (the sample **NPC From Loreman** has all of them done):

1. Sync the build (the NPCs are imported) and generate the code (*Tools → Loreman → NPC → Generate code*), fill in the classes in `Actions/` and `Queries/`.
2. Once, before the first NPC starts, tell the world where the classes are:
   ```csharp
   [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
   private static void Boot() => NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries);   // the table the generator wrote
   ```
3. *GameObject → Loreman → NPC* (an object with `NPC Brain` and `Transform Movement`). Pick the NPC. The inspector lists the **markers** its brain needs: give each an object on this NPC (*Markers*), or put an **`NPC Marker`** on an object of the scene (*GameObject → Loreman → NPC Marker*) and pick the marker: every NPC that is sent to it goes to the nearest.
4. Play. The NPC is spawned when the object is enabled and taken out when it is disabled or destroyed. *Tools → Loreman → NPC → Check Scene* lists what is wrong: an NPC that is missing, a marker with no object, an action with no class, two NPCs with one instance id.

| Component | What it does |
|---|---|
| `NpcBrain` | The NPC (`NpcReference` with a search box), its **instance id** (made by the editor, kept in the scene so that a saved game finds the NPC again; a copy of the object gets a new one), the **update rate** at start, **custom parameters** (*Customize*: a value for a parameter of the brain instead of the one in Loreman; untick to *Revert*), **marker bindings**, the events `OnSpawned` and `OnStateEntered(path)`. `Send("Alarm")` (works from a UnityEvent), `Send(NpcEvent)`, `Send(new AlarmEvent(true))`; `Instance`, `World`, `Definition`, `Spawned`, `Despawned`, `Restored` (it was given a saved state), `LastRestore`, `KeepStateWhenDisabled`, `Attach`, `Detach` for code. It has no `Update` |
| `NpcMarker` | An object that is a marker of Loreman for every NPC (`NpcMarkerReference`: a list of the markers of the project) |
| `TransformMovement` | The simplest body (`IMovement`): slides the transform to a marker, an object or a point; switches its `Update` off when it has arrived. For a NavMeshAgent or an animator write another `IMovement`; the brain finds the first one on its object or below it (or give one with `brain.Movement = ...`) |
| `NpcQuestAdapter` | Passes every change of a quest (`QuestSystemComponent` of the scene, or the shared system) to the NPCs as the built-in event `QuestChanged` (`quest`, `state`) |
| `NpcDialogueAdapter` | Passes `DialoguePlayer.Ended` as the built-in event `DialogueEnded` (`dialogue`, `completed`) |
| `NpcWorldRunner` | Made by itself: gives the worlds the time once a frame (the time of the game, so a pause stops the NPCs; *Unscaled Time* changes that). Nothing to put in a scene |

`NpcWorlds` is the world of the game: `await NpcWorlds.GetAsync()` makes it on the first ask (it loads `LoremanNpcs`), `NpcWorlds.Default` is the world, `NpcWorlds.Created += world => ...` is the place to set its schedule or inventory, `UseQuestsAsync(quests)` gives it the quests, `Use` / `Add` / `CreateWorld(database)` are for a world of your own, `Tick(now)` for a game that has no runner. Entering Play Mode without a domain reload and closing the application are handled.

**Events and who hears them.** `world.Send(instance, event)` and `brain.Send(...)` go to one NPC; `world.Broadcast(event, filter)` to those the filter lets through. Which NPCs hear a shout is the game's decision: `NpcHearing.Within(point, radius)` is the usual filter (an NPC whose position is not known hears it only if you say so). The adapters send the events the package knows by itself and may be limited to a radius.

**Without a GameObject.** An instance needs none: `npcs.Get(reference).Spawn(world)` puts an NPC in the world, and a far one lives only in the core. What `MoveTo` means for an NPC with no body is up to its `IMovement`: `NpcBodylessMovement` walks it by distance and speed (or teleports it) and tells where it is, so that it can be found again when it is near; you give it where the markers are (`NpcTargetResolver`). A body (`INpcLocated`) or a movement tells a policy or a filter the position.

#### The scheduler

Every instance has an **update rate** (`NpcTickClass` in code); `world.Schedule` sets the intervals and the budget.

| Class | Ticked | For |
|---|---|---|
| `Active` | every update (`ActiveInterval`) | near the player, in a fight, in a dialogue |
| `Near` | 5 times a second (`NearInterval` 0.2) | seen, but not important |
| `Far` | once in 2 seconds (`FarInterval` 2) | far away |
| `Asleep` | not at all | woken by an **event** sent to it, by a **timer**, or by a change of its class |

- A class is given by `instance.TickClass = ...`, by `NpcBrain` (*Update Rate*: *From NPC* is the one Loreman names, Active when it names none), or by a **policy** of the game: `world.Schedule.LodPolicy = NpcLods.Around(() => player)` (`NpcDistanceLod`: Active within 15, Near within 40, Far farther, with a *hysteresis* of 2 so that an NPC on a border does not flap; set `ActiveRadius`, `NearRadius`, `FarRadius` and `Hysteresis`; a far radius makes the farthest sleep). Your own policy is an `INpcLodPolicy` (`Classify(instance, current)`); it is asked about a few instances in each update, all of them within `LodInterval` (0.5 s).
- The instances of a class are **spread over its interval**: forty Near NPCs made in one frame do not tick together.
- An instance that is **Asleep** is not ticked. A timer wakes it: the end of a `Wait`, a condition on the time in the state, the cooldown of a transition that waits, a movement that tells how long it will take (`INpcMovementEstimate`, `NpcBodylessMovement`); your own action says it with `SecondsToWake`. What is not timed (a quest, a query, a chance) is not looked at while it sleeps: tell it with an event. A kept event (`keepFor`) that nothing took is removed in a tick at its expiry, as for an Active NPC, and a walk that spent the 8 transitions of a tick goes on in the next one. The time it did not run reaches the action as one longer `dt`.
- `Schedule.BudgetMilliseconds` (0: no limit) stops an update when its time is spent: those that did not get their turn go **first** in the next one and get the whole time as `dt` (`world.LastTicked`, `world.LastDeferred`). At least one instance is ticked in every update.
- A tick, with all of it (every class, a policy, a budget, sleepers), allocates nothing.

An NPC whose body moves by itself (`TransformMovement` moves every frame) but is ticked rarely notices that it has arrived only at its next tick: give such NPCs a class that fits (Far is for NPCs whose body is off the screen). **A body that moves by itself must estimate its arrival for the NPCs that sleep** (`INpcMovementEstimate.SecondsLeft`): `TransformMovement` does, except while it follows an object that moves; without it nothing wakes an Asleep NPC to see that the body has arrived.

### Saving NPCs

The state of the NPCs is a plain serializable class, `NpcWorldSave` (like `QuestSave`), made by `world.Save()` and given back by `world.Load(save)`; `NpcWorlds` has the same for the default world. Where the text is kept is up to the game:

```csharp
// saving: the NPCs of the default world, as JSON (JsonUtility)
File.WriteAllText(path, NpcWorlds.SaveToJson());                         // or PlayerPrefs.SetString("npcs", ...); or world.Save().ToJson()

// loading, in the newer build of the game, at any time: before the scene is loaded or after, once the world exists
await NpcWorlds.GetAsync();                                              // the default world (or give your own: NpcWorlds.LoadFromJson(text, world))
NpcRestoreReport report = NpcWorlds.LoadFromJson(File.ReadAllText(path), database: await LoremanNpcs.GetAsync());
if (report.HasResets) Debug.Log(report.Summary());                       // what did not fit this build, and why
```

A save holds, **for each NPC** (`NpcInstanceSave`): its instance id (`NpcBrain` instance id; `NpcInstance.Id`), the id of the NPC in Loreman, the active states as a list of frames (state **keys**, from the leaf up to the brain, the branches of a parallel, and the states each interrupt put aside), how long each state has been active, what the actions wrote (`NpcAction.Save`), the memory (local and NPC variables, with their types), the counters of fires, the cooldowns that are still running, the steps that groups remember, the interrupts that wait for their *Resume* (up to 4), the events that wait in the queue (with how long they have been there, so the rest of `keepFor` is known), the state of the random generator, the update rate and when the next tick was due. **Shared** memory is kept for the world. All time in it is **relative** (how long ago, how long still), so a world with another clock can load it. Parameters are not saved: they come from the build and from the scene, so a changed default reaches a loaded NPC. The format has a version number (`NpcWorldSave.CurrentVersion`).

**Who gets a record.** `world.Load` gives each record to the instance that has the same id and the same NPC. A record for an NPC that is **not in the world** is not thrown away: it is kept, told in the report (`Orphaned`, or `NpcRemoved` when you give the `database` and the build does not have the NPC any more), written again by the next `world.Save()` (also a record that was kept because the id is another NPC now), and given to the NPC **when it is spawned** (an `NpcBrain` with that instance id does, when its object starts: `brain.Restored`, `brain.LastRestore`; `world.Restored` is raised for an NPC that lives when a load gives it its record, too). **A load replaces** what an earlier load kept (the records and the shared values that waited): load slot B after slot A and the NPCs of A are not in the world. Calling `NpcWorlds.Load` before a default world exists gives a report (`NoWorld`) and loads nothing: `await NpcWorlds.GetAsync()` first. So a far NPC that has no `GameObject`, or a scene that loads later, loses nothing. `world.DropPending(id)` forgets a record for good. The id of an instance must be the same in the next run: `NpcBrain` keeps it in the scene; for NPCs you spawn in code give `NpcSpawn.Id`.

**A new build.** The keys of states, transitions and variables are made of ids in Loreman, so an edit that keeps an id keeps the save working (also when an NPC customizes a state or reverts it: the key is the same). What the build changed is told by the report, one entry for each, with a reason (`NpcRestoreReason`) and a message; the world logs it in a few lines:

| In the new build | When loading |
|---|---|
| the NPC is gone | the record is returned as an orphan and written again by the next save |
| a variable is new / gone / has another type | it starts with its default / its value is dropped / `Int`, `Float` and `Duration` are converted, any other change gives the default |
| the active leaf is there (also when it was moved inside the brain) | the ancestors are the ones of the **new** graph; the action gets `OnEnter` with `ctx.IsRestore` and then `Load` |
| the leaf is gone, or disabled for a variant | the nearest state of the saved path that is left, from its start; none: the brain starts from its start |
| the state was customized or reverted (same key) | the path is restored; if its action is another one, the data is not given and the action starts again (as for a new entry) |
| the signature of the action changed | the same: no data, the action starts again |
| a transition was removed | its counter and cooldown are dropped |
| an interrupt cannot be put back | it is dropped, and all that were pushed after it |

**The actions.** `NpcAction.Save(writer)` writes what the action needs to go on (a counter, a target; up to 16 KB; `writer.Write(NpcValue)` takes a number, a text, an id, a position; an object of the game goes through the `INpcEntityResolver`), and `NpcAction.Load(reader)` reads it in the same order (`reader.TryRead`, `TryReadInt`, `TryReadFloat`, `TryReadText`, `TryReadBool`). When a saved state is given back, **`OnEnter` is called with `ctx.IsRestore == true`** (set the action up as it is when it runs; do not start what only a new entry does), and then `Load`. Real numbers keep the precision of the memory (a `Float` that was added to is a double; write one with `NpcValue.Float(double)`, read it with `TryReadDouble`; a save of floats from before is read too). `Wait` saves its elapsed time; `MoveTo` is asked for again. In a save an action's data is binary inside the text (base 64). `StateEntered` is not raised for a restored state. `OnSuspend` is called for what an interrupt had put aside.

**Objects of the game** (`NpcValueType.Entity`: the target an NPC follows, the player) are saved as ids by your `INpcEntityResolver` (`world.EntityResolver`, or the argument of `Save` / `Load`): `TryGetId(object, out id)` and `Resolve(id)`. Without one they are restored **empty**, and the report says so (`EntityUnresolved`).

**A damaged file never throws.** `NpcSaveJson.FromJson` gives `null` for text that is no save (or longer than `NpcSaveLimits.JsonChars`); a save of a version this package does not know, negative counts, NaN, huge lists (cut to `NpcSaveLimits`), two records with one id, states that do not fit together: each gives a report and nothing worse, and nothing is allocated for what the limits do not allow. A ticking world allocates nothing after a load either.

What is not saved: the movements of the bodies (an NPC that was walking asks its `IMovement` again) and the objects of the scene. An NPC that was taken out of the world loses its state, unless its `NpcBrain` has **Keep State When Disabled** (`brain.KeepStateWhenDisabled`, off by default): disabling or destroying the object then keeps the state as a record that waits in the world (`world.Park(instance)` does it for an instance you remove yourself), a save writes it and spawning the NPC again gives it back, which is what a streamed scene or a pool wants. It is not kept while the application quits or the world ticks. `Save` and `Load` throw when they are called from an action (the world is being ticked, saved or loaded: an action's `OnEnter(Restore)`, `Load`, `Save` and `OnExit` too); a record is given to an NPC that is spawned from an action all the same.

### NPC Monitor: the state machine of an NPC as it runs

Open *Tools → Loreman → NPC Monitor* (or **NPC Monitor…** in the Loreman Settings window, or **Open in NPC Monitor** at the bottom of the inspector of an `NPC Brain`) and dock it where you like. It is a window of the editor; nothing of it is in a build of the game (the registry of worlds is `#if UNITY_EDITOR`; the recording in the core costs a test of a null field while it is off).

**Before Play Mode** it lists the `NPC Brain`s (and `NPC Marker`s) of the open scenes that have something wrong, the worst first: no NPC picked, an NPC that is not in the project, a marker with no object, an action with no class, two NPCs with one instance id (the check of *Tools → Loreman → NPC → Check Scene*, `NpcSceneValidator`). Click a row to select and ping the object; *Show all NPC Brains* lists the healthy ones too.

**In Play Mode** the window answers four questions about one NPC.

On the left are the NPCs of the world: a search box (name, id, profile), a **Filters** button (profile, update rate, a word of the state the NPC is in) and, per NPC, the state it is in, its update rate and a mark when something is worth a look (*interrupted*, *held*, *failed*, *looping?*). **Selecting an object that has an `NPC Brain`** selects its NPC here (**Follow selection**); **Select in scene** does the reverse. A world with one NPC needs no click.

**1. What is it doing right now?** The banner at the top, two lines: the state (*Patrol › Rest*), what runs in it and for how long; below, what an interrupt put aside, what led there and anything that stops it (paused, held by a tool, asleep, reasons not recorded yet). Point at the second line for the sentences.

**2. Why does it not go where I expect?** The **Info** panel.

- Facts only; **point at a row or a heading** for the whole sentence, the parts of the condition and the flags of the arrow.
- With nothing picked (*Next*) it lists the arrows of the active states in the order the engine checks them, one row each: a badge, the target and what the badge does not say: *waits Alarm*, *hour >= 22 (now 14)* (of a longer condition only the parts that say no), *3.0 s left*, *Rest can't be interrupted*, *end: success*.
- **Click any state** in the graph (or pick it under *Ask about*) and Info is about that state only: its name, what it is (*Action · Probe*, *Group*, *Sub-brain*), *Now · 1.0 s* while the NPC is there, and small **Go there**, **Breakpoint** and **×** buttons. When the NPC is not there, **one line** says the main reason (*Walk → Rest: go == true (now false)*, *Work is put aside; returns on Resume*, *Needs Sleep first*); point at it for the rest.
- Under it **In (N)** and **Out (M)**: the state's own arrows, one row each: *← Walk · end: success*, *← Any time · on Alarm*, *→ Resume · end*, *→ exit Found*. A badge is there only when the arrow is looked at now. **Click** a row to light its arrow in the graph; **›** (or a double click) picks the state at the other end, so you can walk the graph (the NPC is not moved). For an exit, Out says what goes on once it has ended its level.
- What the state **inherits** from the states around it (their *Any time* arrows, the arrows of the groups it is in, those into a group that begins here) is one folded line, **Also: N inherited**; open it to see them.
- **Click an arrow** to have that one explained.

**3. What happened just before?** The **Recent** strip under the graph (newest first; click one to light up its arrow); the **History** tab has the last 64, the **Events** tab the events that wait (age, `keepFor`, payload) and what became of the last ones.

**4. How do I poke it?** Under the banner, for this NPC: **Send event** (a box for each field; an empty one takes the default), **Go to state** (what it was doing is left, the states around the target are entered on the way, the interrupts of that level are given up), **Set a value** (the **Memory** tab, grouped by whose it is; type and press Enter; parameters and objects of the game are read only; bold means not the default) and **Breakpoint** (on a state, for any NPC or *only this NPC*: the world pauses where it is entered, the window comes to the front, selects that NPC and pings its object). In the toolbar, for the whole world: **Pause** / **Resume**, **Step** and **Record all**.

**Names, not ids.** Quests, quest chains, items, dialogues, speakers, markers, NPCs and lines are shown by their names (in the language of the project, from the catalogs the importer made) in the conditions of the *Info* panel and of the arrows, on the actions of the states (*StartChain “The lost ring”*), in the payload of waiting events and in the memory. Where no catalog has the id, or two catalogs name it differently, you see the first characters of the id; the tooltip of a memory row, an event or a state has the whole one. To change a value in the memory, click its box: it shows the id, which is what you type.

**The graph** is the brain **laid out as you drew it in Loreman**.

- A block is a state; a group, a parallel and a sub-brain are **frames** around their own graphs; a dot with an arrow marks where a level starts; *Any time* holds the arrows checked whatever the state; *Resume* is where the end of an interrupt goes.
- **Every arrow can be followed:** each has its own point on the block it leaves and the one it reaches, and runs in a lane of its own with straight runs; a small **hop** is where one goes over another. States may stand a little farther apart than in Loreman, to make room (rows, columns and order are kept).
- **Which way an arrow goes is seen at a glance:** a **dot** where it leaves, a big **head** where it arrives (it always comes straight into the side of the block, and keeps its size on screen when you zoom out), and small **›** along a long line, pointing the way. The arrows of what you point at (and, for a moment, of what you pick) have their › moving towards the head. A finish arrow says **end** (*end: success*, *end: Found*, *end* for however it ends), as in Loreman.
- **Its words are on it.** **×3** is three transitions from one state to another, drawn as one (the way back is its own arrow). A **letter** stands where there is no room for the words.
- **Point at a state or an arrow** (or click it) to light up its arrows and dim the rest. While a state is picked, the arrows **into** it are teal and those **out** of it violet (inherited ones fainter), as in the *In* and *Out* of the panel. With nothing picked, **All connections** (closed until you open it) lists every arrow as *From → To · if …*.
- Where the line of an *Any time* or a *Resume* arrow would be long, a **chip** stands at the state instead (*Any time: Alarm* going in, *end → Resume* going out); point at the chip or click it to see the line.
- The block the NPC is in is marked **NOW** (every branch of a parallel); what an interrupt put aside is amber and marked **PUT ASIDE**; a red dot is a breakpoint; a white ring what you picked.
- An arrow has the colour of what it answered last: green taken, light grey waiting for an event, orange condition false, red blocked, blue ready or holding, dim not checked. One just taken flashes. **Hover** any arrow for the reason.
- **Focus** (on by default) dims what cannot happen now and writes the words of those arrows only that can. The farther you zoom out, the less is written; far out a tag still says where the NPC is.
- **Drag** moves, the **wheel** zooms, **Current** shows what the NPC does and where it can go, **Whole brain** everything, **Follow** keeps the NPC in view. **Right click** a state for a menu. **?** explains the colours.
- Keys: **Space** pause, **S** step, **F** current, **A** whole brain, **Esc** back.
- The places come from the build (`npc/layout.bin`; the importer keeps them for the editor only). Build the project in Loreman again to get them; a brain written in code, or an older build, is arranged in columns from its start.

**Small windows:** the panel moves under the graph when the window is narrow and tall, and becomes tabs beside *Graph* when it is small. **Hide graph** gives the panel all the room.

**The monitor never works a condition out again.** The old debugger of BehaviourMachine called every condition a second time, and a condition may roll a chance, ask a query or touch an inventory. Here a selected NPC *records* what it answers while it runs (`NpcInstance.Observe`, turned on when you select it and off when you select another; **Record all** is `NpcWorld.Debug` for every NPC) and the window shows the record: what a transition answered, what each leaf of its condition was, what the NPC did. The answers appear after the NPC's next tick; an NPC that is Asleep or Far ticks rarely, so wait for it or send it an event. Recording a tick allocates nothing (it is tested), and an NPC that nobody looks at pays one test of a null field.

**In your own tools and tests** (`Loreman.Npc`, no Unity inside):

```csharp
var snap = NpcInspector.Snapshot(npc);                       // plain data: path, transitions with verdicts, interrupts, events, memory, history
foreach (var t in snap.Transitions) Debug.Log(t.ToName + ": " + t.Verdict + " - " + t.Reason);
npc.Observe = true;                                          // record this NPC (world.Debug = true: all of them); off by default
NpcInspector.TrySetVariable(npc, npc.Program.FindVariable("hp"), "40", out var why);   // by type, or refused and said why; also an NpcValue overload
world.Send(npc, "Alarm", new Dictionary<string, NpcValue> { { "loudness", NpcValue.Int(3) } });   // an event by name
NpcInspector.TryEnterState(npc, stateKey, out var error);    // BrainState.Key; not while the world ticks
world.Paused = true; world.StepOnce(); world.StepSeconds = 0.02;   // the clock stands still; a step moves it by a frame or by StepSeconds
world.AddBreakpoint(stateKey);                               // or (stateKey, onlyThisInstance); world.BreakpointHit += (npc, state) => ...
```

A paused world's clock stands still: the time that passes while it is paused is not the world's, so nothing jumps when it goes on (a `Wait` does not end because you were looking). `npc.Paused = true` holds one instance only (the world's time goes on for it, so it sees the time that passed as one longer tick). A breakpoint stops the world in the middle of its update: the NPCs that were due and did not get their turn tick when it goes on. `NpcWorlds` lists the worlds it makes or is given for the window (`NpcWorldRegistry`, weak references); a world you make and tick yourself is listed with `NpcWorlds.Watch(world)` (it does nothing in a player build; `NpcWorlds.Add` and `Use` would have the runner tick it as well, twice).

Not recorded, on purpose: the values behind a leaf for the NPCs that nobody observed (there are none), and what an action does inside (`OnTick` is yours).

## Timeline

With the **Timeline** package (`com.unity.timeline` 1.6 or newer, optional: nothing here is compiled without it) a dialogue can be a clip.

1. Add a **Loreman/Dialogue Track** to the timeline and drag the object with a `DialoguePlayer` onto the track.
2. Right click the track → **Add Dialogue Clip**, put it where the dialogue starts, and pick the dialogue in the inspector (the same searchable list; the clip shows its name).
3. Play. When the clip starts, the player plays the dialogue and **the timeline waits there until the dialogue is over**; then it goes on. Show the dialogue however you like by listening to the player (`Presented`, `Finished`), as with any other `DialoguePlayer`.

| Clip setting | |
|---|---|
| Ending: *Wait For Dialogue* | the timeline stops where the clip starts until the dialogue is over; the length of the clip does not matter |
| Ending: *Stop At End Of Clip* | the timeline does not wait; the dialogue is stopped when the clip ends (if it is not over by then) |
| Auto Advance: *Manual* | the player presses Next (`player.Advance()`) |
| Auto Advance: *After Seconds* | each line goes on by itself after *Seconds* |
| Auto Advance: *After Voice Over* | each line goes on when its voice-over is said, plus *Seconds*; a line without a voice stays *Seconds* |

**Clip length.** A dialogue that goes on by itself (*After Seconds* / *After Voice Over*) has a length, so the clip is **made that long** when you pick the dialogue or change the pace (and the **Fit Clip To Dialogue** button in the clip's inspector does it again after you stretched it by hand). The inspector says how long the dialogue takes: every line counts its *Seconds* (*After Voice Over*: its recording plus *Seconds*; with several languages, the longest recording of each line), a choice counts only its longest answer (the time the player thinks is not counted), and the clip is half a second longer than that, because loading a recording is not counted. With *Stop At End Of Clip* this makes the dialogue and the timeline end together while the other tracks keep moving. A dialogue the player goes through with Next has no known length: the clip keeps the length you gave it.

A choice always waits for the player. Leaving the clip or stopping the timeline stops the dialogue and lets the timeline go; a dialogue that cannot be played does not freeze it. Nothing happens while the timeline is only previewed in the editor, only in Play Mode. The same auto-advance is available without Timeline: `player.SetAutoAdvance(DialogueAutoAdvance.AfterVoiceOver, 0.5f)`.

## Size

A `.lorebuild` is a transport file: the voice-overs go into it as they were uploaded to Loreman (an mp3 is already compressed, so zipping does not help), so a project with a few long recordings gives a big file. **The game is smaller:** when the importer imports a recording it sets Unity's audio import settings for speech (*Tools → Loreman → Settings*, section *Settings → Dialogues & voice-overs*; applied once per recording, and a change you make to a clip's own import settings afterwards is kept):

| | Unity's defaults | Loreman (default settings) |
|---|---|---|
| Format | Vorbis, quality 100% | Vorbis, quality 50% |
| Channels | as recorded (stereo) | mono |
| Load type | *Decompress On Load*: the whole clip is unpacked into RAM | *Streaming* above 500 KB, else *Compressed In Memory* |
| Two real test recordings (4 and 5 minutes) | 8.2 MB in the build, ~75 MB of RAM when played | **3.0 MB** in the build, almost no RAM |

Only the dialogues the game plays are loaded, and a clip is loaded when its line is about to be said.

## Samples

*Package Manager → Loreman → Samples → Import.* Each sample is **self-contained**: it brings a scene you open and play at once, its script, and a small demo build (`CityGate.lorebuild`, English and Russian, a few voice-overs) that is synced when it is imported.

- **Basic Dialogue** — start, advance, choose, play the voice-over, switch the language while it runs, using the package API directly.
- **Preload and Resume** — preload a dialogue, save the place in it and resume, read the designer's note of a line.
- **Canvas Dialogue UI (uGUI)** — a custom dialogue screen on a Canvas (needs `com.unity.ugui`): typed-out lines, answer buttons, language buttons.
- **UI Toolkit Dialogue UI** — the same screen in UI Toolkit: structure in UXML, look in USS.
- **Inventory** (needs `com.unity.ugui`) — a ready inventory screen with the items of the demo build: slots with pictures, details, moving, adding, sorting, saving, language.
- **Quests** — a walker goes through a town and moves two quest chains on through zones, with an interaction, a timer, a quest log and saving; it needs no input and no UI package. It brings a demo build of its own, `QuestTown.lorebuild`.
- **NPC Basics** — the smallest NPC brain: a cube patrols between two points, rests, and reacts to an *Alarm* event by running to a spot, then *Resume* (the core only: `BrainBuilder`, `NpcWorld`, a minimal `IMovement`). It needs no build; its tests are inside the sample.
- **NPC From Loreman** — NPCs made in Loreman, in a scene: `NPC Brain`, `NPC Marker` and `Transform Movement` components, a guard that patrols, is interrupted by an alarm and a talk and goes back, and sleeps at night. It brings a demo build of its own, `NpcGuard.lorebuild`, and the classes of the game written by hand.
- **NPC Talk** — a villager patrols; the player walks up and presses *Talk*: the patrol is put aside (an interrupt that ends in *Resume*), a real dialogue of the sample's build is played, `NpcDialogueAdapter` tells the brain that it is over, the villager gives a quest (`NpcQuestAdapter` tells him when it is done) and goes back to exactly where he was. The brain is written in code; it brings a demo build of its own, `NpcTalk.lorebuild`, and its tests are inside the sample.
- **NPC Crowd** — a thousand NPCs with no GameObjects, ticked by the scheduler (the distance policy, a budget), with the counters of the scheduler on the screen and **Save** / **Load** of the whole crowd; the numbers measured for 500 and 1000 NPCs are in its README. It needs no build; its tests are inside the sample.
- **Timeline Dialogue** (needs `com.unity.timeline`) — a dialogue clip on a timeline: the hero walks up, the timeline waits while the guard talks, then the gate opens.

The two UI samples show the usual way to make a screen: a `DialoguePlayer` on a GameObject plays the dialogue, and the screen only listens to its events.

**Render pipeline:** the samples are made for **URP**. The ones with 3D objects (Quests, Timeline Dialogue and the four NPC samples) bring URP *Lit* materials in their `Materials` folder. In a Built-in or HDRP project their scenes are magenta until you press Play: then each sample's `SampleMaterials` puts materials of your pipeline in their place, in the same colours. The package itself does not depend on URP.

Each has a README next to its script. The first two, the Quests and the Timeline sample draw with `OnGUI` so that they need no UI package. The scenes are tested by playing them in Play Mode in a project that has nothing but the package.

## How it is built

| Assembly | Knows | Holds |
|---|---|---|
| `Loreman.Dialogues.Core` | no Unity at all | the binary readers, the graph model, `DialogueSession` (the state machine), `LoremanNames`; the NPC core (`Loreman.Npc`: `BrainBuilder`, `NpcBuildReader`, `BrainProgram`, `NpcWorld`, `NpcInstance`, and what the NPC Monitor reads: `NpcInspector`, `NpcSnapshot`) |
| `Loreman.Dialogues.Runtime` | Unity, Addressables, Localization | `DialogueLibrary` (loads every catalog; loading, reference counting), `IAssetLoader`/`IDialogueTextSource`/`IDialogueAudioSource` and their Addressables/Localization implementations, `DialogueConversation`, `DialogueService`, `DialogueReference` |
| `Loreman.Dialogues.Runtime` — items | Unity, Addressables, Localization | `ItemCatalog`, `ItemDatabase` / `ItemDefinition` / `LoremanItems`, `ItemReference`, `InventoryComponent`; the engine-free part (`ItemsReader`, `Inventory`) is in `Loreman.Dialogues.Core` |
| `Loreman.Dialogues.Runtime` — NPCs | Unity, Addressables, Localization | `NpcCatalog`, `NpcDatabase` / `LoremanNpcs`, `NpcReference`, `NpcWorlds` and `NpcWorldRunner`, `NpcBrain`, `NpcMarker`, `TransformMovement`, `NpcQuestAdapter` / `NpcDialogueAdapter`, `NpcLods`, `NpcWorldRegistry` (the editor's list of worlds); the engine-free part (the whole of `Loreman.Npc`, the scheduler included) is in `Loreman.Dialogues.Core` |
| `Loreman.Dialogues.Runtime` — quests | Unity, Addressables, Localization | `QuestCatalog`, `QuestDatabase` / `QuestSystem` / `LoremanQuests`, `QuestReference`, `QuestSystemComponent`, the triggers; the engine-free part (`QuestsReader`, `QuestJournal`) is in `Loreman.Dialogues.Core`. The zone triggers are compiled where the built-in physics modules are on |
| `Loreman.Dialogues.Timeline` | Unity, Timeline (only where `com.unity.timeline` ≥ 1.6 is installed) | `DialogueTrack`, `DialogueClip`, and `DialogueClipController` (the rules of a clip, tested with fakes) |
| `Loreman.Dialogues.Editor` | the editor | `.lorebuild` reader, `SyncPlan`, `BuildSynchronizer` (the rules), `UnitySyncTarget` (the writes, scoped to one project), voice-over import settings, importer, auto-sync, `LoremanCli`, the Loreman Settings window (`SettingsValidator`, `LanguageRows`, `BuildListing` decide; `LoremanWindow` draws), the Quest Monitor (`QuestMonitorModel` decides about the running game; `QuestSceneScanner`, `QuestCatalogIndex` and `QuestSceneModel` about the open scenes; `QuestMonitorWindow` and `QuestSceneView` draw), the NPC Monitor (`BrainMonitorModel` decides about the running NPCs, `BrainGraphModel` where the blocks and arrows of the graph go and what they show, `BrainStateLinks` what leads into and out of a state, `BrainGraphRouter` the ways around the blocks, `BrainNames` the names of what an id refers to, `NpcLayoutData` reads the places of a build, `BrainMonitorSceneModel` about the brains of the open scenes, `BrainMonitorLook` has the colours and words; `BrainMonitorWindow` and `BrainGraphView` draw) |

Everything the game touches in the outside world goes through a small interface (`IAssetLoader`, `IDialogueTextSource`, `IDialogueAudioSource`, `ISyncTarget`), so each part is tested with
a fake. The file format is described in [Documentation~/BUILD_FORMAT.md](Documentation~/BUILD_FORMAT.md). Tests: *Window → General → Test Runner → EditMode*
(they read the builds in `Tests/Fixtures`, `sample.lorebuild`, `demo.lorebuild`, `npc.lorebuild` and the `npc-stage7*.lorebuild` files among them made by Loreman's own tests, which keep the same bytes there: `LOREMAN_UNITY_FIXTURES` names this folder for them). The scripts that make and check the sample scenes are in `Tools~/SampleScenes`.

## Limits of the first version

- A voice-over has no fallback to another language: a line without a recording in the current language is silent (`LoadAudioAsync` gives `null`).
- Recordings go into the `.lorebuild` as they were uploaded, so a project with a lot of audio gives a big file (each recording is at most 10 MB in Loreman). Loreman streams it while building; the importer reads one recording at a time too.
- All string tables of a locale sit in the group Localization makes for it; if you want every dialogue's words in a bundle of its own, set that group's *Bundle Mode* to *Pack Separately*.

## About

Loreman (`com.loreman.unity`) is made by **Ousiron**. The Loreman app that makes the `.lorebuild` files is at https://github.com/fdick/Loreman.
