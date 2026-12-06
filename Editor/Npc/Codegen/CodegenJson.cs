using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Reads and writes <c>Generated/codegen.json</c>. The text is the same for the same state, so a file that did not change is not written again.</summary>
    public static class CodegenJson
    {
        public static string Write(CodegenFile state) => JsonUtility.ToJson(state, true).Replace("\r\n", "\n") + "\n";

        /// <summary>The state in a file; null when the text is empty or is not what the generator wrote.</summary>
        public static CodegenFile Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var state = JsonUtility.FromJson<CodegenFile>(json);
                return state == null || state.version < 1 || state.version > CodegenFile.CurrentVersion ? null : state;
            }
            catch (System.ArgumentException)
            {
                return null;
            }
        }
    }
}
