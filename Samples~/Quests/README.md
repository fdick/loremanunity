# Quests

A little town whose quests move on as somebody walks through it. **Self-contained**: it brings its scene, its scripts and a demo build, `QuestTown.lorebuild` (two quest chains, in English and Russian), so there is nothing to prepare. It needs no player input and no UI package, and works with either input system.

1. *Package Manager → Loreman → Samples → Quests → Import.* The demo build is synced by itself (see the Console).
2. Open the scene **Quests** and press **Play**. The white walker sets off on its round:
   - **The sealed gate** starts at once: the guard, then the market and the well (two quests open at the same time), then the gate, which opens only when both are done;
   - **An urgent letter** starts at the post office. Nobody delivers it, so after 12 seconds it **fails**, the failure branch opens (*Apologise to the sender*), and the walker apologises on its next visit.
3. Now press **Restart**, and play: **Deliver the letter** before the time runs out (then the post office pays), and **Feed the cat** while the walker is by the cat (an optional quest with a manual start: it is cancelled if the gate opens first). **Stop** holds the walker.
4. **Save** and **Load** keep the quests in `PlayerPrefs`; the language buttons change every name and description. Yellow balls mark the places of active quests.

Open *Tools → Loreman → Quest Monitor*. Before you press Play it lists, quest by quest, the objects of the scene that start, complete, fail or watch it (click a row to select the object). While it plays it shows every state, says what the locked quests wait for, and has buttons to move them on.

How it is built (look at the objects of the scene):

| Object | Components |
|---|---|
| Quests | `QuestSystemComponent`: starts *The sealed gate* when the quests are loaded |
| the places | a trigger collider with `QuestZoneTrigger`s (*Complete*, *Start Chain*, *Start Quest*), filtered to the tag `Player` |
| Cat | also a `QuestInteractTrigger` with *Require Range* |
| Quests / Letter | `QuestInteractTrigger` (deliver) and `QuestTimerTrigger` (fail after 12 s) on the same quest |
| Watchers | `QuestStateListener`s: they open the door of the gate and show the markers |
| Walker | `QuestWalker`: a kinematic Rigidbody that goes round |
| Quest Log | `QuestLogPanel`: draws the log with `OnGUI` and calls the interactions, save, load and restart |

Only `QuestWalker`, `QuestLogPanel` and `QuestScenePainter` (colours without URP) are the sample's own code; everything the quests do is set up in the inspector.

To use your own quests, put your `.lorebuild` (with the quests included in the build) into `Assets`, pick your chains and quests in the fields of the triggers (a list with a search box), and set the chains of **Quest Log**.

The sample needs the built-in 3D physics module (on in a new project).

**Render pipeline.** The sample is made for **URP**: its materials are in `Materials/` (*Universal Render Pipeline/Lit*). In a Built-in or HDRP project the scene is magenta until you press **Play**, when `SampleMaterials` replaces them with materials of your pipeline in the same colours. URP is not required by the package.
