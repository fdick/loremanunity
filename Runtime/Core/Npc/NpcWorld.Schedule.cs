using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    // Who is ticked when. Every instance that is to be ticked at some time sits in a heap ordered by the time of its next tick (and by the order of spawning, so the order is the same on
    // every run). An update takes what is due from the top, ticks it and puts it back at the end, so nothing is made in a tick: the heap and the batch are arrays that only grow with the
    // number of instances. An instance that is Asleep is in the heap only while a timer waits for it.
    public sealed partial class NpcWorld
    {
        private NpcInstance[] _heap = new NpcInstance[64];
        private NpcInstance[] _batch = new NpcInstance[64];
        private int _heapCount;
        private int _batchCount;
        private readonly List<NpcInstance> _enrolledWhileTicking = new List<NpcInstance>();

        private double _lodTime = double.NaN;
        private double _lodCredit;
        private int _lodCursor;
        private INpcLodPolicy _failedPolicy;

        /// <summary>How often each class is ticked, the level-of-detail policy and the budget of an update. See <see cref="NpcSchedule"/>.</summary>
        public NpcSchedule Schedule { get; }

        /// <summary>How many instances the last <see cref="Update"/> ticked.</summary>
        public int LastTicked { get; private set; }

        /// <summary>How many instances were due in the last <see cref="Update"/> and did not get their turn (the budget ran out): they go first in the next one.</summary>
        public int LastDeferred { get; private set; }

        /// <summary>How many instances are in a class.</summary>
        public int CountOf(NpcTickClass tickClass)
        {
            var count = 0;
            for (var i = 0; i < _instances.Count; i++)
                if (!_instances[i].IsRemoved && _instances[i].TickClass == tickClass) count++;
            return count;
        }

        // ── entering and leaving ──

        private void Enroll(NpcInstance instance, long order, NpcTickClass tickClass)
        {
            instance.Order = order;
            instance.Phase = (float)(order * 0.6180339887498949 % 1.0); // the fractions of the golden ratio spread out evenly, whatever the number of instances
            instance.PhasePending = true;
            instance.SetTickClass(tickClass);
            instance.NextTick = Now; // the first tick enters the start: it is due at once, whatever the class
            if (_heap.Length < _instances.Count)
            {
                Array.Resize(ref _heap, Math.Max(_instances.Count, _heap.Length * 2));
                Array.Resize(ref _batch, _heap.Length);
            }

            var policy = Schedule.LodPolicy;
            if (policy != null && !ReferenceEquals(policy, _failedPolicy)) instance.SetTickClass(Ask(policy, instance));

            if (_ticking)
            {
                instance.HoldsSchedule = true; // put in the heap when the update is over
                _enrolledWhileTicking.Add(instance);
            }
            else HeapPush(instance);
        }

        private void Unenroll(NpcInstance instance)
        {
            if (instance.HeapIndex >= 0) HeapRemove(instance);
        }

        // ── the update ──

        private void TickDue(double now)
        {
            var budget = Schedule.BudgetMilliseconds;
            var clock = Schedule.Clock;
            var started = budget > 0 ? clock() : 0.0;
            var ticked = 0;
            LastDeferred = 0;
            _batchCount = 0;
            while (_heapCount > 0)
            {
                var top = _heap[0];
                if (top.NextTick > now) break;
                if (_stopUpdate)
                {
                    LastDeferred = CountDue(now); // a breakpoint stopped the world: what was still due is ticked when it goes on
                    break;
                }
                if (budget > 0 && ticked > 0 && clock() - started >= budget)
                {
                    LastDeferred = CountDue(now);
                    break;
                }
                HeapRemove(top);
                if (top.IsRemoved) continue;
                top.HoldsSchedule = true; // it is put back when the update is over, or it would be due again at once
                _batch[_batchCount++] = top;
                if (top.Paused) continue; // held by a tool: put back like the others, and not ticked
                top.Tick();
                ticked++;
            }
            LastTicked = ticked;
        }

        private void TickOne(NpcInstance instance)
        {
            if (instance.IsRemoved || instance.Paused) return; // held by a tool: not even the game's own tick moves it
            if (instance.HeapIndex >= 0) HeapRemove(instance);
            _batchCount = 0;
            instance.HoldsSchedule = true;
            _batch[_batchCount++] = instance;
            instance.Tick();
        }

        private int CountDue(double now)
        {
            var due = 0;
            for (var i = 0; i < _heapCount; i++)
                if (_heap[i].NextTick <= now) due++;
            return due;
        }

        /// <summary>The end of an update: what was ticked is put back for its next time, what was made during it is let in.</summary>
        private void FinishRound()
        {
            for (var i = 0; i < _batchCount; i++)
            {
                var instance = _batch[i];
                _batch[i] = null;
                instance.HoldsSchedule = false;
                if (!instance.IsRemoved) Place(instance);
            }
            _batchCount = 0;
            for (var i = 0; i < _enrolledWhileTicking.Count; i++)
            {
                var instance = _enrolledWhileTicking[i];
                instance.HoldsSchedule = false;
                if (!instance.IsRemoved) HeapPush(instance);
            }
            _enrolledWhileTicking.Clear();
        }

        /// <summary>Sets the next time of an instance that has just been ticked.</summary>
        private void Place(NpcInstance instance)
        {
            var now = Now;
            if (instance.TickClass == NpcTickClass.Asleep)
            {
                var wake = instance.NextWake(now);
                if (double.IsPositiveInfinity(wake)) return; // nothing is waited for: an event or a change of class will bring it back
                instance.NextTick = Math.Max(wake, now);
            }
            else
            {
                var interval = Schedule.IntervalOf(instance.TickClass);
                var due = instance.NextTick; // when it was due: the time it was ticked is later by up to a frame
                if (instance.PhasePending)
                {
                    instance.PhasePending = false;
                    instance.NextTick = now + interval * instance.Phase; // the first rhythm of a crowd that was made together is a spread one
                }
                // counted from when it was due, not from when it was ticked, so the rate does not sag by a frame at every tick; one that is late by more than an interval does not catch up
                else instance.NextTick = interval > 0 && due <= now && due > now - interval ? due + interval : now + interval;
            }
            HeapPush(instance);
        }

        // ── classes ──

        /// <summary>An instance was given a class (<see cref="NpcInstance.TickClass"/>): its next tick follows it.</summary>
        internal void Reclassify(NpcInstance instance)
        {
            if (instance.IsRemoved || instance.HoldsSchedule) return; // one that is being ticked is placed by its class when the update is over
            var now = Now;
            if (instance.TickClass == NpcTickClass.Asleep)
            {
                var wake = instance.NextWake(now);
                if (double.IsPositiveInfinity(wake))
                {
                    HeapRemove(instance);
                    return;
                }
                Set(instance, Math.Max(wake, now));
                return;
            }
            var due = now + instance.Phase * Schedule.IntervalOf(instance.TickClass);
            if (instance.HeapIndex >= 0 && instance.NextTick <= due) return; // what is due sooner stays so
            Set(instance, due);
        }

        /// <summary>An event has come to an instance: one that is Asleep is due now.</summary>
        internal void Wake(NpcInstance instance)
        {
            if (instance.TickClass != NpcTickClass.Asleep || instance.HoldsSchedule || instance.IsRemoved) return;
            if (instance.HeapIndex >= 0 && instance.NextTick <= Now) return;
            Set(instance, Now);
        }

        private void Set(NpcInstance instance, double at)
        {
            instance.NextTick = at;
            if (instance.HeapIndex >= 0) HeapFix(instance);
            else HeapPush(instance);
        }

        /// <summary>Asks the policy about the next few instances, in turns: all of them within <see cref="NpcSchedule.LodInterval"/>.</summary>
        private void AskLod(double now)
        {
            var policy = Schedule.LodPolicy;
            var count = _instances.Count;
            if (policy == null || count == 0 || ReferenceEquals(policy, _failedPolicy))
            {
                _lodTime = double.NaN;
                return;
            }
            // the instances that exist were asked when they were made; from the first update on a few are asked in each
            var credit = double.IsNaN(_lodTime) ? 0 : _lodCredit + count * Math.Max(0, now - _lodTime) / Schedule.LodInterval;
            _lodTime = now;
            var asked = (int)Math.Min(credit, count);
            _lodCredit = credit >= count ? 0 : credit - asked;
            for (var i = 0; i < asked; i++)
            {
                if (_lodCursor >= count) _lodCursor = 0;
                var instance = _instances[_lodCursor++];
                if (instance.IsRemoved) continue;
                var answer = Ask(policy, instance);
                if (ReferenceEquals(policy, _failedPolicy)) return;
                if (answer != instance.TickClass) instance.TickClass = answer;
            }
        }

        private NpcTickClass Ask(INpcLodPolicy policy, NpcInstance instance)
        {
            try
            {
                var answer = policy.Classify(instance, instance.TickClass);
                return answer > NpcTickClass.Asleep ? instance.TickClass : answer;
            }
            catch (Exception e)
            {
                _failedPolicy = policy; // said once: it would say it again for every instance in every frame
                Log.Error("Loreman: the level-of-detail policy failed; the classes of the NPCs stay as they are until another policy is given.", e);
                return instance.TickClass;
            }
        }

        // ── the heap ──

        private static bool Before(NpcInstance a, NpcInstance b) => a.NextTick < b.NextTick || (a.NextTick == b.NextTick && a.Order < b.Order);

        private void HeapPush(NpcInstance instance)
        {
            if (instance.HeapIndex >= 0) return;
            var i = _heapCount++;
            _heap[i] = instance;
            instance.HeapIndex = i;
            SiftUp(i);
        }

        private void HeapRemove(NpcInstance instance)
        {
            var i = instance.HeapIndex;
            if (i < 0) return;
            var last = --_heapCount;
            instance.HeapIndex = -1;
            var moved = _heap[last];
            _heap[last] = null;
            if (i == last) return;
            _heap[i] = moved;
            moved.HeapIndex = i;
            SiftDown(i);
            SiftUp(moved.HeapIndex);
        }

        private void HeapFix(NpcInstance instance)
        {
            SiftUp(instance.HeapIndex);
            SiftDown(instance.HeapIndex);
        }

        private void SiftUp(int i)
        {
            var x = _heap[i];
            while (i > 0)
            {
                var parent = (i - 1) >> 1;
                if (!Before(x, _heap[parent])) break;
                _heap[i] = _heap[parent];
                _heap[i].HeapIndex = i;
                i = parent;
            }
            _heap[i] = x;
            x.HeapIndex = i;
        }

        private void SiftDown(int i)
        {
            var x = _heap[i];
            var half = _heapCount >> 1;
            while (i < half)
            {
                var child = 2 * i + 1;
                if (child + 1 < _heapCount && Before(_heap[child + 1], _heap[child])) child++;
                if (!Before(_heap[child], x)) break;
                _heap[i] = _heap[child];
                _heap[i].HeapIndex = i;
                i = child;
            }
            _heap[i] = x;
            x.HeapIndex = i;
        }
    }
}
