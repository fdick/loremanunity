using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Loreman.Dialogues
{
    /// <summary>
    /// One string table for each project, loaded at the start (what it holds is listed at once: items, quests) in the current language and in the language of the project,
    /// which fills what is not translated. When the player changes the language the tables are loaded again.
    /// </summary>
    internal sealed class ProjectStringTables : IDisposable
    {
        private sealed class Tables
        {
            public string BaseLanguage;
            public Locale Locale;
            public Locale BaseLocale;
            public StringTable Current;
            public StringTable Base;
        }

        private readonly Func<Guid, string> _tableName;
        private readonly Dictionary<Guid, Tables> _projects = new Dictionary<Guid, Tables>();
        private bool _subscribed;
        private bool _disposed;

        public ProjectStringTables(Func<Guid, string> tableName)
        {
            _tableName = tableName;
        }

        /// <summary>The tables were loaded again in another language.</summary>
        public event Action Changed;

        public async Task InitializeAsync(IReadOnlyList<(Guid Project, string BaseLanguage)> projects, CancellationToken cancellationToken)
        {
            await LocalizationSettings.InitializationOperation.Task;
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var project in projects)
            {
                var tables = new Tables { BaseLanguage = project.BaseLanguage };
                _projects[project.Project] = tables;
                await LoadAsync(_tableName(project.Project), tables, cancellationToken);
            }
            if (!_subscribed)
            {
                _subscribed = true;
                LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
            }
        }

        public string GetText(Guid projectId, TextKey key)
        {
            if (key.IsNone || !_projects.TryGetValue(projectId, out var tables)) return string.Empty;
            var text = tables.Current?.GetEntry(key.Id)?.GetLocalizedString();
            if (!string.IsNullOrEmpty(text)) return text;
            return tables.Base?.GetEntry(key.Id)?.GetLocalizedString() ?? string.Empty;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_subscribed) LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
            foreach (var pair in _projects) Unload(_tableName(pair.Key), pair.Value);
            _projects.Clear();
        }

        private static async Task LoadAsync(string name, Tables tables, CancellationToken cancellationToken)
        {
            var locale = LocalizationSettings.SelectedLocale;
            var baseLocale = FindLocale(tables.BaseLanguage);
            if (baseLocale == locale) baseLocale = null;
            var current = await LocalizationSettings.StringDatabase.GetTableAsync(name, locale).Task;
            var fallback = baseLocale == null ? null : await LocalizationSettings.StringDatabase.GetTableAsync(name, baseLocale).Task;
            cancellationToken.ThrowIfCancellationRequested();
            tables.Locale = locale;
            tables.BaseLocale = baseLocale;
            tables.Current = current;
            tables.Base = fallback;
        }

        private static void Unload(string table, Tables tables)
        {
            if (tables.Locale != null) LocalizationSettings.StringDatabase.ReleaseTable(table, tables.Locale);
            if (tables.BaseLocale != null) LocalizationSettings.StringDatabase.ReleaseTable(table, tables.BaseLocale);
        }

        private static Locale FindLocale(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            foreach (var locale in LocalizationSettings.AvailableLocales.Locales)
                if (string.Equals(locale.Identifier.Code, code, StringComparison.OrdinalIgnoreCase)) return locale;
            return null;
        }

        private async void OnLocaleChanged(Locale locale)
        {
            try
            {
                foreach (var pair in new List<KeyValuePair<Guid, Tables>>(_projects))
                {
                    var old = new Tables { Locale = pair.Value.Locale, BaseLocale = pair.Value.BaseLocale };
                    await LoadAsync(_tableName(pair.Key), pair.Value, CancellationToken.None);
                    if (old.Locale != pair.Value.Locale) Unload(_tableName(pair.Key), old); // the new tables are there first: the words never disappear in between
                }
                if (!_disposed) Changed?.Invoke();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
            }
        }
    }
}
