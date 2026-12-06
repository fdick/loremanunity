using System;
using Loreman.Dialogues;

namespace Loreman.Npc
{
    /// <summary>
    /// A marker of the project: a place or an object of the scene that Loreman names. The code generator makes one for each declared marker (<c>NpcMemory.Markers.Gate</c>);
    /// an action that is given a marker reads it with <see cref="NpcArgs.Marker"/> and the game finds the object it stands for.
    /// </summary>
    public readonly struct NpcMarkerId : IEquatable<NpcMarkerId>
    {
        public NpcMarkerId(Guid id)
        {
            Id = id;
        }

        /// <summary>The id of the marker in Loreman. It does not change when the marker is renamed.</summary>
        public Guid Id { get; }

        public bool IsNone => Id == Guid.Empty;

        public static implicit operator Guid(NpcMarkerId marker) => marker.Id;

        public static implicit operator NpcValue(NpcMarkerId marker) => NpcValue.Marker(marker.Id);

        public bool Equals(NpcMarkerId other) => Id == other.Id;
        public override bool Equals(object obj) => obj is NpcMarkerId other && Equals(other);
        public override int GetHashCode() => Id.GetHashCode();
        public static bool operator ==(NpcMarkerId a, NpcMarkerId b) => a.Id == b.Id;
        public static bool operator !=(NpcMarkerId a, NpcMarkerId b) => a.Id != b.Id;
        public override string ToString() => Id.ToString("D");
    }

    /// <summary>
    /// A variable of a brain, of the memory of an NPC or of the world, with its type in C#: the code generator makes one for each (<c>NpcMemory.Vars.Hunger</c>), so
    /// <c>npc.Get(NpcMemory.Vars.Hunger)</c> is a <c>float</c>. It holds the stable key of the variable, so a rename in Loreman does not break it.
    /// </summary>
    /// <typeparam name="T">bool, int (Int and Enum), float (Float and Duration), string, <see cref="Guid"/> (a reference), <see cref="NpcMarkerId"/>, <see cref="TextKey"/>, object (Entity), <see cref="NpcPosition"/>, or <see cref="NpcValue"/> for any.</typeparam>
    public readonly struct NpcVarKey<T>
    {
        public NpcVarKey(long key, string name, NpcValueType type)
        {
            Key = key;
            Name = name;
            Type = type;
        }

        /// <summary>The key of the variable (<see cref="BrainVariable.Key"/>).</summary>
        public long Key { get; }

        public string Name { get; }

        public NpcValueType Type { get; }

        public override string ToString() => Name + " : " + Type;
    }

    /// <summary>Reads and writes memory by typed keys.</summary>
    public static class NpcVariableExtensions
    {
        /// <summary>The value of a parameter or a variable of the instance, or of a variable of the world (also when the brain of the instance does not use it).</summary>
        public static T Get<T>(this NpcInstance npc, NpcVarKey<T> key)
        {
            if (npc == null) throw new ArgumentNullException(nameof(npc));
            return NpcCodec<T>.Read(Value(npc, key));
        }

        /// <summary>False when the brain of the instance has no such variable (and it is not one of the world).</summary>
        public static bool TryGet<T>(this NpcInstance npc, NpcVarKey<T> key, out T value)
        {
            if (npc == null) throw new ArgumentNullException(nameof(npc));
            var index = npc.Program.FindVariable(key.Key);
            NpcValue found;
            if (index >= 0) found = npc.Read(index);
            else if (!npc.World.TryGetSharedValue(key.Key, out found))
            {
                value = default;
                return false;
            }
            value = NpcCodec<T>.Read(found);
            return true;
        }

        public static void Set<T>(this NpcInstance npc, NpcVarKey<T> key, T value)
        {
            if (npc == null) throw new ArgumentNullException(nameof(npc));
            var made = NpcCodec<T>.Make(key.Type, value);
            var index = npc.Program.FindVariable(key.Key);
            if (index >= 0) npc.Write(index, made);
            else if (!npc.World.TrySetSharedValue(key.Key, made))
                throw new ArgumentException("The brain “" + npc.Program.Name + "” has no variable " + key.Name + ".", nameof(key));
        }

        /// <summary>A variable of the world (<c>NpcMemory.Shared</c>): <c>default</c> when no brain spawned here has it and it was never set.</summary>
        public static T Get<T>(this NpcWorld world, NpcVarKey<T> key)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            return world.TryGetSharedValue(key.Key, out var value) ? NpcCodec<T>.Read(value) : default;
        }

        public static void Set<T>(this NpcWorld world, NpcVarKey<T> key, T value)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (!world.TrySetSharedValue(key.Key, NpcCodec<T>.Make(key.Type, value)))
                throw new ArgumentException("No brain of this world has the variable " + key.Name + " yet: spawn one that does first.", nameof(key));
        }

        private static NpcValue Value<T>(NpcInstance npc, NpcVarKey<T> key)
        {
            var index = npc.Program.FindVariable(key.Key);
            if (index >= 0) return npc.Read(index);
            if (npc.World.TryGetSharedValue(key.Key, out var shared)) return shared;
            throw new ArgumentException("The brain “" + npc.Program.Name + "” has no variable " + key.Name + ".", nameof(key));
        }
    }

    /// <summary>How a value of C# goes into and out of an <see cref="NpcValue"/>. No reflection and no boxing: the checks on the type are made once for each T.</summary>
    internal static class NpcCodec<T>
    {
        public static readonly Func<NpcValue, T> Read;
        public static readonly Func<NpcValueType, T, NpcValue> Make;

        static NpcCodec()
        {
            if (typeof(T) == typeof(bool))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, bool>)(v => v.AsBool);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, bool, NpcValue>)((t, x) => NpcValue.Bool(x));
            }
            else if (typeof(T) == typeof(int))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, int>)(v => v.AsInt);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, int, NpcValue>)((t, x) => t == NpcValueType.Enum ? NpcValue.Enum(x) : NpcValue.Int(x));
            }
            else if (typeof(T) == typeof(float))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, float>)(v => v.AsFloat);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, float, NpcValue>)((t, x) => t == NpcValueType.Duration ? NpcValue.Duration(x) : NpcValue.Float(x));
            }
            else if (typeof(T) == typeof(string))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, string>)(v => v.AsText);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, string, NpcValue>)((t, x) => NpcValue.Text(x));
            }
            else if (typeof(T) == typeof(Guid))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, Guid>)(v => v.AsId);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, Guid, NpcValue>)((t, x) => NpcValue.Ref(t, x));
            }
            else if (typeof(T) == typeof(NpcMarkerId))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, NpcMarkerId>)(v => new NpcMarkerId(v.AsId));
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, NpcMarkerId, NpcValue>)((t, x) => NpcValue.Marker(x.Id));
            }
            else if (typeof(T) == typeof(TextKey))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, TextKey>)(v => v.AsLine);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, TextKey, NpcValue>)((t, x) => NpcValue.Line(x));
            }
            else if (typeof(T) == typeof(object))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, object>)(v => v.AsEntity);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, object, NpcValue>)((t, x) => NpcValue.Entity(x));
            }
            else if (typeof(T) == typeof(NpcPosition))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, NpcPosition>)(v => v.AsPosition);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, NpcPosition, NpcValue>)((t, x) => NpcValue.Position(x));
            }
            else if (typeof(T) == typeof(NpcValue))
            {
                Read = (Func<NpcValue, T>)(object)(Func<NpcValue, NpcValue>)(v => v);
                Make = (Func<NpcValueType, T, NpcValue>)(object)(Func<NpcValueType, NpcValue, NpcValue>)((t, x) => x);
            }
            else
            {
                Read = v => throw new NotSupportedException("A variable key of " + typeof(T) + " is not supported.");
                Make = (t, x) => throw new NotSupportedException("A variable key of " + typeof(T) + " is not supported.");
            }
        }
    }
}
