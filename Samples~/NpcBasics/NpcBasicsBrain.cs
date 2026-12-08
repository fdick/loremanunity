using Loreman.Npc;

namespace Loreman.Dialogues.Samples.NpcBasicsExample
{
    /// <summary>
    /// STEP 1: describe the brain. A brain is a graph of states ("go to A", "wait", ...) joined by transitions ("when this one is done, go there").
    /// It knows nothing about Unity, so it is a plain static method: anything can call it, a test too.
    /// </summary>
    public static class NpcBasicsBrain
    {
        /// <summary>An event is a message sent to an NPC from the game. This one has no data.</summary>
        public static readonly NpcEventType Alarm = new NpcEventType("Alarm");

        public static BrainProgram Build(NpcPosition pointA, NpcPosition pointB, NpcPosition alarmSpot, float rest = 2f)
        {
            var brain = new BrainBuilder("Patrol");

            // States. MoveTo and Wait are built in; MoveTo asks the NPC's body (IMovement, see TransformMover) to go somewhere.
            var goToA = brain.State("GoToA").MoveTo(pointA);
            var waitA = brain.State("WaitA").Wait(rest);
            var goToB = brain.State("GoToB").MoveTo(pointB);
            var waitB = brain.State("WaitB").Wait(rest);

            // Transitions: when a state ends with success, the NPC goes on to the next one. The last one leads back to the first, so it patrols forever.
            goToA.OnSuccess(waitA);
            waitA.OnSuccess(goToB);
            goToB.OnSuccess(waitB);
            waitB.OnSuccess(goToA);

            // The reaction to the event: from ANY state, run to the alarm spot and look around.
            // Interrupt() puts the current state aside instead of dropping it, so "Resume" (BrainBuilder.Back) returns to exactly where the NPC was.
            var run = brain.State("RunToAlarm").MoveTo(alarmSpot);
            var look = brain.State("LookAround").Wait(rest);
            brain.Any(run).On(Alarm).Interrupt();
            run.OnFinished(look);
            look.OnFinished(BrainBuilder.Back);

            brain.Start(goToA);
            return brain.Build(); // checks the whole brain and throws with a list of every mistake it finds
        }
    }
}
