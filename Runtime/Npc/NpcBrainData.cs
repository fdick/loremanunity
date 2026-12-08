using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Npc
{
    /// <summary>How often an <see cref="NpcBrain"/> is ticked when it starts.</summary>
    public enum NpcStartClass
    {
        /// <summary>What Loreman says for the NPC (its update rate, or that of its base), and Active when it says nothing.</summary>
        FromNpc = 0,
        Active = 1,
        Near = 2,
        Far = 3,
        Asleep = 4,
    }

    /// <summary>A Unity event that is given the path of a state (“Patrol/Rest”).</summary>
    [Serializable]
    public sealed class NpcStateEvent : UnityEvent<string> { }

    /// <summary>
    /// A value an <see cref="NpcBrain"/> gives to a parameter (or a variable) of its NPC's brain instead of the one Loreman says. It names the variable by its key, which does not change when the
    /// variable is renamed in Loreman (the name is kept for people, and as the way to find the variable when the key is gone: a copy of a project has other keys).
    /// </summary>
    [Serializable]
    public sealed class NpcParamOverride
    {
        [SerializeField] private long key;
        [SerializeField] private string name = string.Empty;
        [SerializeField] private NpcValueType type = NpcValueType.None;
        [SerializeField] private bool boolValue;
        [SerializeField] private int intValue;
        [SerializeField] private float floatValue;
        [SerializeField] private string textValue = string.Empty;
        [SerializeField] private string idValue = string.Empty;
        [SerializeField] private UnityEngine.Object objectValue;
        [SerializeField] private Vector3 positionValue;

        public long Key => key;

        public string Name => name;

        public NpcValueType Type => type;

        /// <summary>The types that can be given here: all but <see cref="NpcValueType.Line"/> (the key of a text of Loreman is not something to type) and none.</summary>
        public static bool IsSupported(NpcValueType type) => type != NpcValueType.None && type != NpcValueType.Line && type <= NpcValueType.Position;

        /// <summary>An override of a variable with a value of its type; null for a type that cannot be overridden.</summary>
        public static NpcParamOverride Of(BrainVariable variable, NpcValue value)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            if (!IsSupported(variable.Type)) return null;
            var made = new NpcParamOverride { key = variable.Key, name = variable.Path ?? variable.Name, type = variable.Type };
            made.Set(value);
            return made;
        }

        /// <summary>Changes the value (of the type this override has).</summary>
        public void Set(NpcValue value)
        {
            switch (type)
            {
                case NpcValueType.Bool: boolValue = value.AsBool; break;
                case NpcValueType.Int:
                case NpcValueType.Enum: intValue = value.AsInt; break;
                case NpcValueType.Float:
                case NpcValueType.Duration: floatValue = value.AsFloat; break;
                case NpcValueType.Text: textValue = value.AsText; break;
                case NpcValueType.Position: positionValue = value.AsPosition.ToVector3(); break;
                case NpcValueType.Entity: objectValue = value.AsEntity as UnityEngine.Object; break;
                default: idValue = value.AsId == Guid.Empty ? string.Empty : value.AsId.ToString("D"); break; // a reference
            }
        }

        /// <summary>False for a value that cannot be made (a reference that is no id).</summary>
        public bool TryGetValue(out NpcValue value)
        {
            value = default;
            switch (type)
            {
                case NpcValueType.Bool: value = NpcValue.Bool(boolValue); return true;
                case NpcValueType.Int: value = NpcValue.Int(intValue); return true;
                case NpcValueType.Enum: value = NpcValue.Enum(intValue); return true;
                case NpcValueType.Float: value = NpcValue.Float(floatValue); return true;
                case NpcValueType.Duration: value = NpcValue.Duration(floatValue); return true;
                case NpcValueType.Text: value = NpcValue.Text(textValue); return true;
                case NpcValueType.Position: value = NpcValue.Position(positionValue.ToNpc()); return true;
                case NpcValueType.Entity: value = NpcValue.Entity(objectValue); return true;
                case NpcValueType.Line:
                case NpcValueType.None: return false;
                default:
                    if (string.IsNullOrEmpty(idValue)) value = NpcValue.Zero(type);
                    else if (Guid.TryParse(idValue, out var id)) value = NpcValue.Ref(type, id);
                    else return false;
                    return true;
            }
        }

        public override string ToString() => name + " = " + (TryGetValue(out var value) ? value.ToString() : "?");
    }

    /// <summary>The object of the scene that stands for a marker of Loreman for one NPC (before the markers of the scene, <see cref="NpcMarker"/>).</summary>
    [Serializable]
    public sealed class NpcMarkerBinding
    {
        [SerializeField] private NpcMarkerReference marker;
        [SerializeField] private string markerName = string.Empty;
        [SerializeField] private Transform target;

        public NpcMarkerBinding()
        {
        }

        public NpcMarkerBinding(Guid markerId, Transform target, string name = "")
        {
            marker = new NpcMarkerReference(markerId);
            markerName = name ?? string.Empty;
            this.target = target;
        }

        public NpcMarkerReference Marker => marker;

        /// <summary>The name the marker had in Loreman when it was bound: for people only.</summary>
        public string MarkerName => markerName;

        public Transform Target
        {
            get => target;
            set => target = value;
        }
    }

    /// <summary>What an <see cref="NpcBrain"/> does to spawn: kept apart from the component so that it can be tested without a scene and without Addressables.</summary>
    internal static class NpcBrainSetup
    {
        public static NpcTickClass? ClassFor(NpcStartClass start, NpcDefinition definition)
        {
            switch (start)
            {
                case NpcStartClass.Active: return NpcTickClass.Active;
                case NpcStartClass.Near: return NpcTickClass.Near;
                case NpcStartClass.Far: return NpcTickClass.Far;
                case NpcStartClass.Asleep: return NpcTickClass.Asleep;
                default: return definition?.TickClass;
            }
        }

        /// <summary>The start of an instance: what the NPC of Loreman says, the id, the class and the overrides of the component.</summary>
        public static NpcSpawn Prepare(
            NpcDefinition definition, NpcWorld world, string instanceId, NpcStartClass startClass, IReadOnlyList<NpcParamOverride> overrides, object body, IMovement movement, INpcLog log, string who)
        {
            var spawn = definition.NewSpawn();
            if (string.IsNullOrEmpty(instanceId) || world.Find(instanceId) != null)
            {
                if (!string.IsNullOrEmpty(instanceId)) log.Warning("Loreman: the NPC " + who + " has the instance id " + instanceId + ", which another NPC of the world has: it is given another one for this run (copied an object?).");
                instanceId = Guid.NewGuid().ToString("D");
            }
            spawn.Id = instanceId;
            spawn.TickClass = ClassFor(startClass, definition);
            spawn.UserData = body;
            spawn.Movement = movement;
            ApplyOverrides(definition, spawn, overrides, log, who);
            return spawn;
        }

        /// <summary>Gives the values of the overrides to the spawn, after the ones of the NPC. A variable that is gone, or has another type now, is told and passed over. Returns how many were applied.</summary>
        public static int ApplyOverrides(NpcDefinition definition, NpcSpawn spawn, IReadOnlyList<NpcParamOverride> overrides, INpcLog log, string who)
        {
            if (overrides == null) return 0;
            var program = definition.Program;
            var applied = 0;
            foreach (var item in overrides)
            {
                if (item == null) continue;
                var index = program.FindVariable(item.Key);
                if (index < 0)
                {
                    index = program.FindVariable(item.Name); // a copy of a project has other keys; the name still says
                    if (index >= 0) log.Warning("Loreman: the custom value of “" + item.Name + "” of the NPC " + who + " was found by name, not by key (is this a copy of the project?). Pick the parameter again to fix it.");
                }
                if (index < 0)
                {
                    log.Warning("Loreman: the NPC " + who + " customizes “" + item.Name + "”, and the brain of “" + definition.Program.Name + "” has no such variable now (removed or renamed in Loreman?). The custom value is ignored.");
                    continue;
                }
                var variable = program.Variable(index);
                if (variable.Type != item.Type)
                {
                    log.Warning("Loreman: the custom value of “" + item.Name + "” of the NPC " + who + " is a " + item.Type + ", and the variable is a " + variable.Type + " now. The custom value is ignored.");
                    continue;
                }
                if (!item.TryGetValue(out var value))
                {
                    log.Warning("Loreman: the custom value of “" + item.Name + "” of the NPC " + who + " cannot be used. It is ignored.");
                    continue;
                }
                spawn.SetKey(variable.Key, value);
                applied++;
            }
            return applied;
        }
    }
}
