# Making and checking the sample scenes

For people who work on the package. Unity ignores this folder (the `~`), so nothing of it reaches a game's assets.

The work is done in a **scratch Unity project** whose `Packages/manifest.json` points at this folder (`"com.loreman.unity": "file:<package>"`) and has `com.unity.test-framework`.

## The Quests sample

1. Only when the demo build changes: `python Quests/make_demo.py "<package>/Samples~/Quests/QuestTown.lorebuild"`.
2. Copy the scripts, the asmdef and `QuestTown.lorebuild` of `Samples~/Quests` **with their `.meta` files** into `Assets/SamplesSrc/Quests` of the scratch project, and `Quests/CreateQuestSampleScene.cs` into `Assets/Editor`.
3. Sync the build, then make the scene (two runs, each with `-batchmode -nographics -quit -projectPath <scratch>`):
   `-executeMethod Loreman.Dialogues.Editor.LoremanCli.SyncAll`, then `-executeMethod CreateQuestSampleScene.Create`.
4. Copy `Quests.unity` and its `.meta` back to `Samples~/Quests` (and the other `.meta` files if they are new): the scene refers to the scripts by the ids in them.

`QuestTown.lorebuild` is a project of its own on purpose. The demo build Loreman writes (`CityGate.lorebuild`) is the same project in every other sample; a newer copy with
quests in one sample only would be overwritten whenever another sample's copy is synced.

## The NPC Basics sample

Copy `Samples~/NpcBasics` **with its `.meta` files** into `Assets/SamplesSrc/NpcBasics` and `NpcBasics/CreateNpcBasicsScene.cs` into `Assets/Editor` of the scratch project, run `-executeMethod CreateNpcBasicsScene.Create`,
and copy `NpcBasics.unity` and its `.meta` back (the scene refers to `NpcBasicsDemo` by the id in its `.meta`). Its tests (`Tests/`) are in the sample itself and run with the others in the scratch project (EditMode).
They are not in the package's own `Tests/`: the package cannot see `Samples~`.

## The NPC From Loreman sample

Copy `Samples~/NpcFromLoreman` (its scripts, asmdef and `NpcGuard.lorebuild`, **with the `.meta` files** once they exist) into `Assets/SamplesSrc/NpcFromLoreman` and `NpcFromLoreman/CreateNpcFromLoremanScene.cs` into `Assets/Editor`, sync
the build (`-executeMethod Loreman.Dialogues.Editor.LoremanCli.SyncAll`: the NPCs are imported, and the code of the build is generated into `Assets/Loreman/Npc` as in any project), run `-executeMethod CreateNpcFromLoremanScene.Create`
and copy `NpcFromLoreman.unity`, its `.meta`, and the `.meta` of the scripts and of `NpcGuard.lorebuild` back: the scene refers to `NpcBrain`, `NpcMarker`, `TransformMovement` (package scripts) and `NpcFromLoremanDemo` by the ids in their `.meta`.
`PlayMode/NpcSampleVerifyTests.cs` plays the scene (see below).

## The NPC Talk sample

Only when the demo build changes: `python NpcTalk/make_demo.py "<package>/Samples~/NpcTalk/NpcTalk.lorebuild"` (one dialogue and one quest; the ids are in the script and in `NpcTalkDemo.cs`).
Copy `Samples~/NpcTalk` (scripts, asmdef, `NpcTalk.lorebuild`, `Tests/`, **with the `.meta` files** once they exist) into `Assets/SamplesSrc/NpcTalk` and `NpcTalk/CreateNpcTalkScene.cs` into `Assets/Editor`, sync the build
(`-executeMethod Loreman.Dialogues.Editor.LoremanCli.SyncAll`), run `-executeMethod CreateNpcTalkScene.Create` and copy `NpcTalk.unity` and the `.meta` files back (the scene refers to `NpcTalkDemo` by the id in its `.meta`).

## The NPC Crowd sample

The same with `Samples~/NpcCrowd` and `NpcCrowd/CreateNpcCrowdScene.cs` (`-executeMethod CreateNpcCrowdScene.Create`); it has no build to sync. Its tests (`Tests/`, EditMode) also print the cost of an update and the size of a save: run them
(`-runTests -testPlatform EditMode -assemblyNames Loreman.Dialogues.Samples.NpcCrowd.Tests`) and read the lines `Loreman NPC Crowd:` in the log.

## Materials

The 3D samples have URP *Lit* materials in `Samples~/<Sample>/Materials`. The generators assign them by name, so copy `Materials` (and `Materials.meta`) with the rest of a sample; the scratch project needs no URP. A new material is best made in a URP project and copied back with its `.meta`. The colour is repeated in the sample's script (for projects without URP): change both.

`PlayMode/SamplePictureTests.cs` plays every sample that is in `Assets/SamplesSrc`, checks the materials and saves `<scratch>/sample-pictures/<Sample>.png`. Run it in a scratch project with `com.unity.render-pipelines.universal` and a URP asset set in *Graphics*, and in one without. **Look at the pictures**: a wrong colour passes the checks.

## Playing the samples

Copy `PlayMode/` into `Assets/SamplesVerify` and the folders `Samples~/Quests`, `Samples~/Inventory`, `Samples~/NpcFromLoreman`, `Samples~/NpcTalk` and `Samples~/NpcCrowd` into `Assets/SamplesSrc`, sync the builds (step 3), then run
`-batchmode -projectPath <scratch> -runTests -testPlatform PlayMode -assemblyNames SamplesVerify -testResults <xml>` (without `-nographics` it also saves a picture of the quest scene;
the path is in the log). `NpcSampleVerifyTests` plays the three NPC samples: the guards of NPC From Loreman; the villager of NPC Talk (patrol, a talk, a real dialogue advanced line by line, the quest given and done, a dialogue cut short); the crowd of NPC Crowd (counters, a budget, a save and a load) - with a graphics device (no `-nographics`) the last two also save a picture to `<scratch>/s9b-*.png` (the crowd is drawn again by hand before the camera is rendered, the draws of `LateUpdate` are gone by then; `OnGUI` is not in the pictures). The checks press the sample's actions through code: `OnGUI` does not draw in batch mode, so look at the quest log by hand.
They also open the Quest Monitor on the running sample and press its buttons (without `-nographics` the log line `monitor drawing:` tells whether it was laid out and painted; how it looks is still to be seen by hand).

## The Quest Monitor before Play Mode

Copy `EditMode/` into `Assets/SamplesVerifyEdit` (with `Samples~/Quests` in `Assets/SamplesSrc` and the build synced, as above), then run
`-batchmode -projectPath <scratch> -runTests -testPlatform EditMode -assemblyNames SamplesVerifyEdit -testResults <xml>`. It opens the window from the menu on the sample scene,
checks what it lists with the imported catalog, presses a row, and checks that the list follows a new object, a reference picked later, undo, deleting and another scene.

To check that a sample works with the new Input System only, give the scratch project `com.unity.inputsystem` and set *Active Input Handling* to *Input System Package*.
