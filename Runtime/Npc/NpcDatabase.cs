using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Loreman.Dialogues;

namespace Loreman.Npc
{
    /// <summary>
    /// What the NPC tool of Loreman gave the game: the declarations (actions, queries, events, markers), the programs of the brains and the NPCs of all the builds in the project, loaded once
    /// (a small asset and one string table each). It knows nothing about the NPCs that are alive; that is an <see cref="NpcWorld"/>.
    /// <code>
    /// var npcs = await LoremanNpcs.GetAsync();
    /// var registry = new NpcRegistry();
    /// NpcActionRegistry.Register(registry, npcs.Actions, npcs.Queries);      // made by the code generator
    /// var world = new NpcWorld(registry, UnityNpcLog.Instance);
    /// npcs.Get(guard).Spawn(world);                                           // guard: an NpcReference field of a component
    /// </code>
    /// </summary>
    public sealed class NpcDatabase : IDisposable
    {
        private readonly IAssetLoader _loader;
        private readonly INpcTextSource _texts;
        private readonly List<NpcCatalog> _catalogs = new List<NpcCatalog>();
        private readonly List<NpcActionType> _actions = new List<NpcActionType>();
        private readonly List<NpcQueryType> _queries = new List<NpcQueryType>();
        private readonly List<NpcEventType> _events = new List<NpcEventType>();
        private readonly List<NpcMarkerDeclaration> _markers = new List<NpcMarkerDeclaration>();
        private readonly List<NpcSharedDeclaration> _shared = new List<NpcSharedDeclaration>();
        private readonly List<BrainProgram> _programs = new List<BrainProgram>();
        private readonly List<NpcDefinition> _npcs = new List<NpcDefinition>();
        private readonly Dictionary<Guid, NpcDefinition> _byId = new Dictionary<Guid, NpcDefinition>();
        private readonly Dictionary<Guid, NpcCatalog> _catalogOf = new Dictionary<Guid, NpcCatalog>();
        private readonly Dictionary<Guid, NpcBuildData> _dataOf = new Dictionary<Guid, NpcBuildData>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private Task _initialization;
        private bool _ready;
        private bool _disposed;

        public NpcDatabase(IAssetLoader loader, INpcTextSource texts)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _texts = texts ?? throw new ArgumentNullException(nameof(texts));
        }

        /// <summary>A database that reads Addressables and Unity Localization (what the importer made).</summary>
        public static NpcDatabase CreateDefault() => new NpcDatabase(new AddressablesAssetLoader(), new LocalizationNpcTextSource());

        /// <summary>The NPCs are loaded: ask for them.</summary>
        public bool IsReady => _ready;

        /// <summary>The player changed the language: every name and line is now in the new one (read them again).</summary>
        public event Action TextsChanged;

        /// <summary>The actions the game has to implement, of every build in the project (the built-in ones are not among them).</summary>
        public IReadOnlyList<NpcActionType> Actions => _actions;

        public IReadOnlyList<NpcQueryType> Queries => _queries;

        public IReadOnlyList<NpcEventType> Events => _events;

        public IReadOnlyList<NpcMarkerDeclaration> Markers => _markers;

        /// <summary>The variables of the whole world that Loreman declares.</summary>
        public IReadOnlyList<NpcSharedDeclaration> Shared => _shared;

        /// <summary>The brains, expanded: NPCs whose brains come out the same share one.</summary>
        public IReadOnlyList<BrainProgram> Programs => _programs;

        /// <summary>Every NPC of every build, templates included.</summary>
        public IReadOnlyList<NpcDefinition> Npcs => _npcs;

        /// <summary>Loads the catalogs and their words (once; later calls give the same task, unless it failed: then it is tried again).</summary>
        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NpcDatabase));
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
                    var addresses = await _loader.FindAddressesAsync(LoremanNames.NpcCatalogLabel, token);
                    foreach (var address in addresses.OrderBy(a => a, StringComparer.Ordinal))
                    {
                        var catalog = await _loader.LoadAsync<NpcCatalog>(address, token);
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

        private void Add(NpcCatalog catalog)
        {
            var data = catalog.Data;
            if (!_dataOf.ContainsKey(catalog.ProjectGuid)) _dataOf[catalog.ProjectGuid] = data;
            var known = new HashSet<Guid>();
            foreach (var a in _actions) known.Add(a.Id);
            foreach (var q in _queries) known.Add(q.Id);
            foreach (var e in _events) known.Add(e.Id);
            // the same declaration in two builds: the first one counts
            foreach (var a in data.Actions) if (known.Add(a.Id)) _actions.Add(a);
            foreach (var q in data.Queries) if (known.Add(q.Id)) _queries.Add(q);
            foreach (var e in data.Events) if (known.Add(e.Id)) _events.Add(e);
            foreach (var m in data.Markers) if (known.Add(m.Id)) _markers.Add(m);
            foreach (var s in data.Shared) if (known.Add(s.Id)) _shared.Add(s);
            _programs.AddRange(data.Programs);
            foreach (var npc in data.Npcs)
            {
                if (_byId.ContainsKey(npc.Id)) continue; // the same NPC in two builds: the first one counts
                _npcs.Add(npc);
                _byId[npc.Id] = npc;
                _catalogOf[npc.Id] = catalog;
            }
        }

        private void OnTextsChanged() => TextsChanged?.Invoke();

        // ── asking ──

        public bool TryGet(Guid npcId, out NpcDefinition npc) => _byId.TryGetValue(npcId, out npc);

        public bool Contains(Guid npcId) => _byId.ContainsKey(npcId);

        /// <summary>The NPC with this id. Throws when there is none (deleted in Loreman, left out of the build, or the build is not synced): use <see cref="TryGet"/> to ask.</summary>
        public NpcDefinition Get(Guid npcId) =>
            _byId.TryGetValue(npcId, out var npc)
                ? npc
                : throw new KeyNotFoundException("Loreman: there is no NPC " + npcId + (_ready ? " in the project. Was it deleted in Loreman, or left out of the build (a draft)? Sync the build again." : ". The NPCs are not loaded yet: await InitializeAsync()."));

        public NpcDefinition Get(NpcReference reference) => Get(reference.Guid);

        /// <summary>The first NPC with this name in the current language (case does not matter), or null.</summary>
        public NpcDefinition Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var wanted = name.Trim();
            foreach (var npc in _npcs)
                if (string.Equals(NameOf(npc), wanted, StringComparison.OrdinalIgnoreCase)) return npc;
            return null;
        }

        /// <summary>The name of the NPC in the language the player has (the language of the project where there is no translation).</summary>
        public string NameOf(NpcDefinition npc) => TextOf(npc, npc.Name);

        public string DescriptionOf(NpcDefinition npc) => TextOf(npc, npc.Description);

        /// <summary>The name of the speaker of the NPC.</summary>
        public string SpeakerNameOf(NpcDefinition npc) => TextOf(npc, npc.SpeakerName);

        /// <summary>Words of an NPC (a line a brain gives an action, as <c>Args.Line(0)</c>) in the language the player has. An empty string for no text.</summary>
        public string TextOf(NpcDefinition npc, TextKey key) =>
            key.IsNone || npc == null || !_catalogOf.TryGetValue(npc.Id, out var catalog) ? string.Empty : _texts.GetText(catalog.ProjectGuid, key);

        /// <summary>The same for the NPC an instance is (<see cref="NpcInstance.NpcId"/>).</summary>
        public string TextOf(Guid npcId, TextKey key) => _byId.TryGetValue(npcId, out var npc) ? TextOf(npc, key) : string.Empty;

        /// <summary>The catalog an NPC came from (null for one that is not here).</summary>
        public NpcCatalog CatalogOf(Guid npcId) => _catalogOf.TryGetValue(npcId, out var catalog) ? catalog : null;

        /// <summary>
        /// What one Loreman project's build holds (its own declarations, programs and NPCs), or null: the generated table of classes of the project binds these only
        /// (<c>NpcActionRegistry.Register(registry, npcs.DataOf(NpcActionRegistry.ProjectId))</c>), so the table of another project is not told about them.
        /// </summary>
        public NpcBuildData DataOf(Guid projectId) => _dataOf.TryGetValue(projectId, out var data) ? data : null;

        /// <summary>Puts the classes of the game (the table <c>NpcActionRegistry</c> of the generated code) behind the declarations of the build. See <see cref="NpcBinder"/>.</summary>
        public NpcBindReport Bind(NpcRegistry registry, IReadOnlyList<NpcActionBinding> actions, IReadOnlyList<NpcQueryBinding> queries, INpcLog log = null) =>
            NpcBinder.Bind(registry, _actions, _queries, actions, queries, log ?? UnityNpcLog.Instance);

        private void Clear()
        {
            foreach (var catalog in _catalogs) _loader.Release(catalog);
            _catalogs.Clear();
            _actions.Clear();
            _queries.Clear();
            _events.Clear();
            _markers.Clear();
            _shared.Clear();
            _programs.Clear();
            _npcs.Clear();
            _byId.Clear();
            _catalogOf.Clear();
            _dataOf.Clear();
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
