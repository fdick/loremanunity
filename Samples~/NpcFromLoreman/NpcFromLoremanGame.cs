using System.Collections.Generic;
using Loreman.Npc;

namespace Loreman.Dialogues.Samples.NpcFromLoremanExample
{
    // THE GAME'S PART. Loreman says what an NPC wants to do ("sleep for 6 hours", "say this line", "is it night?"); what that means in this game is written here.
    // In a real project these classes are made for you: the code generator writes the base class of each action (with its parameters as typed properties) and a class
    // of yours with a TODO, and the table below (Tools → Loreman → NPC → Generate code). This sample writes them by hand so that it needs no generated code, and the
    // numbers in the table are the ones of the demo build (the generated table has the same).

    /// <summary>What the game knows that the NPCs ask about, and what they say: shown on the screen by <see cref="NpcFromLoremanDemo"/>.</summary>
    public static class GameState
    {
        public static bool Night;

        public static readonly List<string> Said = new List<string>();

        public static void Reset()
        {
            Night = false;
            Said.Clear();
        }
    }

    /// <summary><c>Sleep(hours)</c>: sleeps (here an hour is a second, to keep the sample short), then wakes with the outcome <c>Woke</c>.</summary>
    public sealed class SleepAction : NpcAction
    {
        private float _left;

        public override NpcStatus OnEnter(NpcContext ctx)
        {
            _left = Args.Float(0); // the first parameter: hours
            return NpcStatus.Running;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt)
        {
            _left -= dt;
            return _left <= 0 ? ctx.Succeed("Woke") : NpcStatus.Running;
        }
    }

    /// <summary><c>Say(text)</c>: the line is a key of the words of the NPCs; the database turns it into the language the player has.</summary>
    public sealed class SayAction : NpcAction
    {
        public override NpcStatus OnEnter(NpcContext ctx)
        {
            var npcs = LoremanNpcs.Database;
            var speaker = npcs != null && npcs.TryGet(ctx.Instance.NpcId, out var npc) ? npcs.NameOf(npc) : ctx.Instance.Id;
            var text = npcs != null ? npcs.TextOf(ctx.Instance.NpcId, Args.Line(0)) : string.Empty;
            GameState.Said.Add(speaker + ": " + text);
            if (GameState.Said.Count > 6) GameState.Said.RemoveAt(0);
            return NpcStatus.Success;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Success; // (it finished in OnEnter)
    }

    /// <summary><c>Talk(dialogue)</c>: a real game would start the dialogue with a DialoguePlayer; here the NPC just stands and talks for two seconds.</summary>
    public sealed class TalkAction : NpcAction
    {
        private float _time;

        public override NpcStatus OnEnter(NpcContext ctx)
        {
            _time = 0f;
            return NpcStatus.Running;
        }

        public override NpcStatus OnTick(NpcContext ctx, float dt)
        {
            _time += dt;
            return _time >= 2f ? NpcStatus.Success : NpcStatus.Running;
        }
    }

    /// <summary><c>IsNight</c>: the brain asks, the game answers. A query changes nothing; one object answers for every NPC.</summary>
    public sealed class IsNightQuery : INpcQuery
    {
        public bool TryEvaluate(NpcContext ctx, NpcArgs args, out NpcValue result)
        {
            result = NpcValue.Bool(GameState.Night);
            return true;
        }
    }

    /// <summary><c>Reputation(npc)</c>: nothing in this sample is about reputation.</summary>
    public sealed class ReputationQuery : INpcQuery
    {
        public bool TryEvaluate(NpcContext ctx, NpcArgs args, out NpcValue result)
        {
            result = NpcValue.Int(0);
            return true;
        }
    }

    /// <summary>
    /// Which class does which declaration of Loreman, by id: the same table the generator writes (<c>NpcActionRegistry</c>), made by hand. The signature says which shape of the declaration the class
    /// is for: when the declaration changes in Loreman and the table does not, the game tells you once instead of calling the class with the wrong arguments.
    /// </summary>
    public static class SampleClasses
    {
        public static readonly NpcActionBinding[] Actions =
        {
            new NpcActionBinding("0197a000-0000-7000-8000-000000000112", 0x43C0BA617F456031L, "Say", "Line|0", () => new SayAction(), "SayAction"),
            new NpcActionBinding("0197a000-0000-7000-8000-000000000111", 0x4428F7D130877099L, "Sleep", "Duration|1", () => new SleepAction(), "SleepAction"),
            new NpcActionBinding("0197a000-0000-7000-8000-000000000113", 0x2F0C07721E4CEEE3L, "Talk", "Dialogue|0", () => new TalkAction(), "TalkAction"),
        };

        public static readonly NpcQueryBinding[] Queries =
        {
            new NpcQueryBinding("0197a000-0000-7000-8000-000000000131", 0x43A6A9A30B2C196BL, "IsNight", "|Bool", () => new IsNightQuery(), "IsNightQuery"),
            new NpcQueryBinding("0197a000-0000-7000-8000-000000000132", 0x16C5818159FA5727L, "Reputation", "Npc|Int", () => new ReputationQuery(), "ReputationQuery"),
        };
    }
}
