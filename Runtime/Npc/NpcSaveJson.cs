using System;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// A save of the NPCs as JSON text (<see cref="JsonUtility"/>); where the text is kept is the game's business (a file, <c>PlayerPrefs</c>, a cloud save):
    /// <code>
    /// File.WriteAllText(path, NpcWorlds.SaveToJson());                      // the default world; or world.Save().ToJson()
    /// var report = NpcWorlds.LoadFromJson(File.ReadAllText(path));          // what did not fit this build is in the report
    /// </code>
    /// Binary data (what an action writes into a save) is base 64 inside the text. A file that is damaged, hostile, or of a version this package does not know never throws: it loads nothing and the
    /// report says so.
    /// </summary>
    public static class NpcSaveJson
    {
        public static string ToJson(this NpcWorldSave save, bool prettyPrint = false)
        {
            if (save == null) throw new ArgumentNullException(nameof(save));
            return JsonUtility.ToJson(save, prettyPrint);
        }

        /// <summary>The save a text holds, or null when it is none (empty, not JSON, too long: <see cref="NpcSaveLimits.JsonChars"/>). Never throws.</summary>
        public static NpcWorldSave FromJson(string json) => TryFromJson(json, out var save, out _) ? save : null;

        public static bool TryFromJson(string json, out NpcWorldSave save, out string error)
        {
            save = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "The text is empty.";
                return false;
            }
            if (json.Length > NpcSaveLimits.JsonChars)
            {
                error = "The text is longer than " + NpcSaveLimits.JsonChars + " characters: it is not read.";
                return false;
            }
            try
            {
                save = JsonUtility.FromJson<NpcWorldSave>(json);
            }
            catch (Exception e) // JsonUtility throws for text that is not JSON
            {
                error = "The text is not a save of NPCs: " + e.Message;
                return false;
            }
            if (save == null)
            {
                error = "The text is not a save of NPCs.";
                return false;
            }
            if (save.instances == null) save.instances = new System.Collections.Generic.List<NpcInstanceSave>();
            if (save.shared == null) save.shared = new System.Collections.Generic.List<NpcVariableSave>();
            return true;
        }
    }
}
