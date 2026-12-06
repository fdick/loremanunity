using System;

namespace Loreman.Npc
{
    // The queue of events: fixed, in the order of sending.
    public sealed partial class NpcInstance
    {
        private struct EventSlot
        {
            public int Event;
            public long Serial;
            public double SentAt;
            public NpcValue[] Fields;

            /// <summary>Not given its chance in this tick: it stays whatever its time says.</summary>
            public bool Carried;
        }

        /// <summary>The event the transitions are being checked for; <c>default</c> for those that wait for none.</summary>
        private readonly struct Heard
        {
            private readonly int _eventAndOne;

            public Heard(int eventIndex, long serial, NpcValue[] fields)
            {
                _eventAndOne = eventIndex + 1;
                Serial = serial;
                Fields = fields;
            }

            public int Event => _eventAndOne - 1;

            /// <summary>0 when there is no event.</summary>
            public long Serial { get; }

            public NpcValue[] Fields { get; }
        }

        private EventSlot[] _events;
        private int _eventCount;
        private long _lastSerial;
        private long _consumed;
        private bool _carry;
        private bool _warnedOverflow;

        /// <summary>The same as <see cref="NpcWorld.Send(NpcInstance, NpcEvent)"/>.</summary>
        public bool Send(NpcEvent message) => World.Send(this, message);

        public bool Send(NpcEventType type) => World.Send(this, type);

        /// <param name="id">The id of the event.</param>
        /// <param name="values">The payload as the sender has it, or null.</param>
        /// <param name="count">How many of the values are the payload: the sender may know the event with fewer fields than this brain.</param>
        internal bool Enqueue(Guid id, NpcValue[] values, int count)
        {
            var index = Program.FindEvent(id);
            if (index < 0) return false; // nothing could ever take it
            var type = Program.Events[index];
            if (_eventCount == _events.Length)
            {
                if (!_warnedOverflow)
                    World.Log.Warning("Loreman NPC " + Id + ": more than " + NpcLimits.EventQueue + " events are waiting; the oldest are lost. (Said once for an instance.)");
                _warnedOverflow = true;
                if (_rec != null) RecordEvent(NpcEventFate.Lost, _events[0].Event);
                RemoveEvent(0);
            }

            NpcValue[] fields = null;
            if (type.Fields.Count > 0)
            {
                fields = World.RentPayload();
                for (var f = 0; f < type.Fields.Count; f++)
                {
                    var field = type.Fields[f];
                    var value = f < count ? values[f] : default;
                    if (!value.IsNone && NpcValueTypes.Fits(field.Type, value.Type)) fields[f] = NpcValueTypes.Convert(value, field.Type);
                    else fields[f] = field.IsRequired ? NpcValue.Zero(field.Type) : field.Default;
                }
            }
            _events[_eventCount++] = new EventSlot { Event = index, Serial = ++_lastSerial, SentAt = World.Now, Fields = fields };
            if (_rec != null) RecordEvent(NpcEventFate.Received, index);
            World.Wake(this); // an instance that sleeps hears it at the next update
            return true;
        }

        private void RemoveEvent(int at)
        {
            World.ReturnPayload(_events[at].Fields);
            for (var i = at + 1; i < _eventCount; i++) _events[i - 1] = _events[i];
            _events[--_eventCount] = default;
        }

        private int FindEvent(long serial)
        {
            for (var i = 0; i < _eventCount; i++)
                if (_events[i].Serial == serial) return i;
            return -1;
        }

        /// <summary>The oldest event after <paramref name="after"/> that had come before the tick began.</summary>
        private int NextEvent(long after, long upTo)
        {
            for (var i = 0; i < _eventCount; i++)
                if (_events[i].Serial > after) return _events[i].Serial <= upTo ? i : -1;
            return -1;
        }

        /// <summary>The event, with its fields copied aside: the slot may move while transitions fire.</summary>
        private Heard Hear(int at)
        {
            var slot = _events[at];
            if (slot.Fields != null) Array.Copy(slot.Fields, World.EventFields, Program.Events[slot.Event].Fields.Count);
            return new Heard(slot.Event, slot.Serial, World.EventFields);
        }

        /// <summary>
        /// The end of a tick: what has had its chance and nobody took goes, unless its type keeps it for a while. One that was held back (by the budget of the tick or an
        /// uninterruptible state) has not had its chance yet.
        /// </summary>
        private void Expire(long upTo)
        {
            for (var i = _eventCount - 1; i >= 0; i--)
            {
                if (_events[i].Serial > upTo) continue;
                if (_events[i].Carried) _events[i].Carried = false;
                else if (World.Now - _events[i].SentAt >= Program.Events[_events[i].Event].KeepFor)
                {
                    if (_rec != null) RecordEvent(NpcEventFate.Expired, _events[i].Event);
                    RemoveEvent(i);
                }
            }
        }

        /// <summary>The work of the built-in <c>SendEvent</c>: false when there is nobody to send to.</summary>
        internal bool SendFrom(NpcArgs args)
        {
            var type = Program.Events[args.Int(0)];
            var target = (NpcSendTarget)args.Int(1);
            var values = World.SentFields;
            for (var f = 0; f < type.Fields.Count; f++) values[f] = args.Get(3 + f);

            var found = Deliver(args, target, type, values);
            Array.Clear(values, 0, type.Fields.Count); // the scratch must not keep an object of the game alive
            return found;
        }

        private bool Deliver(NpcArgs args, NpcSendTarget target, NpcEventType type, NpcValue[] values)
        {
            if (target == NpcSendTarget.Self)
            {
                Enqueue(type.Id, values, type.Fields.Count);
                return true;
            }

            var profile = target == NpcSendTarget.Profile ? args.Id(2) : Guid.Empty;
            var entity = target == NpcSendTarget.Entity ? args.Entity(2) : null;
            if ((target == NpcSendTarget.Profile && profile == Guid.Empty) || (target == NpcSendTarget.Entity && entity == null)) return false;

            var found = target == NpcSendTarget.Others;
            var all = World.Instances;
            for (var i = 0; i < all.Count; i++)
            {
                var other = all[i];
                if (other.IsRemoved) continue;
                if (target == NpcSendTarget.Others && other == this) continue;
                if (target == NpcSendTarget.Profile && other.NpcId != profile) continue;
                if (target == NpcSendTarget.Entity && !ReferenceEquals(other, entity) && !ReferenceEquals(other.UserData, entity)) continue;
                other.Enqueue(type.Id, values, type.Fields.Count);
                found = true;
            }
            return found;
        }
    }
}
