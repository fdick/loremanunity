# NPC Talk

A villager (the orange cube) patrols between two points. Walk the white cube up to him and press **Talk**: he stops, a **real dialogue** of the sample's build is played, and when it is heard to the end he gives you a **quest**. Then he goes on with the patrol from exactly where he stood.
**Self-contained**: a scene, two small scripts and a demo build, `NpcTalk.lorebuild` (one dialogue, one quest, English and Russian), synced by itself on import. The brain is written in code, so no NPC build is needed.

1. *Package Manager → Loreman → Samples → NPC Talk → Import.* Open the scene **NpcTalk** and press **Play**. Move the white cube with the arrow buttons, or WASD / the arrow keys; come within 4 units and press **Talk**; **Next** goes through the lines.
2. Try it: press **Walk away** in the middle of the dialogue (it ends *cut short*: no quest); let it end (the quest is given); press **Deliver the letter** (he thanks you and goes back); **Reset the quest** to play again.
3. The four ideas, in the order they are in `NpcTalkBrain.cs` (the whole brain, about 45 lines):
   - **Interrupt and Resume.** `brain.Any(talk).On(PlayerTalks).Interrupt()`: from any state the talk takes over and puts the walk aside; a transition to `BrainBuilder.Back` (*Resume*) brings it back, to the same point, the same rest.
   - **Events.** The game talks to an NPC by sending an event (`world.Send(npc, PlayerTalks)`), and the brain decides. Nothing in the game script says what the villager does.
   - **The dialogue adapter.** `NpcDialogueAdapter` next to the `DialoguePlayer` turns the end of a dialogue into the built-in event `DialogueEnded (dialogue, completed)`. The brain waits for it in `Talk`; `completed` is false when the player walked away.
   - **The quest (optional).** A dialogue that was *completed* leads to `GiveQuest`, the built-in action `StartChain`, which asks `world.Quests`; the condition `Chain(…, NotStarted)` gives it only once. `NpcQuestAdapter` sends `QuestChanged` when the quest is done, and the brain thanks you. Without the quests the sample still talks.
4. `NpcTalkDemo.cs` is the glue, in the order of `Start`: the world and the villager (`TransformMovement` is the package's simplest body), the `DialoguePlayer`, the two adapters, the quests. `Play(DialogueId)` is called when the brain **enters** `Talk` (`StateEntered`).

The scene is a plane, three flat cylinders and cubes, and one object, **NPC Talk**, that has the script. To use your own dialogue and quest, change the three ids at the top of `NpcTalkDemo.cs` (the sample's build is made by `Tools~/SampleScenes/NpcTalk/make_demo.py`).
`Tests/` holds EditMode tests (they need the Test Framework package): the patrol, the interrupt and the return, the quest given once, the thanks, the timeout. They run the brain without a scene.

To watch the brain run, open *Tools → Loreman → NPC Monitor* in Play Mode (the sample lists its world with `NpcWorlds.Watch`).
The dialogue and the quest texts come from Unity Localization tables made on import: if the Console says the build is not synced, use *Tools → Loreman → Settings → Sync*.

**Render pipeline.** The sample is made for **URP**: its materials are in `Materials/` (*Universal Render Pipeline/Lit*). In a Built-in or HDRP project the scene is magenta until you press **Play**, when `SampleMaterials` replaces them with materials of your pipeline in the same colours. URP is not required by the package.
