using System.Collections.Generic;

namespace Loreman.Quests
{
    internal static class QuestGraph
    {
        /// <summary>
        /// The quests in an order where each comes after every quest that leads to it (Kahn; among the ones that could come next, the first in the list).
        /// Null when the graph has a cycle. The build already writes quests like that, but a chain made by hand need not.
        /// </summary>
        public static int[] Order(int count, IReadOnlyList<QuestLinkData> links)
        {
            var waiting = new int[count];
            foreach (var l in links) waiting[l.To]++;
            var ready = new SortedSet<int>();
            for (var i = 0; i < count; i++)
                if (waiting[i] == 0) ready.Add(i);
            var order = new int[count];
            var taken = 0;
            while (ready.Count > 0)
            {
                var next = ready.Min;
                ready.Remove(next);
                order[taken++] = next;
                foreach (var l in links)
                    if (l.From == next && --waiting[l.To] == 0) ready.Add(l.To);
            }
            return taken == count ? order : null;
        }
    }
}
