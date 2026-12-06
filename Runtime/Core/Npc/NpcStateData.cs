using System;
using System.Globalization;
using System.Text;

namespace Loreman.Npc
{
    /// <summary>
    /// Turns an object of the game (a value of type <see cref="NpcValueType.Entity"/>) into an id a save can hold, and back. Without one, objects are not saved and are restored empty.
    /// The ids must mean the same thing in the next run of the game (a scene object by its path or id, an NPC by <see cref="NpcInstance.Id"/>).
    /// </summary>
    public interface INpcEntityResolver
    {
        /// <summary>The id of an object; false when it cannot be saved (the value is then restored empty).</summary>
        bool TryGetId(object entity, out string id);

        /// <summary>The object an id stands for, or null when there is none now (it was destroyed, the scene is not loaded yet).</summary>
        object Resolve(string id);
    }

    /// <summary>Reads the values an action wrote into its save (<see cref="NpcAction.Save"/>) back, in the order they were written.</summary>
    public static class NpcStateExtensions
    {
        public static bool TryReadBool(this INpcStateReader reader, out bool value)
        {
            if (reader.TryRead(out var v) && v.Type == NpcValueType.Bool)
            {
                value = v.AsBool;
                return true;
            }
            value = false;
            return false;
        }

        /// <summary>An Int or an Enum.</summary>
        public static bool TryReadInt(this INpcStateReader reader, out int value)
        {
            if (reader.TryRead(out var v) && (v.Type == NpcValueType.Int || v.Type == NpcValueType.Enum))
            {
                value = v.AsInt;
                return true;
            }
            value = 0;
            return false;
        }

        /// <summary>A Float, a Duration or an Int.</summary>
        public static bool TryReadFloat(this INpcStateReader reader, out float value)
        {
            if (reader.TryReadDouble(out var d))
            {
                value = (float)d;
                return true;
            }
            value = 0f;
            return false;
        }

        /// <summary>A Float, a Duration or an Int, with the precision it was saved with (write one with <c>NpcValue.Float(double)</c>).</summary>
        public static bool TryReadDouble(this INpcStateReader reader, out double value)
        {
            if (reader.TryRead(out var v) && NpcValueTypes.IsNumber(v.Type))
            {
                value = v.AsDouble;
                return true;
            }
            value = 0;
            return false;
        }

        public static bool TryReadText(this INpcStateReader reader, out string value)
        {
            if (reader.TryRead(out var v) && v.Type == NpcValueType.Text)
            {
                value = v.AsText;
                return true;
            }
            value = null;
            return false;
        }
    }

    /// <summary>The bytes of the data of an action: a type and a payload for each value. Binary, so a save holds it as base 64.</summary>
    internal sealed class NpcStateWriter : INpcStateWriter
    {
        /// <summary>Set in the type byte of a Float or a Duration that has 8 bytes (a double); without it 4 (a float).</summary>
        public const byte WideTag = 0x80;

        private readonly INpcEntityResolver _resolver;
        private readonly int _limit;
        private byte[] _bytes = new byte[64];
        private int _count;

        public NpcStateWriter(INpcEntityResolver resolver, int limit)
        {
            _resolver = resolver;
            _limit = limit;
        }

        /// <summary>The action wrote more than a save takes: nothing it wrote is kept.</summary>
        public bool Overflowed { get; private set; }

        public void Write(NpcValue value)
        {
            if (Overflowed) return;
            var type = value.Type;
            if (!NpcValueTypes.IsDefined(type))
            {
                Overflowed = true;
                return;
            }
            // a real number is a double, as the memory keeps it (the tag has the high bit then); a save of floats made before is read too
            Put(NpcValueTypes.IsReal(type) ? (byte)((byte)type | WideTag) : (byte)type);
            switch (type)
            {
                case NpcValueType.None: break;
                case NpcValueType.Bool: Put(value.AsBool ? (byte)1 : (byte)0); break;
                case NpcValueType.Int:
                case NpcValueType.Enum: PutInt(value.AsInt); break;
                case NpcValueType.Line: PutLong(value.AsLine.Id); break;
                case NpcValueType.Float:
                case NpcValueType.Duration: PutLong(BitConverter.DoubleToInt64Bits(value.AsDouble)); break;
                case NpcValueType.Text: PutText(value.AsText); break;
                case NpcValueType.Entity:
                    string id = null;
                    try
                    {
                        if (value.AsEntity != null && _resolver != null && !_resolver.TryGetId(value.AsEntity, out id)) id = null;
                    }
                    catch (Exception)
                    {
                        id = null; // the game's resolver must not stop a save
                    }
                    PutText(id ?? string.Empty);
                    break;
                case NpcValueType.Position:
                    var p = value.AsPosition;
                    PutInt(BitConverter.SingleToInt32Bits(p.X));
                    PutInt(BitConverter.SingleToInt32Bits(p.Y));
                    PutInt(BitConverter.SingleToInt32Bits(p.Z));
                    break;
                default:
                    foreach (var b in value.AsId.ToByteArray()) Put(b);
                    break;
            }
        }

        /// <summary>The data as base 64; empty when there is none, or too much was written.</summary>
        public string ToBase64() => Overflowed || _count == 0 ? string.Empty : Convert.ToBase64String(_bytes, 0, _count);

        private void Put(byte b)
        {
            if (Overflowed) return;
            if (_count >= _limit)
            {
                Overflowed = true;
                return;
            }
            if (_count == _bytes.Length) Array.Resize(ref _bytes, Math.Min(_bytes.Length * 2, _limit));
            _bytes[_count++] = b;
        }

        private void PutInt(int value)
        {
            for (var i = 0; i < 4; i++) Put((byte)(value >> (8 * i)));
        }

        private void PutLong(long value)
        {
            for (var i = 0; i < 8; i++) Put((byte)(value >> (8 * i)));
        }

        private void PutText(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            if (bytes.Length > _limit)
            {
                Overflowed = true;
                return;
            }
            PutInt(bytes.Length);
            foreach (var b in bytes) Put(b);
        }
    }

    /// <summary>Gives back what <see cref="NpcStateWriter"/> wrote. It never reads past the data and never asks for more memory than the data has.</summary>
    internal sealed class NpcStateReader : INpcStateReader
    {
        private readonly byte[] _bytes;
        private readonly INpcEntityResolver _resolver;
        private int _at;

        public NpcStateReader(byte[] bytes, INpcEntityResolver resolver)
        {
            _bytes = bytes;
            _resolver = resolver;
        }

        /// <summary>Something was unreadable: the data ended in the middle of a value, or held a type nobody knows.</summary>
        public bool Damaged { get; private set; }

        /// <summary>An object of the game could not be found again.</summary>
        public int Unresolved { get; private set; }

        public bool TryRead(out NpcValue value)
        {
            value = default;
            if (Damaged || _at >= _bytes.Length) return false;
            var tag = _bytes[_at++];
            var wide = (tag & NpcStateWriter.WideTag) != 0;
            var type = (NpcValueType)(tag & ~NpcStateWriter.WideTag);
            if (!NpcValueTypes.IsDefined(type) || (wide && !NpcValueTypes.IsReal(type))) return Fail();
            switch (type)
            {
                case NpcValueType.None: return true;
                case NpcValueType.Bool:
                    if (_at + 1 > _bytes.Length) return Fail();
                    value = NpcValue.Bool(_bytes[_at++] != 0);
                    return true;
                case NpcValueType.Int:
                    if (!GetInt(out var i)) return Fail();
                    value = NpcValue.Int(i);
                    return true;
                case NpcValueType.Enum:
                    if (!GetInt(out var e)) return Fail();
                    value = NpcValue.Enum(e);
                    return true;
                case NpcValueType.Line:
                    if (!GetLong(out var l)) return Fail();
                    value = NpcValue.Line(new Loreman.Dialogues.TextKey(l));
                    return true;
                case NpcValueType.Float:
                case NpcValueType.Duration:
                    double real;
                    if (wide)
                    {
                        if (!GetLong(out var wideBits)) return Fail();
                        real = BitConverter.Int64BitsToDouble(wideBits);
                    }
                    else
                    {
                        if (!GetInt(out var bits)) return Fail();
                        real = BitConverter.Int32BitsToSingle(bits);
                    }
                    value = type == NpcValueType.Float ? NpcValue.Float(real) : NpcValue.Duration(real);
                    return true;
                case NpcValueType.Text:
                    if (!GetText(out var text)) return Fail();
                    value = NpcValue.Text(text);
                    return true;
                case NpcValueType.Entity:
                    if (!GetText(out var id)) return Fail();
                    value = NpcValue.Entity(Resolve(id));
                    return true;
                case NpcValueType.Position:
                    if (!GetInt(out var x) || !GetInt(out var y) || !GetInt(out var z)) return Fail();
                    value = NpcValue.Position(BitConverter.Int32BitsToSingle(x), BitConverter.Int32BitsToSingle(y), BitConverter.Int32BitsToSingle(z));
                    return true;
                default:
                    if (_at + 16 > _bytes.Length) return Fail();
                    var guid = new byte[16];
                    Array.Copy(_bytes, _at, guid, 0, 16);
                    _at += 16;
                    value = NpcValue.Ref(type, new Guid(guid));
                    return true;
            }
        }

        private object Resolve(string id)
        {
            if (id.Length == 0) return null;
            object found = null;
            try
            {
                if (_resolver != null) found = _resolver.Resolve(id);
            }
            catch (Exception)
            {
                found = null; // the game's resolver must not stop a restore
            }
            if (found == null) Unresolved++;
            return found;
        }

        private bool Fail()
        {
            Damaged = true;
            return false;
        }

        private bool GetInt(out int value)
        {
            value = 0;
            if (_at + 4 > _bytes.Length) return false;
            for (var i = 0; i < 4; i++) value |= _bytes[_at++] << (8 * i);
            return true;
        }

        private bool GetLong(out long value)
        {
            value = 0;
            if (_at + 8 > _bytes.Length) return false;
            for (var i = 0; i < 8; i++) value |= (long)_bytes[_at++] << (8 * i);
            return true;
        }

        private bool GetText(out string text)
        {
            text = null;
            if (!GetInt(out var length) || length < 0 || length > _bytes.Length - _at) return false;
            text = Encoding.UTF8.GetString(_bytes, _at, length);
            _at += length;
            return true;
        }
    }

    /// <summary>Values as the text a save holds, and back. A value that cannot be read is not an exception: the caller reports it.</summary>
    internal static class NpcSaveValues
    {
        public static string Encode(NpcValue value, INpcEntityResolver resolver)
        {
            switch (value.Type)
            {
                case NpcValueType.None: return string.Empty;
                case NpcValueType.Bool: return value.AsBool ? "1" : "0";
                case NpcValueType.Int:
                case NpcValueType.Enum: return value.AsInt.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Line: return value.AsLine.Id.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Float:
                case NpcValueType.Duration: return value.AsDouble.ToString("R", CultureInfo.InvariantCulture);
                case NpcValueType.Text: return value.AsText;
                case NpcValueType.Position:
                    var p = value.AsPosition;
                    return p.X.ToString("R", CultureInfo.InvariantCulture) + ";" + p.Y.ToString("R", CultureInfo.InvariantCulture) + ";" + p.Z.ToString("R", CultureInfo.InvariantCulture);
                case NpcValueType.Entity:
                    try
                    {
                        return value.AsEntity != null && resolver != null && resolver.TryGetId(value.AsEntity, out var id) && id != null ? id : string.Empty;
                    }
                    catch (Exception)
                    {
                        return string.Empty; // the game's resolver must not stop a save
                    }
                default: return value.AsId.ToString("D");
            }
        }

        /// <param name="unresolved">An object that could not be found again: <paramref name="value"/> is an empty value of the type.</param>
        public static bool TryDecode(int type, string text, INpcEntityResolver resolver, out NpcValue value, out bool unresolved)
        {
            value = default;
            unresolved = false;
            if (type < 0 || type > (int)NpcValueType.Position) return false;
            var t = (NpcValueType)type;
            text = text ?? string.Empty;
            switch (t)
            {
                case NpcValueType.None:
                    return true;
                case NpcValueType.Bool:
                    if (text == "1" || text == "true") value = NpcValue.Bool(true);
                    else if (text == "0" || text == "false") value = NpcValue.Bool(false);
                    else return false;
                    return true;
                case NpcValueType.Int:
                case NpcValueType.Enum:
                    if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) || n < int.MinValue || n > int.MaxValue) return false;
                    value = t == NpcValueType.Int ? NpcValue.Int((int)n) : NpcValue.Enum((int)n);
                    return true;
                case NpcValueType.Line:
                    if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var key)) return false;
                    value = NpcValue.Line(new Loreman.Dialogues.TextKey(key));
                    return true;
                case NpcValueType.Float:
                case NpcValueType.Duration:
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real)) return false;
                    value = t == NpcValueType.Float ? NpcValue.Float(real) : NpcValue.Duration(real);
                    return true;
                case NpcValueType.Text:
                    value = NpcValue.Text(text);
                    return true;
                case NpcValueType.Position:
                    var parts = text.Split(';');
                    if (parts.Length != 3 || !TryFloat(parts[0], out var x) || !TryFloat(parts[1], out var y) || !TryFloat(parts[2], out var z)) return false;
                    value = NpcValue.Position(x, y, z);
                    return true;
                case NpcValueType.Entity:
                    object found = null;
                    if (text.Length > 0)
                    {
                        try
                        {
                            if (resolver != null) found = resolver.Resolve(text);
                        }
                        catch (Exception)
                        {
                            found = null; // the game's resolver must not stop a restore
                        }
                        unresolved = found == null;
                    }
                    value = NpcValue.Entity(found);
                    return true;
                default: // a reference
                    if (text.Length == 0)
                    {
                        value = NpcValue.Zero(t);
                        return true;
                    }
                    if (!Guid.TryParse(text, out var id)) return false;
                    value = NpcValue.Ref(t, id);
                    return true;
            }
        }

        private static bool TryFloat(string text, out float value)
        {
            value = 0f;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return false;
            value = (float)d;
            return true;
        }

        /// <summary>The saved value as the type the variable has now: the same type, or a number to another number type. False when it does not fit.</summary>
        public static bool TryAdapt(NpcValue saved, NpcValueType target, out NpcValue result)
        {
            result = default;
            if (saved.Type == target)
            {
                result = saved;
                return true;
            }
            if (!NpcValueTypes.IsNumber(saved.Type) || !NpcValueTypes.IsNumber(target)) return false;
            if (target == NpcValueType.Int)
            {
                var d = saved.AsDouble;
                if (double.IsNaN(d) || d < int.MinValue || d > int.MaxValue) return false;
                result = NpcValue.Int((int)d);
                return true;
            }
            result = NpcValueTypes.Convert(saved, target);
            return true;
        }

        /// <summary>A number from a file that must be a time: not negative, not NaN, not infinite, not absurd.</summary>
        public static double Seconds(double value) => double.IsNaN(value) || double.IsInfinity(value) || value < 0 ? 0 : Math.Min(value, 1e9);

        public static bool TryDecodeBlob(string data, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrEmpty(data)) return true;
            // a bound on what base 64 may ask for: the data of an action is small
            if (data.Length > (NpcSaveLimits.ActionDataBytes / 3 + 2) * 4) return false;
            try
            {
                bytes = Convert.FromBase64String(data);
                return bytes.Length <= NpcSaveLimits.ActionDataBytes;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
