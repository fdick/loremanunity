using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Loreman.Dialogues;

namespace Loreman.Quests
{
    /// <summary>
    /// Reads <c>quests/quests.bin</c> of a build into <see cref="QuestsData"/>. The layout is in Documentation~/BUILD_FORMAT.md. A quest is prefixed by its length,
    /// so fields a later version adds at the end of a quest are skipped.
    /// </summary>
    public static class QuestsReader
    {
        public const byte SupportedVersion = 1;

        private static readonly byte[] Magic = { (byte)'L', (byte)'Q', (byte)'S', (byte)'T' };

        private const int FlagOptional = 1;
        private const int FlagJoinAny = 2;
        private const int FlagManualStart = 4;

        // The smallest sizes: the limits keep a damaged count from asking for a huge list.
        private const int MinChainBytes = 34;
        private const int MinQuestBytes = 35;
        private const int MinLinkBytes = 3;

        public static QuestsData Read(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    var quests = ReadAll(reader, data.Length);
                    if (stream.Position != stream.Length) throw new DialogueFormatException("The quest data has bytes left over.");
                    return quests;
                }
            }
            catch (IOException e) // the end came too early, or the length of a string is nonsense
            {
                throw new DialogueFormatException("The quest data ends too early or is damaged.", e);
            }
            catch (FormatException e)
            {
                throw new DialogueFormatException("The quest data is damaged.", e);
            }
        }

        private static int Count(BinaryReader r, int length, int minBytes, string what)
        {
            var count = BinaryFormat.ReadVarInt(r);
            if (count < 0 || count > length / minBytes) throw new DialogueFormatException("The quest data says it has more " + what + " than it can hold.");
            return count;
        }

        private static Guid ReadGuid(BinaryReader r)
        {
            var bytes = r.ReadBytes(16);
            if (bytes.Length != 16) throw new DialogueFormatException("The quest data ends too early.");
            return new Guid(bytes);
        }

        private static QuestsData ReadAll(BinaryReader r, int length)
        {
            if (!BinaryFormat.ReadMagic(r, Magic)) throw new DialogueFormatException("This is not the catalog of the quests of a build.");
            var version = r.ReadByte();
            if (version < 1 || version > SupportedVersion)
                throw new DialogueFormatException($"The quest data is of version {version}; this package reads version {SupportedVersion}. Update the package or build the project again.");

            var chains = new QuestChainData[Count(r, length, MinChainBytes, "chains")];
            for (var i = 0; i < chains.Length; i++) chains[i] = ReadChain(r, length);
            return new QuestsData(chains);
        }

        private static QuestChainData ReadChain(BinaryReader r, int length)
        {
            var id = ReadGuid(r);
            var name = new TextKey(r.ReadInt64());
            var description = new TextKey(r.ReadInt64());

            var quests = new QuestData[Count(r, length, MinQuestBytes, "quests")];
            var seen = new HashSet<Guid>();
            for (var i = 0; i < quests.Length; i++)
            {
                quests[i] = ReadQuest(r, length);
                if (!seen.Add(quests[i].Id)) throw new DialogueFormatException("A quest appears twice in a chain.");
            }

            var links = new QuestLinkData[Count(r, length, MinLinkBytes, "links")];
            for (var i = 0; i < links.Length; i++)
            {
                var from = BinaryFormat.ReadVarInt(r);
                var to = BinaryFormat.ReadVarInt(r);
                var when = r.ReadByte();
                if (from < 0 || from >= quests.Length || to < 0 || to >= quests.Length || from == to)
                    throw new DialogueFormatException("A link of the quest data joins quests that are not there.");
                if (when > 1) throw new DialogueFormatException("A link of the quest data waits for an outcome this package does not know.");
                links[i] = new QuestLinkData(from, to, (QuestLinkWhen)when);
            }
            if (QuestGraph.Order(quests.Length, links) == null) throw new DialogueFormatException("A quest chain of the quest data leads back to itself.");
            return new QuestChainData(id, name, description, quests, links);
        }

        private static QuestData ReadQuest(BinaryReader r, int length)
        {
            var size = BinaryFormat.ReadVarInt(r);
            if (size < 0 || size > length) throw new DialogueFormatException("A quest of the quest data is longer than the data.");
            var bytes = r.ReadBytes(size);
            if (bytes.Length != size) throw new DialogueFormatException("The quest data ends too early.");
            using (var quest = new BinaryReader(new MemoryStream(bytes, false), Encoding.UTF8))
            {
                var id = ReadGuid(quest);
                var name = new TextKey(quest.ReadInt64());
                var description = new TextKey(quest.ReadInt64());
                var flags = quest.ReadByte();
                var note = quest.ReadString();
                // what is left over was added by a later version
                return new QuestData(
                    id, name, description, (flags & FlagOptional) != 0, (flags & FlagJoinAny) != 0 ? QuestJoin.Any : QuestJoin.All,
                    (flags & FlagManualStart) != 0 ? QuestStartMode.Manual : QuestStartMode.Auto, note);
            }
        }
    }
}
