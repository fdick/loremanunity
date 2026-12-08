# NPC From Loreman

NPCs made in Loreman, in a scene: three objects, each with a brain that Loreman built, walk between places that the scene names. **Self-contained**: it brings its scene, its scripts and a demo build, `NpcGuard.lorebuild` (the *NPC Basics* project of Loreman: a guard, a gate guard and a beggar, in English and Russian). It needs no input package and no UI package.

1. *Package Manager → Loreman → Samples → NPC From Loreman → Import.* The demo build is synced by itself (see the Console): the NPCs are imported into the project.
2. Open the scene **NpcFromLoreman** and press **Play**.
   - The **white cube** is the *Guard*. His brain patrols between the *Gate* (green) and the *Forge* (cyan) and rests at each. **Talk to the guard** interrupts the patrol (the state `Chat`, two seconds) and goes back to it. **Alarm!** sends the event `Alarm`: the brain interrupts what the NPC does for a moment, raises the NPC's `alert` memory and goes back to where it was.
   - The **orange cube** is the *Gate Guard*: the same brain with another value for the parameter `gate`, so it walks between the *Bed* (blue) and the Forge.
   - The **brown capsule** is the *Beggar*: he says one line now and then, from the string table of the NPCs (switch the language of Localization to see the Russian one).
   - Tick **Night**: the guards go to sleep (the state `Sleep`, which waits as long as the brain says: here an "hour" is a second).
   - The top left shows where each NPC is in its brain (`Patrol/Rest`, `Chat`, `Sleep`, ...).
3. Press **Talk to the guard** while the Guard is walking, and see what the brain does: the NPC leaves what it was doing and **returns to it** afterwards (an *Interrupt* that ends in *Resume*). Select the Guard in Play Mode: the inspector shows its state and update rate.

## How it is built (look at the objects of the scene)

| Object | Components |
|---|---|
| Guard, Gate Guard, Beggar | `NPC Brain` (which NPC of Loreman; an *instance id* that stays in the scene; the markers it needs, with what stands for each), and for the two guards a `Transform Movement` (the body: it slides the object to where the brain says) |
| Gate, Forge, Bed | `NPC Marker`: the object is the place of that marker of Loreman for **every** NPC (the brain says “go to the Forge”; the nearest *Forge* of the scene is where the NPC goes) |
| NPC From Loreman | `NpcFromLoremanDemo`: tells the world of NPCs where the classes of the game are, fits the materials to the render pipeline, draws the buttons |

Select the **Guard**: the inspector of the `NPC Brain` lists the markers its brain needs and what stands for each (*an NPC Marker of the scene*), the parameters of the brain (tick the box to customize one for this NPC), and the classes of the game for its actions. *Tools → Loreman → NPC → Check Scene* lists what is wrong in the open scenes.

The game's part is in `NpcFromLoremanGame.cs`: a class for each action of the Catalog (`Sleep`, `Say`, `Talk`) and an answer for each query (`IsNight`, `Reputation`), and the table `SampleClasses` that says which class is for which Catalog entry. **No script of the sample runs for an NPC**: the NPCs live in the world of `NpcWorlds`, which one component, the *NPC World Runner*, ticks (it is made by itself when the first NPC starts).

## Make it yours

1. Put your `.lorebuild` with NPCs into `Assets`. After the sync *Tools → Loreman → NPC → Generate code* writes the classes for **your** actions: `Generated/` (the base classes and the table `NpcActionRegistry`, always written again) and `Actions/`, `Queries/` (made once, with a TODO, and yours).
2. Fill in the classes (compare with `NpcFromLoremanGame.cs`: the same, with the parameters as typed properties).
3. Call `NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries)` once, before the NPCs start (`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` is a good place; the sample does it in `Awake`).
4. *GameObject → Loreman → NPC* makes an object with a `Brain` and a `Transform Movement`. Pick the NPC, and give each marker of its brain an object (on the NPC) or add an `NPC Marker` to the scene.

The importer also **generates code for the demo build** into `Assets/Loreman/Npc` (the setting *Generate NPC Code*), because that is what it does for every build with NPCs; the sample does not use it (its own classes are in another namespace, and the one it uses is the table above). Delete that folder, or turn the setting off, if you only want to look at the sample.

## Things to try

- Make the Guard far away from the player: give the world a level-of-detail policy (`NpcWorlds.Created += world => world.Schedule.LodPolicy = NpcLods.Around(() => player);`): NPCs that are far are ticked rarely, or not at all.
- Wire a button to `NpcBrain.Send("Alarm")` in the inspector (a UnityEvent), or send a typed event of the generated code: `brain.Send(new AlarmEvent(loud: true))`.
- Add a `NpcQuestAdapter` to the scene (*Add Component → Loreman → NPC → Quest Adapter*): the NPCs whose brains have the built-in event `QuestChanged` hear every quest that changes (`NpcDialogueAdapter` does the same for a dialogue that ends).

The sample needs nothing but the package. It works with either input system.

**Render pipeline.** The sample is made for **URP**: its materials are in `Materials/` (*Universal Render Pipeline/Lit*). In a Built-in or HDRP project the scene is magenta until you press **Play**, when `SampleMaterials` replaces them with materials of your pipeline in the same colours. URP is not required by the package.
