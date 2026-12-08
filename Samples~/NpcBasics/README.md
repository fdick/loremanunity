# NPC Basics

The smallest NPC example: a cube patrols between two points, rests two seconds at each, and when you press **Alarm!** it runs to a red spot, looks around and goes back to exactly what it was doing.
It needs no `.lorebuild`, no input package and no UI package (the button is `OnGUI`). It uses only what the package has today: a brain written in code, a world, and a tiny body.

1. *Package Manager → Loreman → Samples → NPC Basics → Import.* Open the scene **NpcBasics** and press **Play**. The cube goes to the green point, then the cyan one, and so on; press **Alarm!** at any moment.
2. Read the code, in this order (each file is short, with comments for a beginner):
   - `NpcBasicsBrain.cs` — **step 1, describe the brain** with `BrainBuilder`: states (`MoveTo`, `Wait`), transitions (`OnSuccess`), and the reaction to the event (`Any(...).On(Alarm).Interrupt()`, which is *Any time* with *Interrupt*, and `BrainBuilder.Back`, which is *Resume*);
   - `NpcBasicsDemo.cs` — **step 2 and 3**: make the `NpcWorld` and spawn the NPC; call `world.Update(time)` every frame; `world.Send(npc, event)` is how the game talks to it;
   - `TransformMover.cs` — the body (`IMovement`): the brain says where, this moves the Transform. Swap it for a NavMeshAgent when you need one.
3. Make it yours: change `rest` and `speed`, move the points in the scene, add a third point (a state `GoToC` and its transitions) or a second event.

The scene is made of a cube, three flat cylinders (the points) and one object, **NPC Basics**, with `NpcBasicsDemo`: its fields take the cube and the points. Put the script on any object of your own scene and fill them in to use it there.

`Tests/` holds EditMode tests (they need the Test Framework package; without it they are not compiled): the brain builds, the NPC reaches the first point and then the second, and the alarm sends it away and back. They run without a scene.

This is the core only: the code does by hand what the components do for you. Reading and importing the NPCs of a `.lorebuild` and generating the classes of their actions is in the package README (*NPC brains*). **Where to go next:** the sample **NPC From Loreman** puts NPCs made in Loreman in a scene with no script for the NPCs at all (an `NPC Brain` component on an object, `NPC Marker`s for the places, a `Transform Movement` for the body); in the same way `TransformMover` here is what `TransformMovement` is there, and `world.Update(Time.timeAsDouble)` in `NpcBasicsDemo` is what the `NpcWorldRunner` does. The package README, *NPCs in a scene*, has the steps. The update rates (near, far, asleep) are set in `world.Schedule`; this sample ticks its one NPC every frame. The API may change until saving is there.

**Render pipeline.** The sample is made for **URP**: its materials are in `Materials/` (*Universal Render Pipeline/Lit*). In a Built-in or HDRP project the scene is magenta until you press **Play**, when `SampleMaterials` replaces them with materials of your pipeline in the same colours. URP is not required by the package.
