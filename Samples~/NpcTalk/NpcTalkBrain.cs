using System;
using Loreman.Npc;
using Loreman.Quests;

namespace Loreman.Dialogues.Samples.NpcTalkExample
{
    /// <summary>
    /// The brain of the villager, built in code (no NPC build needed): a patrol, and a talk that interrupts it. It knows nothing about Unity, so a test can run it.
    /// </summary>
    public static class NpcTalkBrain
    {
        /// <summary>IDEA 2, events: the game tells the NPC something by sending it an event. This one has no data.</summary>
        public static readonly NpcEventType PlayerTalks = new NpcEventType("PlayerTalks");

        /// <summary>How long the talk may last before the villager gives up waiting for the end of the dialogue (a net under the event below).</summary>
        public const float TalkTimeout = 120f;

        public static BrainProgram Build(NpcPosition pointA, NpcPosition pointB, Guid questChain, float rest = 2f)
        {
            var brain = new BrainBuilder("Villager");

            // The patrol: walk to A, rest, walk to B, rest, and again.
            var goToA = brain.State("GoToA").MoveTo(pointA);
            var waitA = brain.State("WaitA").Wait(rest);
            var goToB = brain.State("GoToB").MoveTo(pointB);
            var waitB = brain.State("WaitB").Wait(rest);
            goToA.OnSuccess(waitA);
            waitA.OnSuccess(goToB);
            goToB.OnSuccess(waitB);
            waitB.OnSuccess(goToA);

            // IDEA 1, interrupt and Resume (BrainBuilder.Back): from ANY state a talk takes over, and "Resume" returns to exactly what it interrupted (the walk goes on to the same point).
            // The state only waits: the game plays the dialogue when it is entered, and the dialogue says by an event when it is over.
            var talk = brain.State("Talk").Wait(TalkTimeout);
            brain.Any(talk).On(PlayerTalks).Interrupt();

            // IDEA 3, the dialogue adapter: the built-in event DialogueEnded (dialogue, completed) comes from NpcDialogueAdapter when the DialoguePlayer is done.
            // IDEA 4, the quest (optional): a dialogue that was heard to the end gives the quest, once. One that was cut short ("completed" is false) gives nothing.
            var give = brain.State("GiveQuest").StartChain(questChain); // a built-in action: it asks world.Quests
            var heardIt = NpcWhen.All(NpcWhen.True(NpcArg.Field("completed")), NpcWhen.Chain(questChain, QuestChainState.NotStarted));
            talk.To(give).On(NpcBuiltinEvents.DialogueEnded).When(heardIt).Priority(1);
            talk.To(BrainBuilder.Back).On(NpcBuiltinEvents.DialogueEnded); // any other end of a dialogue
            talk.OnFinished(BrainBuilder.Back);                            // the timeout
            give.OnFinished(BrainBuilder.Back);

            // The NpcQuestAdapter tells the NPCs when a quest changes (QuestChanged: quest, state): when the player hands the letter in, the villager thanks him and goes back to the patrol.
            var thanks = brain.State("Thanks").Wait(2f);
            brain.Any(thanks).On(NpcBuiltinEvents.QuestChanged).When(NpcWhen.Equal(NpcArg.Field("state"), NpcValue.Enum((int)QuestState.Completed))).Interrupt();
            thanks.OnFinished(BrainBuilder.Back);

            brain.Start(goToA);
            return brain.Build(); // checks the whole brain and throws with a list of every mistake it finds
        }
    }
}
