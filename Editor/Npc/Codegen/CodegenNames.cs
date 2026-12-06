using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Loreman.Dialogues;
using Loreman.Npc;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Names and literals of the generated code: valid C#, the same text for the same input.</summary>
    public static class CodegenNames
    {
        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum",
            "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long",
            "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof",
            "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void",
            "volatile", "while",
        };

        /// <summary>What a member of a class that derives from <see cref="NpcAction"/> or <see cref="NpcQuery"/> must not be called, as it would hide or clash with something.</summary>
        public static readonly HashSet<string> ReservedMembers = new HashSet<string>(StringComparer.Ordinal)
        {
            "Args", "Outcomes", "Succeed", "OnEnter", "OnTick", "OnExit", "OnSuspend", "OnResume", "Save", "Load", "Answer", "TryAnswer", "TypeId", "EventId", "Write",
            "ToString", "Equals", "GetHashCode", "GetType", "Finalize", "MemberwiseClone", "ReferenceEquals",
        };

        public static bool IsKeyword(string name) => Keywords.Contains(name);

        private static bool IsStart(char c) => char.IsLetter(c) || c == '_';

        private static bool IsPart(char c) => IsStart(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber;

        /// <summary>The rule of the server for the names of declarations and parameters: <c>[\p{L}_][\p{L}\p{Nd}_]*</c>, and not a keyword of C# when <paramref name="allowKeyword"/> is false.</summary>
        public static bool IsIdentifier(string name, bool allowKeyword = false)
        {
            if (string.IsNullOrEmpty(name) || !IsStart(name[0])) return false;
            foreach (var c in name)
                if (!IsPart(c)) return false;
            return allowKeyword || !Keywords.Contains(name);
        }

        /// <summary>A name made of letters, digits and underscores that does not begin with a digit.</summary>
        public static string Identifier(string name)
        {
            if (string.IsNullOrEmpty(name)) return "_";
            var text = new StringBuilder(name.Length + 1);
            foreach (var c in name) text.Append(IsPart(c) ? c : '_');
            if (!IsStart(text[0])) text.Insert(0, '_');
            return text.ToString();
        }

        /// <summary>The characters C# ends a line at (a comment ends there, and so does a string that is not escaped).</summary>
        public static bool IsLineBreak(char c) => c == 0x0A || c == 0x0D || c == 0x85 || c == 0x2028 || c == 0x2029;

        /// <summary>The text on one line: every line terminator of C# is a space. All the text that goes into a comment passes here, so a name cannot start a line of code.</summary>
        public static string OneLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var line = new StringBuilder(text.Length);
            foreach (var c in text) line.Append(IsLineBreak(c) ? ' ' : c);
            return line.ToString();
        }

        /// <summary>The names for the arguments of a constructor that takes what the properties hold: the property in small letters, never the name of a property (or of another argument), a keyword with an @.</summary>
        public static List<string> ArgumentNames(IReadOnlyList<string> members)
        {
            var taken = new HashSet<string>(members, StringComparer.Ordinal); // the properties, and then the arguments chosen
            var result = new List<string>();
            foreach (var member in members)
            {
                var raw = Identifier(member);
                raw = char.ToLowerInvariant(raw[0]) + raw.Substring(1);
                var name = raw;
                for (var n = 1; taken.Contains(name); n++) name = raw + "Value" + (n == 1 ? string.Empty : n.ToString(CultureInfo.InvariantCulture));
                taken.Add(name);
                result.Add(Keywords.Contains(name) ? "@" + name : name);
            }
            return result;
        }

        /// <summary>The name of a property or a type: the first letter is a capital.</summary>
        public static string Member(string name)
        {
            var id = Identifier(name);
            return char.ToUpperInvariant(id[0]) + id.Substring(1);
        }

        /// <summary>The name of an argument or a local: the first letter is small, and a keyword gets an @.</summary>
        public static string Local(string name)
        {
            var id = Identifier(name);
            id = char.ToLowerInvariant(id[0]) + id.Substring(1);
            return Keywords.Contains(id) ? "@" + id : id;
        }

        /// <summary>The start of the names of the classes of a declaration: the name without the word the class ends with (<c>SleepAction</c> → <c>Sleep</c>).</summary>
        public static string Stem(string codeName, string suffix)
        {
            var id = Member(codeName);
            return id.Length > suffix.Length && id.EndsWith(suffix, StringComparison.Ordinal) ? id.Substring(0, id.Length - suffix.Length) : id;
        }

        /// <summary>The wanted name when it is free, else with a number after it (2, 3, ...). The name taken is added to <paramref name="taken"/>.</summary>
        public static string Unique(string wanted, ISet<string> taken)
        {
            var name = wanted;
            for (var n = 2; taken.Contains(name); n++) name = wanted + n.ToString(CultureInfo.InvariantCulture);
            taken.Add(name);
            return name;
        }

        /// <summary>The type a value of this type has in the generated code.</summary>
        public static string CsType(NpcValueType type)
        {
            switch (type)
            {
                case NpcValueType.Bool: return "bool";
                case NpcValueType.Int:
                case NpcValueType.Enum: return "int";
                case NpcValueType.Float:
                case NpcValueType.Duration: return "float";
                case NpcValueType.Text: return "string";
                case NpcValueType.Line: return "TextKey";
                case NpcValueType.Marker: return "NpcMarkerId";
                case NpcValueType.Npc:
                case NpcValueType.Item:
                case NpcValueType.Quest:
                case NpcValueType.QuestChain:
                case NpcValueType.Dialogue:
                case NpcValueType.Speaker: return "Guid";
                case NpcValueType.Entity: return "object";
                case NpcValueType.Position: return "NpcPosition";
                default: return "NpcValue";
            }
        }

        /// <summary>How an argument of an action is read: <c>Args.Float(1)</c>.</summary>
        public static string ReadArgument(NpcValueType type, int index)
        {
            var i = index.ToString(CultureInfo.InvariantCulture);
            switch (type)
            {
                case NpcValueType.Bool: return "Args.Bool(" + i + ")";
                case NpcValueType.Int:
                case NpcValueType.Enum: return "Args.Int(" + i + ")";
                case NpcValueType.Float:
                case NpcValueType.Duration: return "Args.Float(" + i + ")";
                case NpcValueType.Text: return "Args.Text(" + i + ")";
                case NpcValueType.Line: return "Args.Line(" + i + ")";
                case NpcValueType.Marker: return "Args.Marker(" + i + ")";
                case NpcValueType.Npc:
                case NpcValueType.Item:
                case NpcValueType.Quest:
                case NpcValueType.QuestChain:
                case NpcValueType.Dialogue:
                case NpcValueType.Speaker: return "Args.Id(" + i + ")";
                case NpcValueType.Entity: return "Args.Entity(" + i + ")";
                case NpcValueType.Position: return "Args.Position(" + i + ")";
                default: return "Args.Get(" + i + ")";
            }
        }

        /// <summary>How a value of C# in <paramref name="variable"/> becomes an <see cref="NpcValue"/>.</summary>
        public static string MakeValue(NpcValueType type, string variable)
        {
            switch (type)
            {
                case NpcValueType.Bool: return "NpcValue.Bool(" + variable + ")";
                case NpcValueType.Int: return "NpcValue.Int(" + variable + ")";
                case NpcValueType.Enum: return "NpcValue.Enum(" + variable + ")";
                case NpcValueType.Float: return "NpcValue.Float(" + variable + ")";
                case NpcValueType.Duration: return "NpcValue.Duration(" + variable + ")";
                case NpcValueType.Text: return "NpcValue.Text(" + variable + ")";
                case NpcValueType.Line: return "NpcValue.Line(" + variable + ")";
                case NpcValueType.Marker: return "NpcValue.Marker(" + variable + ".Id)";
                case NpcValueType.Npc: return "NpcValue.Npc(" + variable + ")";
                case NpcValueType.Item: return "NpcValue.Item(" + variable + ")";
                case NpcValueType.Quest: return "NpcValue.Quest(" + variable + ")";
                case NpcValueType.QuestChain: return "NpcValue.QuestChain(" + variable + ")";
                case NpcValueType.Dialogue: return "NpcValue.Dialogue(" + variable + ")";
                case NpcValueType.Speaker: return "NpcValue.Speaker(" + variable + ")";
                case NpcValueType.Entity: return "NpcValue.Entity(" + variable + ")";
                case NpcValueType.Position: return "NpcValue.Position(" + variable + ")";
                default: return variable;
            }
        }

        /// <summary>A literal for the default of a field of an event, or null when there is none that fits (then the argument has no default in C#).</summary>
        public static string DefaultLiteral(NpcParam field)
        {
            if (field.IsRequired) return null;
            var value = field.Default;
            switch (field.Type)
            {
                case NpcValueType.Bool: return value.AsBool ? "true" : "false";
                case NpcValueType.Int:
                case NpcValueType.Enum: return value.AsInt.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Float:
                case NpcValueType.Duration:
                    var number = value.AsFloat;
                    return float.IsNaN(number) || float.IsInfinity(number) ? null : number.ToString("R", CultureInfo.InvariantCulture) + "f";
                case NpcValueType.Text: return Quote(value.AsText);
                case NpcValueType.Line: return value.AsLine.IsNone ? "default" : null;
                case NpcValueType.Marker:
                case NpcValueType.Npc:
                case NpcValueType.Item:
                case NpcValueType.Quest:
                case NpcValueType.QuestChain:
                case NpcValueType.Dialogue:
                case NpcValueType.Speaker: return value.AsId == Guid.Empty ? "default" : null;
                case NpcValueType.Entity:
                case NpcValueType.Position: return "default";
                default: return null;
            }
        }

        /// <summary>A C# string literal.</summary>
        public static string Quote(string text)
        {
            var literal = new StringBuilder("\"");
            foreach (var c in text ?? string.Empty)
            {
                switch (c)
                {
                    case '\\': literal.Append("\\\\"); break;
                    case '"': literal.Append("\\\""); break;
                    case '\n': literal.Append("\\n"); break;
                    case '\r': literal.Append("\\r"); break;
                    case '\t': literal.Append("\\t"); break;
                    default:
                        if (c < ' ' || IsLineBreak(c)) literal.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else literal.Append(c);
                        break;
                }
            }
            return literal.Append('"').ToString();
        }

        /// <summary>What goes into an XML comment.</summary>
        public static string Xml(string text) => OneLine(text).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        /// <summary>The signature as a hex literal.</summary>
        public static string Hex(long number) => "0x" + number.ToString("X16", CultureInfo.InvariantCulture) + "L";

        /// <summary>A short code of a text: it tells a file that was not changed from one that was.</summary>
        public static string Fingerprint(string text)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes((text ?? string.Empty).Replace("\r\n", "\n")));
                var hex = new StringBuilder();
                for (var i = 0; i < 8; i++) hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }
    }
}
