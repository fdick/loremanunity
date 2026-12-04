using Loreman.Items;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// Sets off when an inventory holds enough of an item: “collect 5 herbs”. With <b>Only When Active</b> it also sets off for items that were collected before the
    /// quest began; with it off it sets off each time the count rises to the number. It looks at the next frame after a change, so loading the quests and the
    /// inventory one after the other does not set it off by what was there before.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Item Trigger")]
    public sealed class QuestItemTrigger : QuestTrigger
    {
        [SerializeField] private InventoryComponent inventory;

        [SerializeField] private ItemReference item;

        [Min(1)]
        [SerializeField] private int count = 1;

        private InventoryComponent _listened;
        private bool _dirty;
        private bool _wasMet;

        public InventoryComponent Inventory
        {
            get => inventory;
            set => inventory = value;
        }

        public ItemReference Item
        {
            get => item;
            set => item = value;
        }

        public int Count
        {
            get => count;
            set => count = Mathf.Max(1, value);
        }

        protected override void OnActivated()
        {
            _listened = inventory != null ? inventory : GetComponent<InventoryComponent>();
            _wasMet = false;
            _dirty = true;
            if (_listened == null)
            {
                Debug.LogWarning("Loreman: the quest item trigger of " + name + " has no Inventory.", this);
                return;
            }
            _listened.Changed += OnInventoryChanged;
        }

        protected override void OnDeactivated()
        {
            if (_listened != null) _listened.Changed -= OnInventoryChanged;
            _listened = null;
        }

        protected override void OnQuestsChanged() => _dirty = true;

        protected override void OnRestored() => _wasMet = false;

        private void OnInventoryChanged(InventoryChange change) => _dirty = true;

        private void Update()
        {
            if (_dirty) Check();
        }

        internal void Check()
        {
            _dirty = false;
            if (Quests == null || _listened == null || !_listened.IsReady || !item.IsSet) return;
            var met = _listened.CountOf(item) >= count;
            var rose = met && !_wasMet;
            _wasMet = met;
            if (met && (OnlyWhenActive || rose) && CanFire) TryFire();
        }
    }
}
