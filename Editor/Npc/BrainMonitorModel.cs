using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Why the Brain Monitor lists NPCs, or why it cannot.</summary>
    internal enum BrainMonitorStatus
    {
        NotPlaying,
        NoWorld,
        NoNpcs,
        Ready,
    }

    /// <summary>An NPC of the list, as the monitor shows it.</summary>
    internal sealed class BrainMonitorRow
    {
        public NpcInstance Instance { get; set; }

        public string Name { get; set; }

        /// <summary>The profile (the NPC of Loreman, or the name of its brain).</summary>
        public string Profile { get; set; }

        public NpcTickClass TickClass { get; set; }

        public bool Paused { get; set; }

        public bool Observed { get; set; }

        /// <summary>The active leaves as paths. Worked out when asked: a row of a long list that is not drawn costs nothing.</summary>
        public string State => Instance.IsRemoved ? "(gone)" : Instance.Program.StateCount > 1 ? DescribeOrWaiting(Instance) : string.Empty;

        private static string DescribeOrWaiting(NpcInstance instance)
        {
            var text = instance.DescribeActive();
            return text.Length == 0 ? "(not started)" : text;
        }
    }

    /// <summary>One line of the transitions list: the owner of the transitions (a state or the “any state” of a level), or one transition.</summary>
    internal sealed class BrainMonitorTransitionRow
    {
        public bool IsHeader { get; set; }

        /// <summary>The path of the state, “any state” of the level, or the brain.</summary>
        public string Owner { get; set; }

        public NpcTransitionInfo Transition { get; set; }
    }

    /// <summary>What a button of the monitor did: whether it did anything, and what to tell the person.</summary>
    internal readonly struct BrainMonitorResult
    {
        public BrainMonitorResult(bool ok, string message)
        {
            Ok = ok;
            Message = message ?? string.Empty;
        }

        public bool Ok { get; }

        public string Message { get; }

        public static BrainMonitorResult Done(string message = null) => new BrainMonitorResult(true, message);

        public static BrainMonitorResult Refused(string message) => new BrainMonitorResult(false, message);
    }

    /// <summary>
    /// What the Brain Monitor shows and does: which world, which NPCs pass the filters, which one is selected (also following the selection of Unity), its snapshot, and what each button does to it.
    /// It draws nothing, so it is tested without a window, and it asks nothing of the game that looking does not need: it reads <see cref="NpcInspector.Snapshot"/>, which is what the instance
    /// recorded while it ran. The selected instance is made to record (<see cref="NpcInstance.Observe"/>) while it is selected, and only then, unless <see cref="RecordAll"/> asks for every one.
    /// </summary>
    internal sealed class BrainMonitorModel : IDisposable
    {
        /// <summary>The list shows no more than this many NPCs (the filters narrow it).</summary>
        public const int MaxRows = 5000;

        private readonly Func<NpcInstance, string> _nameOf;
        private readonly Func<NpcInstance, string> _profileOf;
        private NpcWorld _current;
        private bool _chosen;
        private NpcInstance _selected;
        private bool _restoreObserve;
        private NpcSnapshot _snapshot;
        private int _selectedState = -1;
        private string _search = string.Empty;
        private string _profile = string.Empty;
        private string _stateFilter = string.Empty;
        private NpcTickClass? _tickClass;
        private bool _followSelection = true;

        /// <param name="nameOf">The name of an NPC for the list (its object, its NPC of Loreman); null: the name of the object it lives in, else its id.</param>
        /// <param name="profileOf">The profile of an NPC for the filter; null: the name of its brain.</param>
        public BrainMonitorModel(Func<NpcInstance, string> nameOf = null, Func<NpcInstance, string> profileOf = null)
        {
            _nameOf = nameOf ?? DefaultName;
            _profileOf = profileOf ?? (instance => instance.Program.Name);
        }

        /// <summary>Something that is shown is different.</summary>
        public event Action Changed;

        /// <summary>A breakpoint stopped the world: the instance (already selected) and the state it entered. Raised in the middle of a tick: only note it.</summary>
        public event Action<NpcInstance, int> BreakpointReached;

        public NpcWorld Current => _current;

        public NpcInstance Selected => _selected;

        /// <summary>What the selected NPC is, as it was when <see cref="Poll"/> last looked; null when none is selected.</summary>
        public NpcSnapshot Snapshot => _snapshot;

        /// <summary>The state the person has picked in the tree, for a breakpoint: an index of the program; -1 for none.</summary>
        public int SelectedState => _selectedState;

        /// <summary>What the last button said.</summary>
        public string Message { get; private set; } = string.Empty;

        public bool MessageIsError { get; private set; }

        public int Breakpoints { get; private set; }

        public static string DefaultName(NpcInstance instance)
        {
            if (instance.UserData is Component component && component != null) return component.name;
            return instance.Id;
        }

        // ── which world ──

        /// <summary>
        /// The worlds that are alive now. A world picked by <see cref="Choose"/> stays shown while it is alive; otherwise <paramref name="preferred"/> (the default world of the game), else the one
        /// shown so far, else the first that has NPCs.
        /// </summary>
        public void Follow(IReadOnlyList<NpcWorld> alive, NpcWorld preferred)
        {
            if (!_chosen || !alive.Contains(_current))
            {
                _chosen = false;
                var next = preferred != null && alive.Contains(preferred) ? preferred
                    : alive.Contains(_current) ? _current
                    : alive.FirstOrDefault(w => w.Instances.Count > 0) ?? alive.FirstOrDefault();
                Attach(next);
            }
            else if (_selected != null && _selected.IsRemoved) Poll();
            Notify();
        }

        public void Choose(NpcWorld world)
        {
            _chosen = world != null;
            Attach(world);
            Notify();
        }

        private void Attach(NpcWorld world)
        {
            if (ReferenceEquals(world, _current)) return;
            Detach();
            _current = world;
            if (world == null) return;
            world.BreakpointHit += OnBreakpointHit;
            Breakpoints = world.Breakpoints.Count;
        }

        // The monitor leaves the world as it found it: a world it paused (by the button, a step or a breakpoint) goes on, the breakpoints it put are taken away (those the game put stay),
        // and recording it turned on for every NPC is turned off. Closing the window, picking another world and leaving Play Mode all come here.
        private void Detach()
        {
            Deselect();
            if (_current == null) return;
            _current.BreakpointHit -= OnBreakpointHit;
            foreach (var stop in _added) _current.RemoveBreakpoint(stop.StateKey, stop.Instance);
            _added.Clear();
            if (_pausedByMe) _current.Paused = false;
            if (_debugByMe) _current.Debug = false;
            _pausedByMe = false;
            _debugByMe = false;
            _current = null;
            Breakpoints = 0;
        }

        private readonly List<NpcBreakpoint> _added = new List<NpcBreakpoint>();
        private bool _pausedByMe;
        private bool _debugByMe;

        public BrainMonitorStatus Status(bool playing)
        {
            if (!playing) return BrainMonitorStatus.NotPlaying;
            if (_current == null) return BrainMonitorStatus.NoWorld;
            return _current.Instances.Count == 0 ? BrainMonitorStatus.NoNpcs : BrainMonitorStatus.Ready;
        }

        /// <summary>The name of a world in the list of worlds.</summary>
        public static string Label(NpcWorld world, NpcWorld preferred)
        {
            var count = 0;
            foreach (var instance in world.Instances)
                if (!instance.IsRemoved) count++;
            var who = ReferenceEquals(world, preferred) ? "Default world" : "World #" + NpcWorldRegistry.NumberOf(world);
            return who + " - " + count + " NPC(s)" + (world.Paused ? ", paused" : string.Empty);
        }

        // ── the filters ──

        /// <summary>Words that must all be in the name, the id or the profile of the NPC, in any order, ignoring case.</summary>
        public string Search
        {
            get => _search;
            set => Set(ref _search, value ?? string.Empty);
        }

        /// <summary>Only the NPCs of this profile; empty: all.</summary>
        public string ProfileFilter
        {
            get => _profile;
            set => Set(ref _profile, value ?? string.Empty);
        }

        /// <summary>A word of the path of an active state: only the NPCs that are in a state with it.</summary>
        public string StateFilter
        {
            get => _stateFilter;
            set => Set(ref _stateFilter, value ?? string.Empty);
        }

        public NpcTickClass? TickClassFilter
        {
            get => _tickClass;
            set
            {
                if (_tickClass == value) return;
                _tickClass = value;
                Notify();
            }
        }

        public bool IsFiltering => _search.Trim().Length > 0 || _profile.Length > 0 || _stateFilter.Trim().Length > 0 || _tickClass.HasValue;

        private void Set(ref string field, string value)
        {
            if (field == value) return;
            field = value;
            Notify();
        }

        /// <summary>The profiles of the NPCs of the world, for the filter, alphabetically.</summary>
        public List<string> Profiles()
        {
            var list = new List<string>();
            if (_current == null) return list;
            var seen = new HashSet<string>();
            foreach (var instance in _current.Instances)
                if (!instance.IsRemoved && seen.Add(_profileOf(instance))) list.Add(_profileOf(instance));
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        // ── what is listed ──

        /// <summary>The NPCs that pass the filters, in the order they were spawned (at most <see cref="MaxRows"/>).</summary>
        public List<BrainMonitorRow> Rows()
        {
            var rows = new List<BrainMonitorRow>();
            if (_current == null) return rows;
            var words = _search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var state = _stateFilter.Trim();
            foreach (var instance in _current.Instances)
            {
                if (instance.IsRemoved) continue;
                if (_tickClass.HasValue && instance.TickClass != _tickClass.Value) continue;
                var profile = _profileOf(instance);
                if (_profile.Length > 0 && !string.Equals(profile, _profile, StringComparison.Ordinal)) continue;
                var name = _nameOf(instance) ?? string.Empty;
                if (words.Length > 0 && !words.All(w => Contains(name, w) || Contains(instance.Id, w) || Contains(profile, w) || Contains(instance.NpcId == Guid.Empty ? string.Empty : instance.NpcId.ToString("D"), w))) continue;
                if (state.Length > 0 && !Contains(instance.DescribeActive(), state)) continue;
                rows.Add(new BrainMonitorRow
                {
                    Instance = instance, Name = name.Length == 0 ? instance.Id : name, Profile = profile, TickClass = instance.TickClass, Paused = instance.Paused, Observed = instance.IsObserved,
                });
                if (rows.Count >= MaxRows) break;
            }
            return rows;
        }

        private static bool Contains(string text, string word) => text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        // ── the selection ──

        /// <summary>Follow the selection of Unity: selecting an object that has an NPC Brain selects its NPC here.</summary>
        public bool FollowSelection
        {
            get => _followSelection;
            set => _followSelection = value;
        }

        public bool Select(NpcInstance instance)
        {
            if (instance != null && (instance.IsRemoved || (_current != null && !ReferenceEquals(instance.World, _current)))) return false;
            if (ReferenceEquals(instance, _selected)) return true;
            Deselect();
            SelectionLost = false;
            _selected = instance;
            _selectedState = -1;
            if (instance != null)
            {
                _restoreObserve = instance.Observe;
                instance.Observe = true;
            }
            Poll();
            return true;
        }

        private void Deselect()
        {
            if (_selected != null && !_selected.IsRemoved) _selected.Observe = _restoreObserve;
            _selected = null;
            _snapshot = null;
            _selectedState = -1;
        }

        /// <summary>
        /// The objects Unity has selected: the first with an NPC Brain whose NPC is in a world that is alive becomes the selected NPC here (and its world the shown one). False when nothing
        /// of the selection has an NPC in a world, or following is off.
        /// </summary>
        public bool FollowUnitySelection(IEnumerable<NpcBrain> brains, IReadOnlyList<NpcWorld> alive)
        {
            if (!_followSelection) return false;
            foreach (var brain in brains)
            {
                if (brain == null || brain.Instance == null || brain.Instance.IsRemoved) continue;
                var world = brain.Instance.World;
                if (!alive.Contains(world)) continue;
                if (!ReferenceEquals(world, _current)) Choose(world);
                return Select(brain.Instance);
            }
            return false;
        }

        public void SelectState(int state)
        {
            if (_selectedState == state) return;
            _selectedState = state;
            Notify();
        }

        /// <summary>The selected NPC was taken out of the world (the object was disabled or destroyed); a new selection clears it.</summary>
        public bool SelectionLost { get; private set; }

        /// <summary>
        /// Looks at the selected NPC again (what it recorded since). Called at a steady pace by the window while it is shown; draws nothing. A breakpoint that stopped the world since the last call
        /// selects the NPC that hit it, and the state, here and not in the middle of the tick.
        /// </summary>
        public void Poll()
        {
            if (_hitInstance != null)
            {
                var hit = _hitInstance;
                var state = _hitState;
                _hitInstance = null;
                if (!hit.IsRemoved && ReferenceEquals(hit.World, _current))
                {
                    Select(hit);
                    _selectedState = state;
                    _notice = Message;
                }
            }
            if (_selected != null && _selected.IsRemoved)
            {
                Deselect();
                SelectionLost = true;
            }
            _snapshot = _selected == null ? null : NpcInspector.Snapshot(_selected);
            Notify();
        }

        private NpcInstance _hitInstance;
        private int _hitState;
        private string _notice;

        /// <summary>What a breakpoint that stopped the world has to say, once (the window brings itself to the front with it); null when none did since it was asked.</summary>
        public string TakeBreakpointNotice()
        {
            var notice = _notice;
            _notice = null;
            return notice;
        }

        // ── what the snapshot says, as lines ──

        /// <summary>The transitions of the active states and levels, in the order they are checked: for each level its “any state” transitions, then those of its active state. Owners with nothing to say are left out.</summary>
        public List<BrainMonitorTransitionRow> TransitionRows()
        {
            var rows = new List<BrainMonitorTransitionRow>();
            if (_snapshot?.Root == null) return rows;
            AddTransitions(rows, _snapshot.Root);
            return rows;
        }

        private static void AddTransitions(List<BrainMonitorTransitionRow> rows, NpcFrameInfo frame)
        {
            if (frame.AnyState.Count > 0)
            {
                rows.Add(new BrainMonitorTransitionRow { IsHeader = true, Owner = "Any state in " + (frame.Parent == null ? "the brain" : frame.Path) });
                foreach (var t in frame.AnyState) rows.Add(new BrainMonitorTransitionRow { Transition = t, Owner = frame.Path });
            }
            if (frame.Outgoing.Count > 0)
            {
                rows.Add(new BrainMonitorTransitionRow { IsHeader = true, Owner = frame.Path });
                foreach (var t in frame.Outgoing) rows.Add(new BrainMonitorTransitionRow { Transition = t, Owner = frame.Path });
            }
            foreach (var child in frame.Children) AddTransitions(rows, child);
        }

        /// <summary>The transitions of one state, active or not: those that leave it, and for a state that holds others the “any state” of its level.</summary>
        public List<BrainMonitorTransitionRow> RowsOfState(int state)
        {
            var rows = new List<BrainMonitorTransitionRow>();
            if (_selected == null || _selected.IsRemoved || state <= 0 || state >= _selected.Program.StateCount) return rows;
            var program = _selected.Program;
            for (var pass = 0; pass < 2; pass++)
            {
                var header = false;
                for (var i = 0; i < program.TransitionCount; i++)
                {
                    var t = program.Transition(i);
                    if (pass == 0 ? t.Kind != NpcTransitionKind.Global || t.Level != state : t.From != state) continue;
                    if (!header) rows.Add(new BrainMonitorTransitionRow { IsHeader = true, Owner = pass == 0 ? "At any time in " + program.State(state).Path : "Leaves " + program.State(state).Path });
                    header = true;
                    rows.Add(new BrainMonitorTransitionRow { Transition = NpcInspector.Transition(_selected, i), Owner = program.State(state).Path });
                }
            }
            return rows;
        }

        // ── acting ──

        private BrainMonitorResult Say(BrainMonitorResult result)
        {
            Message = result.Message;
            MessageIsError = !result.Ok;
            Notify();
            return result;
        }

        private bool Needs(out BrainMonitorResult refusal)
        {
            refusal = default;
            if (_selected != null && !_selected.IsRemoved) return true;
            refusal = BrainMonitorResult.Refused("Select an NPC first.");
            return false;
        }

        public BrainMonitorResult SendEvent(string eventName, IReadOnlyDictionary<string, string> fieldTexts)
        {
            if (!Needs(out var refusal)) return Say(refusal);
            if (string.IsNullOrEmpty(eventName)) return Say(BrainMonitorResult.Refused("Pick an event."));
            var values = new Dictionary<string, NpcValue>();
            NpcEventType type = null;
            foreach (var candidate in _selected.Program.EventTypes)
                if (candidate.Name == eventName) type = candidate;
            if (type == null) return Say(BrainMonitorResult.Refused("This brain does not listen to an event named " + eventName + "."));
            if (fieldTexts != null)
            {
                foreach (var pair in fieldTexts)
                {
                    var index = type.IndexOfField(pair.Key);
                    if (index < 0) return Say(BrainMonitorResult.Refused("The event has no field " + pair.Key + "."));
                    if (type.Fields[index].Type == NpcValueType.Text ? string.IsNullOrEmpty(pair.Value) : string.IsNullOrWhiteSpace(pair.Value)) continue; // left empty: the default
                    if (!NpcInspector.TryParse(type.Fields[index].Type, pair.Value, out var value))
                        return Say(BrainMonitorResult.Refused("“" + pair.Value + "” is no " + type.Fields[index].Type + " (field " + pair.Key + ")."));
                    values[pair.Key] = value;
                }
            }
            return Say(NpcInspector.TrySend(_selected, eventName, values, out var error) ? BrainMonitorResult.Done("Sent " + eventName + ". The NPC hears it at its next tick.") : BrainMonitorResult.Refused(error));
        }

        public BrainMonitorResult EnterState(int state)
        {
            if (!Needs(out var refusal)) return Say(refusal);
            if (!NpcInspector.TryEnterState(_selected, state, out var error)) return Say(BrainMonitorResult.Refused(error));
            Poll();
            return Say(BrainMonitorResult.Done("Entered " + _selected.Program.State(state).Path + "."));
        }

        public BrainMonitorResult SetVariable(int variable, string text)
        {
            if (!Needs(out var refusal)) return Say(refusal);
            var result = NpcInspector.TrySetVariable(_selected, variable, text, out var message);
            if (result != NpcSetResult.Ok) return Say(BrainMonitorResult.Refused(message));
            Poll();
            return Say(BrainMonitorResult.Done("Set " + _selected.Program.Variable(variable).Path + "."));
        }

        public bool IsPaused => _current != null && _current.Paused;

        public BrainMonitorResult TogglePause()
        {
            if (_current == null) return Say(BrainMonitorResult.Refused("There is no world."));
            _current.Paused = !_current.Paused;
            _pausedByMe |= _current.Paused;
            Poll();
            return Say(BrainMonitorResult.Done(_current.Paused ? "The world is paused: nothing ticks, and the time that passes is not counted." : "The world goes on."));
        }

        public BrainMonitorResult Step()
        {
            if (_current == null) return Say(BrainMonitorResult.Refused("There is no world."));
            _current.StepOnce();
            _pausedByMe = true;
            return Say(BrainMonitorResult.Done("One step: the NPCs that are due tick at the next update, then the world stands still."));
        }

        /// <summary>Every NPC of the world records (<see cref="NpcWorld.Debug"/>): the verdicts of the others are there when you select them, not from the next tick on.</summary>
        public bool RecordAll
        {
            get => _current != null && _current.Debug;
            set
            {
                if (_current == null || _current.Debug == value) return;
                _current.Debug = value;
                _debugByMe = value;
                Notify();
            }
        }

        /// <summary>Is there a breakpoint on this state (of any NPC, or of the selected one)?</summary>
        public bool HasBreakpoint(int state)
        {
            if (_current == null || _selected == null || state <= 0 || state >= _selected.Program.StateCount) return false;
            var key = _selected.Program.State(state).Key;
            return _current.HasBreakpoint(key) || _current.HasBreakpoint(key, _selected);
        }

        /// <summary>Puts a breakpoint on the state the person picked, or takes it away: the world pauses when an NPC enters it (only the selected NPC with <paramref name="onlyThisNpc"/>).</summary>
        public BrainMonitorResult ToggleBreakpoint(bool onlyThisNpc)
        {
            if (!Needs(out var refusal)) return Say(refusal);
            if (_selectedState <= 0) return Say(BrainMonitorResult.Refused("Click a state first."));
            var state = _selected.Program.State(_selectedState);
            if (HasBreakpoint(_selectedState))
            {
                _added.RemoveAll(b => b.StateKey == state.Key && (b.Instance == null || ReferenceEquals(b.Instance, _selected)));
                _current.RemoveBreakpoint(state.Key);
                _current.RemoveBreakpoint(state.Key, _selected);
                Breakpoints = _current.Breakpoints.Count;
                return Say(BrainMonitorResult.Done("Breakpoint on " + state.Path + " removed."));
            }
            var only = onlyThisNpc ? _selected : null;
            var existed = _current.HasBreakpoint(state.Key, only);
            var stop = _current.AddBreakpoint(state.Key, only);
            if (!existed) _added.Add(stop);
            Breakpoints = _current.Breakpoints.Count;
            return Say(BrainMonitorResult.Done("Breakpoint on " + state.Path + ": the world pauses when " + (onlyThisNpc ? "this NPC" : "an NPC") + " enters it."));
        }

        public void ClearBreakpoints()
        {
            if (_current == null) return;
            _current.ClearBreakpoints();
            _added.Clear();
            Breakpoints = 0;
            Say(BrainMonitorResult.Done("Breakpoints cleared."));
        }

        private void OnBreakpointHit(NpcInstance instance, int state)
        {
            Message = "Breakpoint: " + DefaultNameOf(instance) + " entered " + instance.Program.State(state).Path + ". The world is paused.";
            MessageIsError = false;
            _pausedByMe = true; // a breakpoint pauses the world, and the person who set it is the one to let it go
            _hitInstance = instance;
            _hitState = state;
            BreakpointReached?.Invoke(instance, state);
        }

        private string DefaultNameOf(NpcInstance instance) => _nameOf(instance) ?? instance.Id;

        private void Notify() => Changed?.Invoke();

        public void Dispose() => Detach();
    }
}
