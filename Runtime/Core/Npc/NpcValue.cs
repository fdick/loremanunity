using System;
using System.Globalization;
using Loreman.Dialogues;

namespace Loreman.Npc
{
    /// <summary>The types of memory, parameters, arguments and event fields. <see cref="Entity"/> and <see cref="Position"/> have no value in Loreman: only the game gives one.</summary>
    public enum NpcValueType : byte
    {
        /// <summary>No type: nothing, or (a parameter of a built-in action) any type.</summary>
        None = 0,
        Bool = 1,
        Int = 2,
        Float = 3,

        /// <summary>Seconds.</summary>
        Duration = 4,

        /// <summary>Text that is not translated.</summary>
        Text = 5,

        /// <summary>A translated line: the number of its text in a string table.</summary>
        Line = 6,

        /// <summary>The number of an option.</summary>
        Enum = 7,

        // references to things of the Loreman project, by id
        Npc = 8,
        Item = 9,
        Quest = 10,
        QuestChain = 11,
        Dialogue = 12,
        Speaker = 13,
        Marker = 14,

        /// <summary>An object of the game.</summary>
        Entity = 15,

        Position = 16,
    }

    /// <summary>A point of the world. The core knows nothing about Unity, so it has its own.</summary>
    [Serializable]
    public struct NpcPosition : IEquatable<NpcPosition>
    {
        public float X;
        public float Y;
        public float Z;

        public NpcPosition(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(NpcPosition other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is NpcPosition other && Equals(other);
        public override int GetHashCode() => (X.GetHashCode() * 397 ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode();
        public override string ToString() => "(" + X.ToString(CultureInfo.InvariantCulture) + ", " + Y.ToString(CultureInfo.InvariantCulture) + ", " + Z.ToString(CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>
    /// A value of any <see cref="NpcValueType"/>, passed around without boxing. <c>default</c> is "no value"; <see cref="Zero"/> gives the empty value of a type.
    /// </summary>
    public readonly struct NpcValue : IEquatable<NpcValue>
    {
        // one field per storage kind: the memory of an instance keeps each kind in an array of its own
        internal readonly long Number;
        internal readonly Guid Reference;
        internal readonly object Target;
        internal readonly NpcPosition Point;

        internal NpcValue(NpcValueType type, long number, Guid reference, object target, NpcPosition point)
        {
            Type = type;
            Number = number;
            Reference = reference;
            Target = target;
            Point = point;
        }

        private NpcValue(NpcValueType type, long number) : this(type, number, default, null, default) { }

        public NpcValueType Type { get; }

        public static NpcValue Bool(bool value) => new NpcValue(NpcValueType.Bool, value ? 1 : 0);
        public static NpcValue Int(int value) => new NpcValue(NpcValueType.Int, value);
        public static NpcValue Float(float value) => new NpcValue(NpcValueType.Float, BitConverter.DoubleToInt64Bits(value));
        public static NpcValue Duration(float seconds) => new NpcValue(NpcValueType.Duration, BitConverter.DoubleToInt64Bits(seconds));

        /// <summary>A Float with the precision the memory keeps (a variable that was added to is a double: a save gives it back as one).</summary>
        public static NpcValue Float(double value) => new NpcValue(NpcValueType.Float, BitConverter.DoubleToInt64Bits(value));
        public static NpcValue Duration(double seconds) => new NpcValue(NpcValueType.Duration, BitConverter.DoubleToInt64Bits(seconds));
        public static NpcValue Text(string value) => new NpcValue(NpcValueType.Text, 0, default, value ?? string.Empty, default);
        public static NpcValue Line(TextKey key) => new NpcValue(NpcValueType.Line, key.Id);
        public static NpcValue Enum(int option) => new NpcValue(NpcValueType.Enum, option);
        public static NpcValue Npc(Guid id) => Ref(NpcValueType.Npc, id);
        public static NpcValue Item(Guid id) => Ref(NpcValueType.Item, id);
        public static NpcValue Quest(Guid id) => Ref(NpcValueType.Quest, id);
        public static NpcValue QuestChain(Guid id) => Ref(NpcValueType.QuestChain, id);
        public static NpcValue Dialogue(Guid id) => Ref(NpcValueType.Dialogue, id);
        public static NpcValue Speaker(Guid id) => Ref(NpcValueType.Speaker, id);
        public static NpcValue Marker(Guid id) => Ref(NpcValueType.Marker, id);
        public static NpcValue Entity(object value) => new NpcValue(NpcValueType.Entity, 0, default, value, default);
        public static NpcValue Position(NpcPosition value) => new NpcValue(NpcValueType.Position, 0, default, null, value);
        public static NpcValue Position(float x, float y, float z) => Position(new NpcPosition(x, y, z));

        public static NpcValue Ref(NpcValueType type, Guid id)
        {
            if (!NpcValueTypes.IsReference(type)) throw new ArgumentException(type + " is not a reference type.", nameof(type));
            return new NpcValue(type, 0, id, null, default);
        }

        /// <summary>The empty value of a type: false, 0, "", no reference, no object.</summary>
        public static NpcValue Zero(NpcValueType type)
        {
            if (type == NpcValueType.Float || type == NpcValueType.Duration) return new NpcValue(type, BitConverter.DoubleToInt64Bits(0));
            if (type == NpcValueType.Text) return Text(string.Empty);
            return new NpcValue(type, 0);
        }

        public static implicit operator NpcValue(bool value) => Bool(value);
        public static implicit operator NpcValue(int value) => Int(value);
        public static implicit operator NpcValue(float value) => Float(value);
        public static implicit operator NpcValue(string value) => Text(value);
        public static implicit operator NpcValue(NpcPosition value) => Position(value);

        public bool IsNone => Type == NpcValueType.None;

        public bool AsBool => Type == NpcValueType.Bool && Number != 0;

        /// <summary>Int, Enum, or a Float / Duration cut to a whole number.</summary>
        public int AsInt => NpcValueTypes.IsReal(Type) ? (int)BitConverter.Int64BitsToDouble(Number) : (int)Number;

        public float AsFloat => (float)AsDouble;

        internal double AsDouble => NpcValueTypes.IsReal(Type) ? BitConverter.Int64BitsToDouble(Number) : Number;

        public string AsText => Target as string ?? string.Empty;

        public TextKey AsLine => Type == NpcValueType.Line ? new TextKey(Number) : TextKey.None;

        /// <summary>The id of a reference (a quest, an item, a marker, ...); empty for other types.</summary>
        public Guid AsId => Reference;

        /// <summary>The object of an <see cref="NpcValueType.Entity"/>.</summary>
        public object AsEntity => Type == NpcValueType.Entity ? Target : null;

        public NpcPosition AsPosition => Point;

        public bool Equals(NpcValue other)
        {
            if (Type != other.Type || Number != other.Number || Reference != other.Reference || !Point.Equals(other.Point)) return false;
            if (Type == NpcValueType.Text) return string.Equals(AsText, other.AsText, StringComparison.Ordinal);
            return ReferenceEquals(Target, other.Target) || (Target != null && Target.Equals(other.Target));
        }

        public override bool Equals(object obj) => obj is NpcValue other && Equals(other);

        public override int GetHashCode() => ((int)Type * 397 ^ Number.GetHashCode()) * 397 ^ Reference.GetHashCode() ^ (Target != null ? Target.GetHashCode() : 0) ^ Point.GetHashCode();

        public override string ToString()
        {
            switch (Type)
            {
                case NpcValueType.None: return "none";
                case NpcValueType.Bool: return AsBool ? "true" : "false";
                case NpcValueType.Int:
                case NpcValueType.Enum:
                case NpcValueType.Line: return Number.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Float:
                case NpcValueType.Duration: return AsDouble.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Text: return "\"" + AsText + "\"";
                case NpcValueType.Entity: return Target?.ToString() ?? "no object";
                case NpcValueType.Position: return Point.ToString();
                default: return Type + " " + Reference.ToString("D");
            }
        }
    }

    /// <summary>What the types allow: the one place that knows which values fit where.</summary>
    internal static class NpcValueTypes
    {
        public static bool IsDefined(NpcValueType type) => type <= NpcValueType.Position;

        public static bool IsReal(NpcValueType type) => type == NpcValueType.Float || type == NpcValueType.Duration;

        public static bool IsNumber(NpcValueType type) => type == NpcValueType.Int || IsReal(type);

        public static bool IsReference(NpcValueType type) => type >= NpcValueType.Npc && type <= NpcValueType.Marker;

        /// <summary>A value of <paramref name="value"/> may be put where <paramref name="target"/> is expected. An Int fits a Float; a Float does not fit an Int.</summary>
        public static bool Fits(NpcValueType target, NpcValueType value) => target == value || (IsReal(target) && IsNumber(value));

        public static bool Comparable(NpcValueType a, NpcValueType b) => a == b || (IsNumber(a) && IsNumber(b));

        public static bool Ordered(NpcValueType type) => IsNumber(type) || type == NpcValueType.Enum;

        /// <summary>The value as the type of the place it goes to.</summary>
        public static NpcValue Convert(NpcValue value, NpcValueType target)
        {
            if (value.Type == target || target == NpcValueType.None) return value;
            if (IsReal(target) && IsNumber(value.Type)) return new NpcValue(target, BitConverter.DoubleToInt64Bits(value.AsDouble), default, null, default);
            throw new ArgumentException("A value of type " + value.Type + " does not fit " + target + ".");
        }
    }
}
