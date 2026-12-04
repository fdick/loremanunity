using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Loreman.Dialogues;

namespace Loreman.Quests
{
    /// <summary>
    /// What the quests of the game are: the chains of all the Loreman builds in the project, loaded once (a few small assets and one string table each).
    /// It knows nothing about what the player has done; that is the <see cref="QuestSystem"/>, which a game usually talks to.
    /// </summary>
    public sealed class QuestDatabase : IDisposable
    {
        private readonly IAssetLoader _loader;
        private readonly IQuestTextSource _texts;
        private readonly List<QuestCatalog> _catalogs = new List<QuestCatalog>();
        private readonly List<QuestChainDefinition> _chains = new List<QuestChainDefinition>();
        private readonly List<QuestDefinition> _quests = new List<QuestDefinition>();
        private readonly Dictionary<Guid, QuestChainDefinition> _byChain = new Dictionary<Guid, QuestChainDefinition>();
        private readonly Dictionary<Guid, QuestDefinition> _byQuest = new Dictionary<Guid, QuestDefinition>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private Task _initialization;
        private bool _ready;
        private bool _disposed;

        public QuestDatabase(IAssetLoader loader, IQuestTextSource texts)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _texts = texts ?? throw new ArgumentNullException(nameof(texts));
        }

        /// <summary>A database that reads Addressables and Unity Localization (what the importer made).</summary>
        public static QuestDatabase CreateDefault() => new QuestDatabase(new AddressablesAssetLoader(), new LocalizationQuestTextSource());

        /// <summary>The quests are loaded: ask for them.</summary>
        public bool IsReady => _ready;

        /// <summary>The player changed the language: every name and description is now in the new one (read them again).</summary>
        public event Action TextsChanged;

        /// <summary>Every chain of every build in the project.</summary>
        public IReadOnlyList<QuestChainDefinition> Chains => _chains;

        /// <summary>Every quest of every chain.</summary>
        public IReadOnlyList<QuestDefinition> Quests => _quests;

        internal IEnumerable<QuestChainData> ChainData => _chains.Select(c => c.Data);

        /// <summary>Loads the catalogs and their words (once; later calls give the same task, unless it failed: then it is tried again).</summary>
        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(QuestDatabase));
            if (_initialization == null || _initialization.IsFaulted || _initialization.IsCanceled) _initialization = InitializeCoreAsync(cancellationToken);
            return _initialization;
        }

        private async Task InitializeCoreAsync(CancellationToken cancellationToken)
        {
            try
            {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token))
                {
                    var token = linked.Token;
                    var addresses = await _loader.FindAddressesAsync(LoremanNames.QuestCatalogLabel, token);
                    foreach (var address in addresses.OrderBy(a => a, StringComparer.Ordinal))
                    {
                        var catalog = await _loader.LoadAsync<QuestCatalog>(address, token);
                        if (catalog != null) _catalogs.Add(catalog);
                    }
                    await _texts.InitializeAsync(_catalogs, token);
                    token.ThrowIfCancellationRequested();
                    foreach (var catalog in _catalogs) Add(catalog);
                }
            }
            catch
            {
                Clear();
                throw;
            }
            _texts.TextsChanged += OnTextsChanged;
            _ready = true;
        }

        private void Add(QuestCatalog catalog)
        {
            foreach (var data in catalog.Data.Chains)
            {
                if (_byChain.ContainsKey(data.Id)) continue; // the same chain in two builds: the first one counts
                var chain = new QuestChainDefinition(this, catalog, data);
                foreach (var q in data.Quests)
                {
                    var quest = new QuestDefinition(this, chain, q);
                    chain.QuestList.Add(quest);
                    _quests.Add(quest);
                    if (!_byQuest.ContainsKey(q.Id)) _byQuest[q.Id] = quest;
                }
                foreach (var link in data.Links)
                {
                    var from = chain.QuestList[link.From];
                    var to = chain.QuestList[link.To];
                    from.Outgoing.Add(new QuestConnection(to, link.When));
                    to.Incoming.Add(new QuestConnection(from, link.When));
                }
                _chains.Add(chain);
                _byChain[data.Id] = chain;
            }
        }

        private void OnTextsChanged() => TextsChanged?.Invoke();

        public bool TryGet(Guid questId, out QuestDefinition quest) => _byQuest.TryGetValue(questId, out quest);

        public bool TryGetChain(Guid chainId, out QuestChainDefinition chain) => _byChain.TryGetValue(chainId, out chain);

        /// <summary>The quest with this id. Throws when there is none (deleted in Loreman, or the build is not synced): use <see cref="TryGet"/> to ask.</summary>
        public QuestDefinition Get(Guid questId) =>
            _byQuest.TryGetValue(questId, out var quest) ? quest : throw Missing("quest", questId);

        /// <summary>The chain with this id. Throws when there is none: use <see cref="TryGetChain"/> to ask.</summary>
        public QuestChainDefinition GetChain(Guid chainId) =>
            _byChain.TryGetValue(chainId, out var chain) ? chain : throw Missing("quest chain", chainId);

        private KeyNotFoundException Missing(string what, Guid id) =>
            new KeyNotFoundException("Loreman: there is no " + what + " " + id + (_ready ? " in the project. Was it deleted in Loreman? Sync the build again." : ". The quests are not loaded yet: await InitializeAsync()."));

        /// <summary>The first quest with this name in the current language (case does not matter), or null.</summary>
        public QuestDefinition Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var wanted = name.Trim();
            return _quests.FirstOrDefault(q => string.Equals(q.Name, wanted, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The first chain with this name in the current language (case does not matter), or null.</summary>
        public QuestChainDefinition FindChain(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var wanted = name.Trim();
            return _chains.FirstOrDefault(c => string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase));
        }

        internal string Text(QuestCatalog catalog, TextKey key) => key.IsNone ? string.Empty : _texts.GetText(catalog.ProjectGuid, key);

        private void Clear()
        {
            foreach (var catalog in _catalogs) _loader.Release(catalog);
            _catalogs.Clear();
            _chains.Clear();
            _quests.Clear();
            _byChain.Clear();
            _byQuest.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _texts.TextsChanged -= OnTextsChanged;
            _texts.Dispose();
            Clear();
            _ready = false;
            _lifetime.Dispose();
        }
    }
}
