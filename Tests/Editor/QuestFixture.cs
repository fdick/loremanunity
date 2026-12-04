using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Loreman.Dialogues.Editor;

namespace Loreman.Dialogues.Tests
{
    internal sealed class FixtureQuest
    {
        public Guid Id;
        public string Name = "";
        public string Description = "";
        public bool Optional;
        public bool JoinAny;
        public bool Manual;
        public string Note = "";
        public byte[] Extra; // bytes a later version of the format might add at the end of a quest
    }

    internal sealed class FixtureChain
    {
        public Guid Id;
        public string Name = "";
        public string Description = "";
        public List<FixtureQuest> Quests = new List<FixtureQuest>(); // in topological order, as a build writes them
        public List<(int From, int To, bool Failed)> Links = new List<(int, int, bool)>();
    }

    /// <summary>
    /// Writes the quest parts of a .lorebuild as Documentation~/BUILD_FORMAT.md says, for chains a test shapes to its needs (a second chain, a manual optional quest,
    /// a damaged graph). What Loreman itself writes is tested with its builds (<see cref="RealQuestBuildTests"/>, which also checks that this writer gives the same bytes).
    /// </summary>
    internal static class QuestFixture
    {
        public static readonly Guid Project = new Guid("0a0b0c0d-1111-4222-8333-444455556666");

        public static readonly Guid MainChain = new Guid("10000000-0000-4000-8000-000000000001");
        public static readonly Guid FindKey = new Guid("10000000-0000-4000-8000-000000000011");
        public static readonly Guid OpenDoor = new Guid("10000000-0000-4000-8000-000000000012");
        public static readonly Guid FeedCat = new Guid("10000000-0000-4000-8000-000000000013");
        public static readonly Guid SideChain = new Guid("20000000-0000-4000-8000-000000000001");
        public static readonly Guid Deliver = new Guid("20000000-0000-4000-8000-000000000011");
        public static readonly Guid Apologise = new Guid("20000000-0000-4000-8000-000000000012");

        /// <summary>“The door” (find the key → open the door; beside it an optional, manual “feed the cat”) and “Courier” (deliver; apologise when it fails).</summary>
        public static List<FixtureChain> Chains() => new List<FixtureChain>
        {
            new FixtureChain
            {
                Id = MainChain, Name = "The door", Description = "Get inside.",
                Quests =
                {
                    new FixtureQuest { Id = FindKey, Name = "Find the key", Description = "It is under a stone.\nProbably.", Note = "if: has_map" },
                    new FixtureQuest { Id = OpenDoor, Name = "Open the door" },
                    new FixtureQuest { Id = FeedCat, Name = "Feed the cat", Optional = true, Manual = true },
                },
                Links = { (0, 1, false), (0, 2, false) },
            },
            new FixtureChain
            {
                Id = SideChain, Name = "Courier",
                Quests = { new FixtureQuest { Id = Deliver, Name = "Deliver the letter" }, new FixtureQuest { Id = Apologise, Name = "Apologise" } },
                Links = { (0, 1, true) },
            },
        };

        public static Dictionary<string, string> Russian() => new Dictionary<string, string>
        {
            ["questchain:" + MainChain.ToString("D") + ":name"] = "Дверь",
            ["quest:" + FindKey.ToString("D") + ":name"] = "Найти ключ",
        };

        public static long KeyId(string key)
        {
            using (var sha = SHA256.Create())
            {
                var id = BitConverter.ToInt64(sha.ComputeHash(Encoding.UTF8.GetBytes(key)), 0) & long.MaxValue;
                return id == 0 ? 1 : id;
            }
        }

        public static byte[] Catalog(IReadOnlyList<FixtureChain> chains)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes("LQST"));
                w.Write((byte)1);
                VarInt(w, chains.Count);
                foreach (var chain in chains)
                {
                    w.Write(chain.Id.ToByteArray());
                    w.Write(Key("questchain", chain.Id, "name", chain.Name));
                    w.Write(Key("questchain", chain.Id, "description", chain.Description));
                    VarInt(w, chain.Quests.Count);
                    foreach (var quest in chain.Quests)
                    {
                        var bytes = Quest(quest);
                        VarInt(w, bytes.Length);
                        w.Write(bytes);
                    }
                    VarInt(w, chain.Links.Count);
                    foreach (var link in chain.Links.OrderBy(l => l.From).ThenBy(l => l.To))
                    {
                        VarInt(w, link.From);
                        VarInt(w, link.To);
                        w.Write((byte)(link.Failed ? 1 : 0));
                    }
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        private static byte[] Quest(FixtureQuest quest)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(quest.Id.ToByteArray());
                w.Write(Key("quest", quest.Id, "name", quest.Name));
                w.Write(Key("quest", quest.Id, "description", quest.Description));
                w.Write((byte)((quest.Optional ? 1 : 0) | (quest.JoinAny ? 2 : 0) | (quest.Manual ? 4 : 0)));
                w.Write(quest.Note);
                if (quest.Extra != null) w.Write(quest.Extra);
                w.Flush();
                return ms.ToArray();
            }
        }

        private static long Key(string kind, Guid id, string part, string text) => string.IsNullOrEmpty(text) ? 0 : KeyId(kind + ":" + id.ToString("D") + ":" + part);

        /// <summary>The texts of the chains in the language of the project, by key.</summary>
        public static Dictionary<string, string> BaseTexts(IReadOnlyList<FixtureChain> chains)
        {
            var texts = new Dictionary<string, string>();
            void Add(string kind, Guid id, string part, string text)
            {
                if (!string.IsNullOrEmpty(text)) texts[kind + ":" + id.ToString("D") + ":" + part] = text;
            }
            foreach (var chain in chains)
            {
                Add("questchain", chain.Id, "name", chain.Name);
                Add("questchain", chain.Id, "description", chain.Description);
                foreach (var quest in chain.Quests)
                {
                    Add("quest", quest.Id, "name", quest.Name);
                    Add("quest", quest.Id, "description", quest.Description);
                }
            }
            return texts;
        }

        public static byte[] Table(IReadOnlyDictionary<string, string> texts)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes("LSTR"));
                w.Write((byte)1);
                VarInt(w, texts.Count);
                foreach (var pair in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
                {
                    w.Write(KeyId(pair.Key));
                    w.Write(pair.Key);
                    w.Write(pair.Value);
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>A whole .lorebuild with quests and nothing else. <paramref name="chains"/> null: a build without quests.</summary>
        public static byte[] Build(IReadOnlyList<FixtureChain> chains = null, bool without = false)
        {
            if (chains == null && !without) chains = Chains();
            var parts = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            var quests = "";
            if (!without)
            {
                var catalog = Catalog(chains);
                var english = Table(BaseTexts(chains));
                var russian = Table(Russian());
                parts[LoreBuildFile.QuestsPath] = catalog;
                parts[LoreBuildFile.QuestTextsPath("en")] = english;
                parts[LoreBuildFile.QuestTextsPath("ru")] = russian;
                quests = ",\"quests\":{\"catalog\":\"" + LoreBuildFile.QuestsPath + "\",\"hash\":\"" + Hash(catalog, english, russian) + "\",\"chains\":" + chains.Count
                         + ",\"count\":" + chains.Sum(c => c.Quests.Count) + ",\"texts\":" + BaseTexts(chains).Count + "}";
            }
            var manifest = "{\"format\":\"loreman.build\",\"formatVersion\":2,\"projectId\":\"" + Project.ToString("D") + "\",\"projectName\":\"Quest fixture\","
                           + "\"builtAt\":\"2026-12-04T12:00:00Z\",\"contentHash\":\"" + Hash(parts.Values.ToArray()) + "\",\"baseLanguage\":\"en\","
                           + "\"languages\":[{\"code\":\"en\",\"total\":6,\"translated\":6,\"stale\":0},{\"code\":\"ru\",\"total\":6,\"translated\":2,\"stale\":0}],"
                           + "\"speakers\":[],\"groups\":[],\"dialogues\":[]" + quests + "}";

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    Write(zip, "manifest.json", Encoding.UTF8.GetBytes(manifest));
                    foreach (var part in parts) Write(zip, part.Key, part.Value);
                }
                return ms.ToArray();
            }
        }

        private static void Write(ZipArchive zip, string path, byte[] bytes)
        {
            using (var stream = zip.CreateEntry(path).Open()) stream.Write(bytes, 0, bytes.Length);
        }

        private static string Hash(params byte[][] parts)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(parts.SelectMany(p => p).ToArray()).Take(16).Select(b => b.ToString("x2")));
        }

        private static void VarInt(BinaryWriter w, int value)
        {
            var v = (uint)value;
            while (v >= 0x80)
            {
                w.Write((byte)(v | 0x80));
                v >>= 7;
            }
            w.Write((byte)v);
        }
    }
}
