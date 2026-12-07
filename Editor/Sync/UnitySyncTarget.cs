using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using Loreman.Items;
using Loreman.Npc;
using Loreman.Quests;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Writes what a sync reads into the project: <see cref="DialogueAsset"/>s and the <see cref="DialogueCatalog"/> as Addressables, and the texts as Unity Localization
    /// string tables (one per dialogue, so the game loads only the words of the dialogue it plays).
    /// </summary>
    public sealed class UnitySyncTarget : ISyncTarget
    {
        private readonly LoremanSettings _settings;
        private readonly Guid _projectId;
        private readonly IReadOnlyDictionary<string, string> _localeMap;
        private List<Locale> _locales = new List<Locale>();
        private Dictionary<string, Locale> _byLanguage = new Dictionary<string, Locale>(StringComparer.OrdinalIgnoreCase);

        /// <param name="projectId">The Loreman project of the build being synced. Everything the target reads or removes belongs to this project only: another build in the Unity project is left alone.</param>
        public UnitySyncTarget(LoremanSettings settings, Guid projectId)
        {
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            if (projectId == Guid.Empty) throw new ArgumentException("The build has no project id.", nameof(projectId));
            _projectId = projectId;
            _localeMap = settings.LocaleMap();
        }

        public string ContentHash
        {
            get
            {
                var path = _settings.CatalogPath(_projectId);
                var catalog = AssetDatabase.LoadAssetAtPath<DialogueCatalog>(path);
                // a catalog that is not in Addressables (its entry was removed) is as good as none: the game could not load it
                if (catalog == null || !IsRegistered(path, LoremanNames.CatalogAddress(_projectId))) return string.Empty;
                return catalog.ContentHash ?? string.Empty;
            }
        }

        public IReadOnlyDictionary<Guid, string> ExistingDialogues()
        {
            // Only the dialogues of this project's catalog: the dialogues of another build in the project are not ours to change or remove.
            var result = new Dictionary<Guid, string>();
            var catalog = AssetDatabase.LoadAssetAtPath<DialogueCatalog>(_settings.CatalogPath(_projectId));
            if (catalog == null) return result;
            foreach (var entry in catalog.Dialogues)
            {
                var id = entry.Guid;
                var path = _settings.DialoguePath(id);
                var asset = AssetDatabase.LoadAssetAtPath<DialogueAsset>(path);
                if (asset == null || asset.Id != id) continue;
                // an asset whose texts were deleted, or that is not in Addressables any more, is as good as missing: the sync makes it again
                if (LocalizationEditorSettings.GetStringTableCollection(LoremanNames.DialogueTable(id)) == null) continue;
                if (!IsRegistered(path, LoremanNames.DialogueAddress(id))) continue;
                result[id] = asset.Hash;
            }
            return result;
        }

        /// <summary>The asset is an Addressable with this address (the game finds it by the address).</summary>
        private static bool IsRegistered(string assetPath, string address)
        {
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            var entry = aa?.FindAssetEntry(AssetDatabase.AssetPathToGUID(assetPath));
            return entry != null && entry.address == address;
        }

        public void Begin()
        {
            LoremanSettings.EnsureFolder(_settings.outputFolder.TrimEnd('/'));
            LoremanSettings.EnsureFolder(_settings.DialoguesFolder);
            LoremanSettings.EnsureFolder(_settings.TablesFolder);
            LoremanSettings.EnsureFolder(_settings.CatalogsFolder);
            VoiceOverImportSettings.Active = _settings;
            RemoveLegacy();
        }

        /// <summary>
        /// The first versions kept one catalog and one speakers table for the whole Unity project, so a second build wiped the dialogues of the first.
        /// They are removed here; every build gets its own catalog the next time it is synced (the dialogue assets stay and are adopted by their build).
        /// </summary>
        private void RemoveLegacy()
        {
            var legacy = AssetDatabase.LoadAssetAtPath<DialogueCatalog>(_settings.LegacyCatalogPath);
            if (legacy != null)
            {
                var guid = AssetDatabase.AssetPathToGUID(_settings.LegacyCatalogPath);
                AddressableAssetSettingsDefaultObject.GetSettings(false)?.RemoveAssetEntry(guid, false);
                AssetDatabase.DeleteAsset(_settings.LegacyCatalogPath);
                Debug.Log("Loreman: removed the catalog of an older version; each build now has a catalog of its own and is synced into it.");
            }
            DeleteCollection(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.LegacySpeakersTable));
        }

        public void End()
        {
            VoiceOverImportSettings.Active = null;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // ── locales ──

        /// <summary>
        /// Unity Localization works only with an active Localization Settings asset (it is what puts the locales and tables into a build and starts the system at run time).
        /// A project that has none gets one, next to what the importer makes.
        /// </summary>
        private void EnsureLocalizationSettings()
        {
            if (LocalizationEditorSettings.ActiveLocalizationSettings != null) return;
            var settings = ScriptableObject.CreateInstance<UnityEngine.Localization.Settings.LocalizationSettings>();
            settings.name = "Localization Settings";
            AssetDatabase.CreateAsset(settings, _settings.outputFolder.TrimEnd('/') + "/Localization Settings.asset");
            LocalizationEditorSettings.ActiveLocalizationSettings = settings;
            Debug.Log("Loreman: the project had no active Localization Settings; made one in " + _settings.outputFolder + ".");
        }

        public void EnsureLocales(IReadOnlyList<string> languages)
        {
            EnsureLocalizationSettings();
            _byLanguage = new Dictionary<string, Locale>(StringComparer.OrdinalIgnoreCase);
            foreach (var language in languages)
            {
                var code = LocaleCodes.ToUnity(language, _localeMap);
                var locale = LocalizationEditorSettings.GetLocales().FirstOrDefault(l => string.Equals(l.Identifier.Code, code, StringComparison.OrdinalIgnoreCase));
                if (locale == null)
                {
                    if (!_settings.createMissingLocales)
                        throw new InvalidOperationException($"Loreman: the project has no Unity locale \"{code}\" for the language \"{language}\". Add it in Localization Settings or turn on Create Missing Locales.");
                    locale = CreateLocale(code);
                }
                _byLanguage[language] = locale;
            }
            _locales = _byLanguage.Values.Distinct().ToList();
        }

        private Locale CreateLocale(string code)
        {
            LoremanSettings.EnsureFolder(_settings.LocalesFolder);
            var locale = Locale.CreateLocale(new LocaleIdentifier(code));
            AssetDatabase.CreateAsset(locale, _settings.LocalesFolder + "/" + code + ".asset");
            LocalizationEditorSettings.AddLocale(locale);
            Debug.Log($"Loreman: made the Unity locale \"{code}\".");
            return locale;
        }

        // ── dialogues ──

        public void WriteDialogue(ManifestDialogue dialogue, byte[] graph, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncAudioFile> audio)
        {
            var id = dialogue.Guid;
            var path = _settings.DialoguePath(id);
            var asset = AssetDatabase.LoadAssetAtPath<DialogueAsset>(path);
            var isNew = asset == null;
            if (isNew) asset = ScriptableObject.CreateInstance<DialogueAsset>();
            asset.Populate(id, dialogue.hash, graph);
            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);

            RegisterAddressable(path, LoremanNames.DialogueAddress(id), _settings.packDialoguesSeparately);
            FillCollection(LoremanNames.DialogueTable(id), texts);
            WriteAudio(id, audio);
        }

        public void RemoveDialogue(Guid dialogueId)
        {
            var path = _settings.DialoguePath(dialogueId);
            var guid = AssetDatabase.AssetPathToGUID(path);
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (aa != null && !string.IsNullOrEmpty(guid)) aa.RemoveAssetEntry(guid, false);
            AssetDatabase.DeleteAsset(path);

            DeleteCollection(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.DialogueTable(dialogueId)));
            RemoveAudio(dialogueId);
        }

        /// <summary>Deletes a table collection with its tables and its shared data.</summary>
        private static void DeleteCollection(LocalizationTableCollection collection)
        {
            if (collection == null) return;
            var paths = new List<string>();
            foreach (var table in collection.Tables) paths.Add(AssetDatabase.GetAssetPath(table.asset));
            paths.Add(AssetDatabase.GetAssetPath(collection.SharedData));
            paths.Add(AssetDatabase.GetAssetPath(collection));
            foreach (var p in paths)
                if (!string.IsNullOrEmpty(p)) AssetDatabase.DeleteAsset(p);
        }

        // ── voice-overs ──

        /// <summary>
        /// Puts the voice-overs of a dialogue into the project: each recording is a file under the Audio folder (Unity imports it as an AudioClip) and an entry
        /// of the asset table of the dialogue, in the locale of its language. What the dialogue had before goes first, so a recording that is gone does not stay.
        /// </summary>
        private void WriteAudio(Guid dialogueId, IReadOnlyList<SyncAudioFile> audio)
        {
            RemoveAudio(dialogueId);
            if (audio.Count == 0) return;

            var folder = _settings.AudioFolder(dialogueId);
            LoremanSettings.EnsureFolder(folder);
            var collection = LocalizationEditorSettings.CreateAssetTableCollection(LoremanNames.AudioTable(dialogueId), _settings.TablesFolder, _locales);
            var shared = collection.SharedData;

            foreach (var a in audio)
            {
                if (!_byLanguage.TryGetValue(a.Language, out var locale))
                {
                    Debug.LogWarning("Loreman: a voice-over is in the language \"" + a.Language + "\", which the build does not list. Skipped.");
                    continue;
                }
                var languageFolder = folder + "/" + a.Language;
                LoremanSettings.EnsureFolder(languageFolder);
                var assetPath = languageFolder + "/" + a.Id.ToString("N") + "." + a.Extension;
                System.IO.File.WriteAllBytes(assetPath, a.Read());
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (clip == null)
                {
                    Debug.LogWarning("Loreman: Unity could not read the voice-over \"" + assetPath + "\" as an audio clip.");
                    continue;
                }
                if (!shared.Contains(a.Key)) shared.AddKey("audio:" + a.Id.ToString("D"), a.Key);
                collection.AddAssetToTable(locale.Identifier, a.Key, clip);
            }
            EditorUtility.SetDirty(shared);
            EditorUtility.SetDirty(collection);
        }

        private void RemoveAudio(Guid dialogueId)
        {
            DeleteCollection(LocalizationEditorSettings.GetAssetTableCollection(LoremanNames.AudioTable(dialogueId)));
            var folder = _settings.AudioFolder(dialogueId);
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
        }

        public void WriteSpeakers(IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts) => FillCollection(LoremanNames.SpeakersTable(_projectId), texts);

        public void WriteCatalog(BuildManifest manifest)
        {
            var path = _settings.CatalogPath(_projectId);
            var catalog = AssetDatabase.LoadAssetAtPath<DialogueCatalog>(path);
            var isNew = catalog == null;
            if (isNew) catalog = ScriptableObject.CreateInstance<DialogueCatalog>();

            var languages = manifest.languages.Select(l => l.code).ToList();
            if (!languages.Contains(manifest.baseLanguage)) languages.Insert(0, manifest.baseLanguage);
            catalog.Populate(
                _projectId.ToString("D"), manifest.projectName, manifest.contentHash, manifest.baseLanguage, languages, manifest.speakers, manifest.groups,
                manifest.dialogues.Select(d => new CatalogDialogue { id = d.id, name = d.name, groupId = d.groupId, hash = d.hash, nodes = d.nodes }));

            if (isNew) AssetDatabase.CreateAsset(catalog, path);
            else EditorUtility.SetDirty(catalog);
            RegisterAddressable(path, LoremanNames.CatalogAddress(_projectId), null, LoremanNames.CatalogLabel);
        }

        // ── items ──

        /// <summary>The code of the items the project has now; empty when there are none, or when something of them is gone (the catalog, its texts or a picture), so that the next sync makes them again.</summary>
        public string ItemsHash
        {
            get
            {
                var path = _settings.ItemCatalogPath(_projectId);
                var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>(path);
                if (catalog == null || !IsRegistered(path, LoremanNames.ItemCatalogAddress(_projectId))) return string.Empty;
                if (LocalizationEditorSettings.GetStringTableCollection(LoremanNames.ItemsTable(_projectId)) == null) return string.Empty;
                foreach (var icon in catalog.Data.Icons)
                {
                    var iconPath = IconAssetPath(System.IO.Path.GetFileNameWithoutExtension(icon), System.IO.Path.GetExtension(icon).TrimStart('.'));
                    if (!System.IO.File.Exists(iconPath)) return string.Empty; // (AssetPathToGUID still knows a file deleted a moment ago)
                }
                return catalog.ContentHash ?? string.Empty;
            }
        }

        private string IconAssetPath(string code, string extension) => _settings.ItemIconsFolder(_projectId) + "/" + code + "." + extension;

        public void WriteItems(BuildManifest manifest, byte[] catalogBytes, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncIconFile> icons)
        {
            LoremanSettings.EnsureFolder(_settings.ItemIconsFolder(_projectId));

            // A picture is named by a code of its bytes: one that is there already is the same picture and is left alone.
            var wanted = new HashSet<string>();
            foreach (var icon in icons)
            {
                var path = IconAssetPath(icon.Code, icon.Extension);
                wanted.Add(path);
                if (!System.IO.File.Exists(path))
                {
                    System.IO.File.WriteAllBytes(path, icon.Read());
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                }
                if (AssetDatabase.LoadAssetAtPath<Sprite>(path) == null)
                {
                    Debug.LogWarning("Loreman: Unity could not read the picture \"" + path + "\" as a sprite.");
                    continue;
                }
                RegisterAddressableIn(path, LoremanNames.ItemIconAddress(_projectId, icon.Code), true, _settings.itemsAddressablesGroup);
            }
            // the pictures an earlier build had and this one has not
            foreach (var guid in AssetDatabase.FindAssets("", new[] { _settings.ItemIconsFolder(_projectId) }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.IsValidFolder(path) || wanted.Contains(path)) continue;
                AddressableAssetSettingsDefaultObject.GetSettings(false)?.RemoveAssetEntry(guid, false);
                AssetDatabase.DeleteAsset(path);
            }

            FillCollection(LoremanNames.ItemsTable(_projectId), texts);

            var catalogPath = _settings.ItemCatalogPath(_projectId);
            var catalog = AssetDatabase.LoadAssetAtPath<ItemCatalog>(catalogPath);
            var isNew = catalog == null;
            if (isNew) catalog = ScriptableObject.CreateInstance<ItemCatalog>();
            catalog.Populate(_projectId.ToString("D"), manifest.projectName, manifest.items.hash, manifest.baseLanguage, catalogBytes);
            if (isNew) AssetDatabase.CreateAsset(catalog, catalogPath);
            else EditorUtility.SetDirty(catalog);
            RegisterAddressableIn(catalogPath, LoremanNames.ItemCatalogAddress(_projectId), true, _settings.itemsAddressablesGroup, LoremanNames.ItemCatalogLabel);
        }

        public void RemoveItems()
        {
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            var catalogPath = _settings.ItemCatalogPath(_projectId);
            var guid = AssetDatabase.AssetPathToGUID(catalogPath);
            if (aa != null && !string.IsNullOrEmpty(guid)) aa.RemoveAssetEntry(guid, false);
            AssetDatabase.DeleteAsset(catalogPath);

            var icons = _settings.ItemIconsFolder(_projectId);
            if (AssetDatabase.IsValidFolder(icons))
            {
                foreach (var iconGuid in AssetDatabase.FindAssets("", new[] { icons })) aa?.RemoveAssetEntry(iconGuid, false);
                AssetDatabase.DeleteAsset(icons);
            }
            DeleteCollection(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.ItemsTable(_projectId)));
            var folder = _settings.ItemsFolder(_projectId);
            if (AssetDatabase.IsValidFolder(folder) && AssetDatabase.FindAssets("", new[] { folder }).Length == 0) AssetDatabase.DeleteAsset(folder);
        }

        // ── quests ──

        /// <summary>The code of the quests the project has now; empty when there are none, or when the catalog or its texts are gone, so that the next sync makes them again.</summary>
        public string QuestsHash
        {
            get
            {
                var path = _settings.QuestCatalogPath(_projectId);
                var catalog = AssetDatabase.LoadAssetAtPath<QuestCatalog>(path);
                if (catalog == null || !IsRegistered(path, LoremanNames.QuestCatalogAddress(_projectId))) return string.Empty;
                if (LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(_projectId)) == null) return string.Empty;
                return catalog.ContentHash ?? string.Empty;
            }
        }

        public void WriteQuests(BuildManifest manifest, byte[] catalogBytes, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts)
        {
            LoremanSettings.EnsureFolder(_settings.QuestsFolder(_projectId));
            FillCollection(LoremanNames.QuestsTable(_projectId), texts);

            var path = _settings.QuestCatalogPath(_projectId);
            var catalog = AssetDatabase.LoadAssetAtPath<QuestCatalog>(path);
            var isNew = catalog == null;
            if (isNew) catalog = ScriptableObject.CreateInstance<QuestCatalog>();
            catalog.Populate(_projectId.ToString("D"), manifest.projectName, manifest.quests.hash, manifest.baseLanguage, catalogBytes);
            if (isNew) AssetDatabase.CreateAsset(catalog, path);
            else EditorUtility.SetDirty(catalog);
            RegisterAddressableIn(path, LoremanNames.QuestCatalogAddress(_projectId), true, _settings.questsAddressablesGroup, LoremanNames.QuestCatalogLabel);
        }

        public void RemoveQuests()
        {
            var path = _settings.QuestCatalogPath(_projectId);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (!string.IsNullOrEmpty(guid)) AddressableAssetSettingsDefaultObject.GetSettings(false)?.RemoveAssetEntry(guid, false);
            AssetDatabase.DeleteAsset(path);
            DeleteCollection(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(_projectId)));
            var folder = _settings.QuestsFolder(_projectId);
            if (AssetDatabase.IsValidFolder(folder) && AssetDatabase.FindAssets("", new[] { folder }).Length == 0) AssetDatabase.DeleteAsset(folder);
        }

        // ── NPCs ──

        /// <summary>The code of the NPCs the project has now; empty when there are none, or when the catalog or its texts are gone, so that the next sync makes them again.</summary>
        public string NpcHash
        {
            get
            {
                var path = _settings.NpcCatalogPath(_projectId);
                var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(path);
                if (catalog == null || !IsRegistered(path, LoremanNames.NpcCatalogAddress(_projectId))) return string.Empty;
                if (LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(_projectId)) == null) return string.Empty;
                return catalog.ContentHash ?? string.Empty;
            }
        }

        public void WriteNpc(BuildManifest manifest, byte[] catalogBytes, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts)
        {
            LoremanSettings.EnsureFolder(_settings.NpcFolder(_projectId));
            FillCollection(LoremanNames.NpcTable(_projectId), texts);

            var path = _settings.NpcCatalogPath(_projectId);
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(path);
            var isNew = catalog == null;
            if (isNew) catalog = ScriptableObject.CreateInstance<NpcCatalog>();
            catalog.Populate(_projectId.ToString("D"), manifest.projectName, manifest.npc.hash, manifest.baseLanguage, catalogBytes);
            if (isNew) AssetDatabase.CreateAsset(catalog, path);
            else EditorUtility.SetDirty(catalog);
            RegisterAddressableIn(path, LoremanNames.NpcCatalogAddress(_projectId), true, _settings.npcAddressablesGroup, LoremanNames.NpcCatalogLabel);
        }

        public void RemoveNpc()
        {
            RemoveNpcLayout();
            var path = _settings.NpcCatalogPath(_projectId);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (!string.IsNullOrEmpty(guid)) AddressableAssetSettingsDefaultObject.GetSettings(false)?.RemoveAssetEntry(guid, false);
            AssetDatabase.DeleteAsset(path);
            DeleteCollection(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(_projectId)));
            var folder = _settings.NpcFolder(_projectId);
            if (AssetDatabase.IsValidFolder(folder) && AssetDatabase.FindAssets("", new[] { folder }).Length == 0) AssetDatabase.DeleteAsset(folder);
        }

        // ── where the NPCs are drawn (the editor's) ──

        public string NpcLayoutHash
        {
            get
            {
                var asset = AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(_settings.NpcLayoutPath(_projectId));
                return asset == null ? string.Empty : asset.ContentHash ?? string.Empty;
            }
        }

        // not given to Addressables, in an Editor folder, of a class the player does not have: it stays in the editor
        public void WriteNpcLayout(BuildManifest manifest, byte[] layout)
        {
            var path = _settings.NpcLayoutPath(_projectId);
            LoremanSettings.EnsureFolder(_settings.NpcEditorFolder(_projectId));
            var asset = AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(path);
            var isNew = asset == null;
            if (isNew) asset = ScriptableObject.CreateInstance<NpcLayoutAsset>();
            asset.Populate(_projectId.ToString("D"), manifest.npc.layoutHash, layout);
            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);
            NpcLayoutLocator.Invalidate();
        }

        public void RemoveNpcLayout()
        {
            AssetDatabase.DeleteAsset(_settings.NpcLayoutPath(_projectId));
            var folder = _settings.NpcEditorFolder(_projectId);
            if (AssetDatabase.IsValidFolder(folder) && AssetDatabase.FindAssets("", new[] { folder }).Length == 0) AssetDatabase.DeleteAsset(folder);
            NpcLayoutLocator.Invalidate();
        }

        // ── Unity Localization ──

        /// <summary>
        /// Makes the table collection hold exactly these texts: keys that are not wanted any more go, the others are added or changed, and a language that has
        /// no text for a key gets none (so the game falls back to the base language).
        /// </summary>
        private void FillCollection(string name, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> textsByLanguage)
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(name)
                             ?? LocalizationEditorSettings.CreateStringTableCollection(name, _settings.TablesFolder, _locales);

            // the keys the collection must have: one per text, with the name Loreman gave it
            var wanted = new Dictionary<long, string>();
            foreach (var list in textsByLanguage.Values)
                foreach (var e in list) wanted[e.Id] = e.Key;

            var shared = collection.SharedData;
            foreach (var stale in shared.Entries.Where(e => !wanted.ContainsKey(e.Id)).Select(e => e.Id).ToList()) collection.RemoveEntry(stale);
            foreach (var pair in wanted)
                if (!shared.Contains(pair.Key)) shared.AddKey(pair.Value, pair.Key);
            EditorUtility.SetDirty(shared);

            foreach (var pair in _byLanguage)
            {
                var table = collection.GetTable(pair.Value.Identifier) as StringTable
                            ?? collection.AddNewTable(pair.Value.Identifier) as StringTable;
                if (table == null) continue;

                var texts = new Dictionary<long, string>();
                if (textsByLanguage.TryGetValue(pair.Key, out var list))
                    foreach (var e in list) texts[e.Id] = e.Text;

                foreach (var key in wanted.Keys)
                {
                    if (texts.TryGetValue(key, out var text)) table.AddEntry(key, text);
                    else if (table.ContainsKey(key)) table.RemoveEntry(key);
                }
                EditorUtility.SetDirty(table);
            }
            EditorUtility.SetDirty(collection);
        }

        // ── Addressables ──

        /// <param name="packSeparately">Sets the bundle mode of the group (null leaves it as it is).</param>
        private void RegisterAddressable(string assetPath, string address, bool? packSeparately, params string[] extraLabels) =>
            RegisterAddressableIn(assetPath, address, packSeparately, _settings.addressablesGroup, extraLabels);

        /// <param name="groupName">The Addressables group (made when it is not there).</param>
        private void RegisterAddressableIn(string assetPath, string address, bool? packSeparately, string groupName, params string[] extraLabels)
        {
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(true);
            var group = aa.FindGroup(groupName)
                        ?? aa.CreateGroup(groupName, false, false, true, null, typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            if (schema != null && packSeparately.HasValue)
                schema.BundleMode = packSeparately.Value ? BundledAssetGroupSchema.BundlePackingMode.PackSeparately : BundledAssetGroupSchema.BundlePackingMode.PackTogether;

            var guid = AssetDatabase.AssetPathToGUID(assetPath);
            var entry = aa.CreateOrMoveEntry(guid, group, false, false);
            entry.address = address;
            foreach (var label in new[] { LoremanNames.Label }.Concat(extraLabels))
            {
                aa.AddLabel(label, false);
                entry.SetLabel(label, true, false, false);
            }
            aa.SetDirty(AddressableAssetSettings.ModificationEvent.EntryMoved, entry, true);
        }
    }
}
