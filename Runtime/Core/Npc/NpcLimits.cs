namespace Loreman.Npc
{
    /// <summary>The ceilings of the format (Loreman's docs/NPC.ru.md §2) and of the runtime.</summary>
    public static class NpcLimits
    {
        /// <summary>States of one brain (the root brain, or one occurrence of a sub-brain).</summary>
        public const int StatesPerBrain = 150;

        public const int TransitionsPerBrain = 400;

        /// <summary>States of an expanded program, its root not counted.</summary>
        public const int StatesPerProgram = 1000;

        /// <summary>Levels inside one brain: a state of the brain's own graph is at depth 1.</summary>
        public const int NestingInBrain = 6;

        public const int SubBrainNesting = 8;
        public const int MinBranches = 2;
        public const int MaxBranches = 4;
        public const int ParamsPerBrain = 32;
        public const int VariablesPerBrain = 64;
        public const int ActionParams = 16;
        public const int ActionOutcomes = 8;
        public const int EventFields = 16;
        public const int ConditionNodes = 32;
        public const int ConditionDepth = 5;
        public const int Effects = 4;
        public const int NameLength = 80;

        /// <summary>Interrupts with return that may wait in one instance.</summary>
        public const int InterruptStack = 4;

        /// <summary>Events that may wait in the queue of one instance; one more loses the oldest.</summary>
        public const int EventQueue = 16;

        /// <summary>Transitions in one tick, counted for the main path and for each branch of a parallel on its own.</summary>
        public const int TransitionsPerTick = 8;
    }
}
