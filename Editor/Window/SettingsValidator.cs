using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Loreman.Dialogues.Editor
{
    public enum IssueSeverity
    {
        Warning,
        Error,
    }

    /// <summary>A problem with the settings: which field, and what to do about it.</summary>
    public readonly struct SettingsIssue
    {
        public SettingsIssue(IssueSeverity severity, string field, string message)
        {
            Severity = severity;
            Field = field;
            Message = message;
        }

        public IssueSeverity Severity { get; }

        /// <summary>The name of the field in <see cref="LoremanSettings"/>.</summary>
        public string Field { get; }

        public string Message { get; }
    }

    /// <summary>
    /// Checks <see cref="LoremanSettings"/> before a sync uses them and while the window edits them. An error stops the sync; a warning is only said.
    /// Pure: it looks at the settings and nothing else, so it is tested without the editor.
    /// </summary>
    public static class SettingsValidator
    {
        private static readonly char[] BadPathChars = { ':', '*', '?', '"', '<', '>', '|', '\\' };

        public static IReadOnlyList<SettingsIssue> Validate(LoremanSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var issues = new List<SettingsIssue>();
            CheckFolder(settings.outputFolder, issues);

            if (string.IsNullOrWhiteSpace(settings.addressablesGroup))
                issues.Add(new SettingsIssue(IssueSeverity.Error, nameof(LoremanSettings.addressablesGroup), "The Addressables group needs a name."));
            if (string.IsNullOrWhiteSpace(settings.itemsAddressablesGroup))
                issues.Add(new SettingsIssue(IssueSeverity.Error, nameof(LoremanSettings.itemsAddressablesGroup), "The Addressables group of the items needs a name."));
            if (string.IsNullOrWhiteSpace(settings.questsAddressablesGroup))
                issues.Add(new SettingsIssue(IssueSeverity.Error, nameof(LoremanSettings.questsAddressablesGroup), "The Addressables group of the quests needs a name."));

            if (string.IsNullOrWhiteSpace(settings.npcAddressablesGroup))
                issues.Add(new SettingsIssue(IssueSeverity.Error, nameof(LoremanSettings.npcAddressablesGroup), "The Addressables group of the NPCs needs a name."));
            CheckCodeFolder(settings.npcCodeFolder, settings.outputFolder, issues);
            CheckNamespace(settings.npcCodeNamespace, issues);

            CheckOverrides(settings.localeOverrides, issues);
            return issues;
        }

        public static bool HasErrors(IEnumerable<SettingsIssue> issues) => issues.Any(i => i.Severity == IssueSeverity.Error);

        /// <summary>A setting of the NPCs: a mistake in it stops the NPC part of a sync, not the dialogues, items and quests.</summary>
        public static bool IsNpcSetting(SettingsIssue issue) => issue.Field != null && issue.Field.StartsWith("npc", StringComparison.Ordinal);

        /// <summary>The errors that stop the whole sync: those of every setting but the NPC ones.</summary>
        public static bool HasErrorsOutsideNpc(IEnumerable<SettingsIssue> issues) => issues.Any(i => i.Severity == IssueSeverity.Error && !IsNpcSetting(i));

        /// <summary>A mistake in the Addressables group of the NPCs: the NPCs are not imported.</summary>
        public static bool BlocksNpcImport(IEnumerable<SettingsIssue> issues) =>
            issues.Any(i => i.Severity == IssueSeverity.Error && i.Field == nameof(LoremanSettings.npcAddressablesGroup));

        /// <summary>A mistake in the folder or the namespace of the NPC code: no code is made.</summary>
        public static bool BlocksNpcCode(IEnumerable<SettingsIssue> issues) =>
            issues.Any(i => i.Severity == IssueSeverity.Error && (i.Field == nameof(LoremanSettings.npcCodeFolder) || i.Field == nameof(LoremanSettings.npcCodeNamespace)));

        private static void CheckFolder(string folder, List<SettingsIssue> issues)
        {
            const string field = nameof(LoremanSettings.outputFolder);
            var path = (folder ?? string.Empty).Trim().TrimEnd('/');
            if (path.Length == 0)
            {
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "Choose the folder where the importer puts what it makes."));
                return;
            }
            if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal))
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The folder must be inside the Assets folder (Assets/Loreman/Generated)."));
            else if (path.IndexOfAny(BadPathChars) >= 0 || path.Split('/').Any(part => part == ".." || part == "." || part.Length == 0))
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The folder name has characters Unity cannot use (\\ : * ? \" < > | .. or an empty part)."));
            else if (path == "Assets")
                issues.Add(new SettingsIssue(IssueSeverity.Warning, field, "The importer makes and deletes files in this folder: give it a folder of its own, not Assets itself."));
        }

        private static void CheckCodeFolder(string folder, string importerFolder, List<SettingsIssue> issues)
        {
            const string field = nameof(LoremanSettings.npcCodeFolder);
            var path = (folder ?? string.Empty).Trim().TrimEnd('/');
            if (path.Length == 0)
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "Choose the folder for the NPC code (Assets/Loreman/Npc)."));
            else if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal))
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The folder of the NPC code must be inside the Assets folder (Assets/Loreman/Npc)."));
            else if (path.IndexOfAny(BadPathChars) >= 0 || path.Split('/').Any(part => part == ".." || part == "." || part.Length == 0))
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The folder of the NPC code has characters Unity cannot use (\\ : * ? \" < > | .. or an empty part)."));
            else if (path == "Assets")
                issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The NPC code makes and deletes files in its folder: give it a folder of its own, not Assets itself."));
            else if (IsInside(path, (importerFolder ?? string.Empty).Trim().TrimEnd('/')))
                issues.Add(new SettingsIssue(IssueSeverity.Warning, field, "Keep the NPC code out of the folder of the importer (" + importerFolder + "): what is there is remade from the build."));
        }

        private static bool IsInside(string path, string folder) =>
            folder.Length > 0 && folder != "Assets" && (string.Equals(path, folder, StringComparison.Ordinal) || path.StartsWith(folder + "/", StringComparison.Ordinal));

        private static void CheckNamespace(string value, List<SettingsIssue> issues)
        {
            const string field = nameof(LoremanSettings.npcCodeNamespace);
            var text = (value ?? string.Empty).Trim();
            if (text.Length == 0) return;
            foreach (var part in text.Split('.'))
            {
                if (!CodegenNames.IsIdentifier(part))
                {
                    issues.Add(new SettingsIssue(IssueSeverity.Error, field, "The namespace of the NPC code is not a C# namespace (letters, digits and _, not a keyword, parts joined by dots)."));
                    return;
                }
            }
        }

        private static void CheckOverrides(List<LocaleOverride> overrides, List<SettingsIssue> issues)
        {
            const string field = nameof(LoremanSettings.localeOverrides);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in overrides)
            {
                var from = o.loremanCode?.Trim();
                var to = o.unityCode?.Trim();
                if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to))
                {
                    issues.Add(new SettingsIssue(IssueSeverity.Error, field, "A language mapping needs both codes: the one Loreman uses and the Unity locale."));
                    continue;
                }
                if (!seen.Add(from))
                    issues.Add(new SettingsIssue(IssueSeverity.Error, field, $"The language \"{from}\" is mapped twice."));
                if (!IsKnownCulture(to))
                    issues.Add(new SettingsIssue(IssueSeverity.Warning, field, $"\"{to}\" is not a language code Unity knows; the locale will be made with this code as it is."));
            }
        }

        private static bool IsKnownCulture(string code)
        {
            try
            {
                CultureInfo.GetCultureInfo(code);
                return true;
            }
            catch (CultureNotFoundException)
            {
                return false;
            }
        }
    }
}
