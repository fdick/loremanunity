using System;
using System.Collections.Generic;

namespace Game
{
    /// <summary>What the classes of this game (made from the declarations of Tests/Fixtures/npc.lorebuild, then filled in) do, written down for the tests.</summary>
    public static class GameProbe
    {
        public static bool Night;
        public static int Reputation;
        public static readonly List<float> Slept = new List<float>();
        public static readonly List<long> Said = new List<long>();
        public static readonly List<Guid> Talked = new List<Guid>();

        public static void Reset()
        {
            Night = false;
            Reputation = 0;
            Slept.Clear();
            Said.Clear();
            Talked.Clear();
        }
    }
}
