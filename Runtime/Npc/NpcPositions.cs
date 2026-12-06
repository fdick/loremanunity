using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>The core has a point of its own (<see cref="NpcPosition"/>); these turn it into a <see cref="Vector3"/> and back.</summary>
    public static class NpcPositions
    {
        public static NpcPosition ToNpc(this Vector3 point) => new NpcPosition(point.x, point.y, point.z);

        public static Vector3 ToVector3(this NpcPosition point) => new Vector3(point.X, point.Y, point.Z);
    }

    /// <summary>Who hears an event, by distance from a point of the scene: <c>world.Broadcast(shout, NpcHearing.Within(transform.position, 20f))</c>. The radius is the game's decision.</summary>
    public static class NpcHearing
    {
        /// <summary>The NPCs within <paramref name="radius"/> of the point. An NPC with no known position hears it only with <paramref name="includeUnknown"/>. (It makes an object: keep it if you shout often.)</summary>
        public static System.Func<NpcInstance, bool> Within(Vector3 center, float radius, bool includeUnknown = false) => NpcFilters.Within(center.ToNpc(), radius, includeUnknown);
    }

    /// <summary>A ready level-of-detail policy for a scene: how far an NPC is from the player or the camera.</summary>
    public static class NpcLods
    {
        /// <summary>
        /// Distances from a transform (the player, the camera: it is looked at each time, so it may move or be replaced). Within <paramref name="activeRadius"/> an NPC is Active, within
        /// <paramref name="nearRadius"/> Near, farther Far; with a <paramref name="farRadius"/> farther than that it is Asleep. See <see cref="NpcDistanceLod"/> for the margin of a border.
        /// <code>world.Schedule.LodPolicy = NpcLods.Around(() =&gt; player);</code>
        /// </summary>
        public static NpcDistanceLod Around(System.Func<Transform> viewer, float activeRadius = 15f, float nearRadius = 40f, float farRadius = float.PositiveInfinity)
        {
            if (viewer == null) throw new System.ArgumentNullException(nameof(viewer));
            return new NpcDistanceLod(instance => Distance(instance, viewer())) { ActiveRadius = activeRadius, NearRadius = nearRadius, FarRadius = farRadius };
        }

        private static float Distance(NpcInstance instance, Transform viewer)
        {
            if (viewer == null || !instance.TryGetPosition(out var at)) return float.NaN; // unknown: the NPC keeps its class
            return Vector3.Distance(at.ToVector3(), viewer.position);
        }
    }
}
