using System;
using System.Diagnostics;

namespace Loreman.Npc
{
    /// <summary>Where an NPC is, for the game's decisions (level of detail, who hears a shout). Either the body or the movement of an instance may tell.</summary>
    public interface INpcLocated
    {
        /// <summary>False when it does not know (the body is gone, the NPC has not been placed yet).</summary>
        bool TryGetPosition(out NpcPosition position);
    }

    /// <summary>
    /// An optional extra of an <see cref="IMovement"/>: how long until a movement ends, as far as it can tell. It lets an NPC that is <see cref="NpcTickClass.Asleep"/> be woken
    /// when it arrives, instead of never.
    /// </summary>
    public interface INpcMovementEstimate
    {
        /// <summary>Seconds until the movement is over; positive infinity when that is not known (or it is over).</summary>
        float SecondsLeft(MoveHandle handle);
    }

    /// <summary>The game's choice of how often each NPC is ticked (<see cref="NpcWorld.Schedule"/>). It is asked for a few instances every frame, not for all of them.</summary>
    public interface INpcLodPolicy
    {
        /// <summary>The class an instance should be in. <paramref name="current"/> is the one it is in now: a policy keeps it for a while to avoid flapping at a border.</summary>
        NpcTickClass Classify(NpcInstance instance, NpcTickClass current);
    }

    /// <summary>
    /// How often each class of NPCs is ticked and how much time a frame may spend on them. Set it before the NPCs run; all values may be changed at any time.
    /// <list type="bullet">
    /// <item><b>Active</b>: every update (interval 0). <b>Near</b>: 5 times a second. <b>Far</b>: twice in 4 seconds. <b>Asleep</b>: not at all: an event, a timer (a <c>Wait</c>, the cooldown
    /// of a transition that waits, a time in the state) or a change of the class wakes it.</item>
    /// <item>The instances of a class are spread over its interval (each has its own phase), so a crowd does not tick in one frame.</item>
    /// <item>A <see cref="BudgetMilliseconds">budget</see> stops the work of an update when it is spent; the instances that did not get their turn go first in the next update, and the time that has passed
    /// is given to them as one longer <c>dt</c>.</item>
    /// </list>
    /// </summary>
    public sealed class NpcSchedule
    {
        private float _near = 0.2f;
        private float _far = 2f;
        private float _lod = 0.5f;
        private float _active;
        private double _budget;
        private INpcLodPolicy _policy;
        private Func<double> _clock = DefaultClock;

        /// <summary>Seconds between the ticks of an <see cref="NpcTickClass.Active"/> instance; 0: every update.</summary>
        public float ActiveInterval
        {
            get => _active;
            set => _active = Clamp(value);
        }

        /// <summary>Seconds between the ticks of a <see cref="NpcTickClass.Near"/> instance (0.2: five a second).</summary>
        public float NearInterval
        {
            get => _near;
            set => _near = Clamp(value);
        }

        /// <summary>Seconds between the ticks of a <see cref="NpcTickClass.Far"/> instance (2: one every two seconds).</summary>
        public float FarInterval
        {
            get => _far;
            set => _far = Clamp(value);
        }

        /// <summary>
        /// Milliseconds one update may spend ticking; 0: no limit. At least one instance is ticked in every update, so a budget smaller than one tick still lets everyone through, one by one.
        /// </summary>
        public double BudgetMilliseconds
        {
            get => _budget;
            set => _budget = double.IsNaN(value) || value < 0 ? 0 : value;
        }

        /// <summary>The game's choice of classes, or null: every instance stays in the class it was given. Giving one (even the same again) lets it try again if it had failed.</summary>
        public INpcLodPolicy LodPolicy
        {
            get => _policy;
            set
            {
                _policy = value;
                PolicyGiven?.Invoke();
            }
        }

        /// <summary>The world listens: a policy that was given is not the one that failed.</summary>
        internal event Action PolicyGiven;

        /// <summary>Seconds in which the policy has been asked about every instance once (the instances are taken in turns, a few in each update).</summary>
        public float LodInterval
        {
            get => _lod;
            set => _lod = Math.Max(0.01f, float.IsNaN(value) ? 0.5f : value);
        }

        /// <summary>Milliseconds on a clock that never goes back; it measures the budget. Replace it in a test.</summary>
        public Func<double> Clock
        {
            get => _clock;
            set => _clock = value ?? DefaultClock;
        }

        public float IntervalOf(NpcTickClass tickClass)
        {
            switch (tickClass)
            {
                case NpcTickClass.Active: return _active;
                case NpcTickClass.Near: return _near;
                case NpcTickClass.Far: return _far;
                default: return 0f; // asleep has no rhythm
            }
        }

        private static float Clamp(float value) => float.IsNaN(value) || value < 0f ? 0f : value;

        private static double DefaultClock() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
    }

    /// <summary>
    /// A ready <see cref="INpcLodPolicy"/>: how far an NPC is from the player (or a camera) decides. Within <see cref="ActiveRadius"/> it is Active, within <see cref="NearRadius"/> Near,
    /// within <see cref="FarRadius"/> Far, farther away Asleep (the default radius is infinite, so nobody sleeps by distance alone). A border has a <see cref="Hysteresis"/>: to move
    /// to a closer class the NPC has to come this much inside the radius, and to a farther one this much outside it, so one that stands on a border does not change class every time.
    /// An NPC whose position is not known keeps its class.
    /// </summary>
    public sealed class NpcDistanceLod : INpcLodPolicy
    {
        private readonly Func<NpcInstance, float> _distance;

        /// <param name="distance">The distance of an instance from whatever matters; NaN when it is not known.</param>
        public NpcDistanceLod(Func<NpcInstance, float> distance)
        {
            _distance = distance ?? throw new ArgumentNullException(nameof(distance));
        }

        public float ActiveRadius { get; set; } = 15f;

        public float NearRadius { get; set; } = 40f;

        public float FarRadius { get; set; } = float.PositiveInfinity;

        /// <summary>The width of the dead zone on each side of a radius.</summary>
        public float Hysteresis { get; set; } = 2f;

        /// <summary>Distances from a point that moves (the player, the camera), by the positions of the NPCs that tell them (<see cref="INpcLocated"/>).</summary>
        public static NpcDistanceLod Around(Func<NpcPosition> viewer)
        {
            if (viewer == null) throw new ArgumentNullException(nameof(viewer));
            return new NpcDistanceLod(instance =>
            {
                if (!instance.TryGetPosition(out var at)) return float.NaN;
                var from = viewer();
                var dx = at.X - from.X;
                var dy = at.Y - from.Y;
                var dz = at.Z - from.Z;
                return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            });
        }

        public NpcTickClass Classify(NpcInstance instance, NpcTickClass current)
        {
            var d = _distance(instance);
            if (float.IsNaN(d)) return current;
            if (Inside(d, ActiveRadius, current <= NpcTickClass.Active)) return NpcTickClass.Active;
            if (Inside(d, NearRadius, current <= NpcTickClass.Near)) return NpcTickClass.Near;
            if (Inside(d, FarRadius, current <= NpcTickClass.Far)) return NpcTickClass.Far;
            return NpcTickClass.Asleep;
        }

        // an NPC that is inside a ring stays in it up to the margin outside; one that is outside has to come the margin inside
        private bool Inside(float distance, float radius, bool wasInside) => wasInside ? distance <= radius + Hysteresis : distance < radius - Hysteresis;
    }

    /// <summary>Who hears an event. Which NPCs hear what is the business of the game; these are the usual choices.</summary>
    public static class NpcFilters
    {
        /// <summary>
        /// The instances within <paramref name="radius"/> of a point, for <see cref="NpcWorld.Broadcast(NpcEvent, Func{NpcInstance, bool})"/>. An instance whose position is not known hears
        /// the event only when <paramref name="includeUnknown"/> is true. (It makes an object: keep the filter if you send often.)
        /// </summary>
        public static Func<NpcInstance, bool> Within(NpcPosition center, float radius, bool includeUnknown = false)
        {
            var squared = radius * radius;
            return instance =>
            {
                if (!instance.TryGetPosition(out var at)) return includeUnknown;
                var dx = at.X - center.X;
                var dy = at.Y - center.Y;
                var dz = at.Z - center.Z;
                return dx * dx + dy * dy + dz * dz <= squared;
            };
        }
    }

    /// <summary>
    /// A body that is not there: what <see cref="IMovement"/> can mean for an NPC that lives only in the core (a far one, or one with no GameObject). A movement lasts as long as the way takes at
    /// the speed (or no time at all, with <see cref="Teleport"/>) and the NPC is at its end when it is over; it also tells how long that is, so an NPC that is Asleep is woken on arrival.
    /// The positions of markers come from the game (<see cref="NpcTargetResolver"/>); a target that cannot be found makes the movement fail.
    /// </summary>
    public sealed class NpcBodylessMovement : IMovement, INpcLocated, INpcMovementEstimate
    {
        private readonly NpcWorld _world;
        private readonly NpcTargetResolver _resolve;
        private long _last;
        private NpcPosition _from;
        private NpcPosition _to;
        private double _startedAt;
        private double _duration;
        private MoveState _state = MoveState.Arrived;

        /// <param name="world">Its clock is the clock of the movement.</param>
        /// <param name="resolve">Where a marker, an object or a position is; null: only positions can be gone to.</param>
        /// <param name="start">Where the NPC is to begin.</param>
        public NpcBodylessMovement(NpcWorld world, NpcTargetResolver resolve = null, NpcPosition start = default)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _resolve = resolve;
            _from = _to = start;
        }

        /// <summary>Units a second when the options of a movement say nothing.</summary>
        public float Speed { get; set; } = 3f;

        /// <summary>The NPC arrives at once.</summary>
        public bool Teleport { get; set; }

        public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
        {
            var handle = new MoveHandle(++_last);
            TryGetPosition(out var here);
            NpcPosition there;
            if (target.Kind == MoveTargetKind.Position) there = target.Position;
            else if (_resolve == null || !_resolve(target, out there))
            {
                _state = MoveState.Failed;
                return handle;
            }
            var speed = options.Speed > 0 ? options.Speed : Speed;
            var dx = there.X - here.X;
            var dy = there.Y - here.Y;
            var dz = there.Z - here.Z;
            _from = here;
            _to = there;
            _startedAt = _world.Now;
            _duration = Teleport || speed <= 0 ? 0 : Math.Sqrt(dx * dx + dy * dy + dz * dz) / speed;
            _state = MoveState.Moving;
            Settle();
            return handle;
        }

        public MoveState StateOf(MoveHandle handle)
        {
            if (handle.Id != _last) return MoveState.Failed;
            Settle();
            return _state;
        }

        public void Stop(MoveHandle handle)
        {
            if (handle.Id != _last || _state != MoveState.Moving) return;
            TryGetPosition(out var here);
            _from = _to = here;
            _state = MoveState.Failed;
        }

        public float SecondsLeft(MoveHandle handle)
        {
            if (handle.Id != _last || _state != MoveState.Moving) return float.PositiveInfinity;
            return (float)Math.Max(0, _startedAt + _duration - _world.Now);
        }

        /// <summary>The NPC is where its movement has taken it by now (on a straight line from where it set off).</summary>
        public bool TryGetPosition(out NpcPosition position)
        {
            if (_state != MoveState.Moving || _duration <= 0)
            {
                position = _to; // where it is, or where it is going and has all but arrived
                return true;
            }
            var t = (float)Math.Min(1.0, Math.Max(0.0, (_world.Now - _startedAt) / _duration));
            position = new NpcPosition(_from.X + (_to.X - _from.X) * t, _from.Y + (_to.Y - _from.Y) * t, _from.Z + (_to.Z - _from.Z) * t);
            return true;
        }

        private void Settle()
        {
            if (_state == MoveState.Moving && _world.Now - _startedAt + 1e-9 >= _duration)
            {
                _from = _to;
                _state = MoveState.Arrived;
            }
        }
    }

    /// <summary>Finds where a target of <c>MoveTo</c> is (a marker's place in the scene, an object of the game). False when it cannot.</summary>
    public delegate bool NpcTargetResolver(in MoveTarget target, out NpcPosition position);
}
