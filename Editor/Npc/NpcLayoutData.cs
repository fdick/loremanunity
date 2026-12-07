using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Where the states of the NPCs are drawn in Loreman (<c>npc/layout.bin</c> of a build, Documentation~/BUILD_FORMAT.md, “NPC layout”): for each layout the place of every state by its stable key, and which
    /// layout each NPC has. Only the editor reads it (the Brain Monitor draws the graph by it); the game does not run on it.
    /// <code>
    /// "LNPL" · u8 version(1) · varint layouts × record(varint states × (i64 stateKey · f32 x · f32 y)) · varint NPCs × record(guid npcId · varint layout(ref))
    /// </code>
    /// Every record is prefixed by its length, so what a later version adds at the end of one is skipped.
    /// </summary>
    internal sealed class NpcLayoutData
    {
        public const byte SupportedVersion = 1;

        /// <summary>A part bigger than this is not read: a thousand NPCs of a thousand states each, all drawn differently, is smaller.</summary>
        public const int MaxBytes = 32 * 1024 * 1024;

        /// <summary>A place further from the middle of a canvas than this is nonsense (Loreman keeps a state within a million) and is left out.</summary>
        public const float MaxCoordinate = 2_000_000f;

        private static readonly byte[] Magic = { (byte)'L', (byte)'N', (byte)'P', (byte)'L' };
        private const int PlaceBytes = 16;

        private readonly List<Dictionary<long, Vector2>> _layouts;
        private readonly Dictionary<Guid, int> _npcs;

        private NpcLayoutData(List<Dictionary<long, Vector2>> layouts, Dictionary<Guid, int> npcs)
        {
            _layouts = layouts;
            _npcs = npcs;
        }

        public int LayoutCount => _layouts.Count;

        public int NpcCount => _npcs.Count;

        /// <summary>The places of the states of an NPC's program by their keys, or null when the layout does not know the NPC.</summary>
        public IReadOnlyDictionary<long, Vector2> Of(Guid npcId) => _npcs.TryGetValue(npcId, out var at) ? _layouts[at] : null;

        /// <summary>
        /// The layout to draw a program by: the one of the NPC when it has places for states of the program, else the one that has places for the most of them (an instance spawned from a
        /// program without an NPC). Null when no layout knows a single state of it (a brain written in code). <paramref name="found"/> is how many of the program's states it has.
        /// </summary>
        public IReadOnlyDictionary<long, Vector2> For(Guid npcId, BrainProgram program, out int found)
        {
            found = 0;
            if (program == null) return null;
            if (npcId != Guid.Empty && Of(npcId) is { } own)
            {
                found = Known(own, program);
                if (found > 0) return own;
            }
            Dictionary<long, Vector2> best = null;
            foreach (var layout in _layouts)
            {
                var n = Known(layout, program);
                if (n <= found) continue;
                found = n;
                best = layout;
                if (n == program.StateCount - 1) break;
            }
            return best;
        }

        private static int Known(IReadOnlyDictionary<long, Vector2> layout, BrainProgram program)
        {
            var n = 0;
            for (var i = 1; i < program.StateCount; i++)
                if (layout.ContainsKey(program.State(i).Key)) n++;
            return n;
        }

        /// <exception cref="DialogueFormatException">The data is not a layout, is damaged, or is of a newer version.</exception>
        public static NpcLayoutData Read(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length > MaxBytes) throw new DialogueFormatException("The NPC layout is too big to be one.");
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var r = new BinaryReader(stream, Encoding.UTF8))
                {
                    if (!BinaryFormat.ReadMagic(r, Magic)) throw new DialogueFormatException("This is not the NPC layout of a build.");
                    var version = r.ReadByte();
                    if (version < 1 || version > SupportedVersion)
                        throw new DialogueFormatException($"The NPC layout is of version {version}; this package reads version {SupportedVersion}. Update the package.");

                    var layouts = new List<Dictionary<long, Vector2>>();
                    for (var n = Count(r, 1, "layouts"); n > 0; n--)
                    {
                        var end = End(r);
                        var places = new Dictionary<long, Vector2>();
                        var states = BinaryFormat.ReadVarInt(r);
                        if (states < 0 || states > (end - stream.Position) / PlaceBytes) throw new DialogueFormatException("The NPC layout says it has more states than it can hold.");
                        for (var i = 0; i < states; i++)
                        {
                            var key = r.ReadInt64();
                            var x = r.ReadSingle();
                            var y = r.ReadSingle();
                            if (Usable(x) && Usable(y)) places[key] = new Vector2(x, y);
                        }
                        layouts.Add(places);
                        stream.Position = end;
                    }

                    var npcs = new Dictionary<Guid, int>();
                    for (var n = Count(r, 18, "NPCs"); n > 0; n--)
                    {
                        var end = End(r);
                        var bytes = r.ReadBytes(16);
                        if (bytes.Length != 16) throw new DialogueFormatException("The NPC layout ends too early.");
                        var layout = BinaryFormat.ReadVarInt(r) - 1;
                        if (layout < 0 || layout >= layouts.Count || stream.Position > end) throw new DialogueFormatException("An NPC of the layout has a layout that is not there.");
                        var id = new Guid(bytes);
                        if (!npcs.ContainsKey(id)) npcs[id] = layout;
                        stream.Position = end;
                    }
                    if (stream.Position != stream.Length) throw new DialogueFormatException("The NPC layout has bytes left over.");
                    return new NpcLayoutData(layouts, npcs);
                }
            }
            catch (IOException e) // the end came too early
            {
                throw new DialogueFormatException("The NPC layout ends too early or is damaged.", e);
            }
        }

        private static bool Usable(float v) => !float.IsNaN(v) && Mathf.Abs(v) <= MaxCoordinate;

        // a count may ask only for what the bytes that are left could hold
        private static int Count(BinaryReader r, int minBytes, string what)
        {
            var count = BinaryFormat.ReadVarInt(r);
            if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / minBytes) throw new DialogueFormatException("The NPC layout says it has more " + what + " than it can hold.");
            return count;
        }

        private static long End(BinaryReader r)
        {
            var length = BinaryFormat.ReadVarInt(r);
            if (length < 0 || length > r.BaseStream.Length - r.BaseStream.Position) throw new DialogueFormatException("The NPC layout ends too early.");
            return r.BaseStream.Position + length;
        }
    }
}
