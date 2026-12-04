using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Loreman.Dialogues;

namespace Loreman.Items
{
    /// <summary>Where the words of the items come from. <see cref="LocalizationItemTextSource"/> reads Unity Localization; a test can put its own.</summary>
    public interface IItemTextSource : IDisposable
    {
        /// <summary>Loads the item tables of these catalogs in the current language.</summary>
        Task InitializeAsync(IReadOnlyList<ItemCatalog> catalogs, CancellationToken cancellationToken);

        /// <summary>The words in the current language (the language of the project where it is not translated). An empty string for no text.</summary>
        string GetText(Guid projectId, TextKey key);

        /// <summary>The player changed the language and the tables were loaded again: what was read before is out of date.</summary>
        event Action TextsChanged;
    }

    /// <summary>
    /// Reads the words of the items from Unity Localization: one string table for each project (see <see cref="LoremanNames.ItemsTable"/>), loaded at the start (the items are
    /// listed at once) in the current language and in the language of the project, which fills what is not translated. When the player changes the language the tables are loaded again.
    /// </summary>
    public sealed class LocalizationItemTextSource : IItemTextSource
    {
        private readonly ProjectStringTables _tables = new ProjectStringTables(LoremanNames.ItemsTable);

        public event Action TextsChanged
        {
            add => _tables.Changed += value;
            remove => _tables.Changed -= value;
        }

        public Task InitializeAsync(IReadOnlyList<ItemCatalog> catalogs, CancellationToken cancellationToken) =>
            _tables.InitializeAsync(catalogs.Select(c => (c.ProjectGuid, c.BaseLanguage)).ToList(), cancellationToken);

        public string GetText(Guid projectId, TextKey key) => _tables.GetText(projectId, key);

        public void Dispose() => _tables.Dispose();
    }
}
