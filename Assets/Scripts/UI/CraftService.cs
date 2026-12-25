using UnityEngine;
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Threading;

using TheRavine.InventoryElements;
using TheRavine.EntityControl;
using TheRavine.ObjectControl;

namespace TheRavine.Inventory
{
    // The craft cells as one attempt: reads the mix, waits its time and asks the server. The inventory changes only by the answer.
    public class CraftService : MonoBehaviour
    {
        [SerializeField] private UIInventory UIInventory;
        [SerializeField] private CraftPresenter craftPresenter;
        [SerializeField] private UIInventorySlot[] craftCells;
        [SerializeField] private UIInventorySlot resultCell;
        private const int Nothing = -1;
        private PlayerEntity player;
        private bool cancel, inProcess;
        private CancellationTokenSource _cts;
        private EventDrivenInventoryProxy inventory;
        private InfoManager infoManager;
        private ObjectSystem objects;
        private Action<CraftOutcome> report, foresee;
        private int foreseen = Nothing;
        private IInventoryItem undelivered;
        public IReadOnlyList<UIInventorySlot> CraftCells => craftCells;
        public UIInventorySlot ResultCell => resultCell;
        public void SetUp(InfoManager infoManager, EventDrivenInventoryProxy inventoryModel, ObjectSystem objects, PlayerEntity player,
            Action<CraftOutcome> report, Action<CraftOutcome> foresee)
        {
            cancel = false;
            inProcess = false;
            _cts = new();

            this.infoManager = infoManager;
            this.objects = objects;
            this.player = player;
            this.report = report;
            this.foresee = foresee;
            foreseen = Nothing;
            inventory = inventoryModel;
        }

        public bool OnInventoryCraftCheck(object sender)
        {
            ShowOldCells(false);
            if (inProcess) return false;
            Deliver();

            bool possible = TryReadMix(out CraftMix mix) && undelivered == null;
            craftPresenter.CraftPossible(possible);
            Foresee(in mix, possible, !ReferenceEquals(sender, this));
            return possible;
        }

        // Told once for every match a known recipe promises, and not over the answer to the last attempt.
        private void Foresee(in CraftMix mix, bool possible, bool tell)
        {
            int now = Nothing;
            CraftOutcome expected = default;
            if (possible && player != null && CraftLaw.Foresee(in mix, default, CraftCatalog.For(objects.infoRegistry), player.ToldRecipes,
                in SimulationRules.Frame, out expected)) now = expected.Number << 8 | expected.Match;
            if (now == foreseen) return;
            foreseen = now;
            if (tell && now != Nothing) foresee?.Invoke(expected);
        }

        // The first cells are the parts; of each at most what one part may hold is used.
        private bool TryReadMix(out CraftMix mix)
        {
            mix = default;
            ref readonly var r = ref SimulationRules.Frame;
            for (int i = 0; i < craftCells.Length && i < CraftMix.MaxParts; i++)
            {
                InventorySlot slot = craftCells[i] != null ? craftCells[i].slot : null;
                if (slot == null || slot.isEmpty) continue;
                if (!slot.quality.IsSound || slot.item.info.prefab == null || !objects.TryGetIdByPrefab(slot.item.info.prefab, out int id) ||
                    objects.GetInfo(id) is not { IsMaterial: true }) return false;

                int part = 0;
                while (part < mix.Count && mix.IdAt(part) != id) part++;
                if (part == mix.Count) mix.Add(id, Math.Min(slot.amount, r.CraftMaxUnitsPerPart));
                else mix.SetUnits(part, Math.Min(mix.UnitsAt(part) + slot.amount, r.CraftMaxUnitsPerPart));
            }
            return mix.TryNormalise(r.CraftMinUnits, r.CraftMaxUnitsPerPart, out mix);
        }

        public void OnCraftAction()
        {
            if (cancel) return;
            if (OnInventoryCraftCheck(this)) CraftProcess().Forget();
        }

        public async UniTaskVoid CraftProcess()
        {
            if (inProcess || !TryReadMix(out CraftMix mix)) return;
            inProcess = true;
            craftPresenter.CraftPossible(false);

            float seconds = CraftLaw.SecondsOf(mix.TotalUnits, in SimulationRules.Frame);
            while (seconds > 0f)
            {
                bool canceled = await UniTask.NextFrame(PlayerLoopTiming.LastPostLateUpdate, _cts.Token, true).SuppressCancellationThrow();
                if (canceled) return;
                if (!craftPresenter.FillProgressBar(Time.deltaTime / seconds)) break;
            }

            Send();
        }

        // The cells are read again: what lies there now is what is asked for.
        private void Send()
        {
            CraftRefusal refusal = !TryReadMix(out CraftMix mix) ? CraftRefusal.BadMix
                : !inventory.HasFreeSlot ? CraftRefusal.NoRoom
                : player == null || !player.RequestCraft(in mix, CraftAmbient.None) ? CraftRefusal.NoStock
                : CraftRefusal.None;
            if (refusal != CraftRefusal.None) Finish(CraftOutcome.Refuse(refusal));
        }

        public void OnResult(in CraftOutcome outcome)
        {
            if (outcome.Made)
            {
                IInventoryItem made = infoManager.GetInventoryItemByInfo(objects.GetInfo(outcome.ResultId)?.InventoryItemInfo, outcome.Units);
                if (made != null) made.state.quality = outcome.Quality;
                undelivered = made;
            }
            Finish(outcome);
        }

        private void Finish(CraftOutcome outcome)
        {
            inProcess = false;
            report?.Invoke(outcome);
            OnInventoryCraftCheck(this);
        }

        // The slot kept free may have been filled while the answer was on its way: then the thing waits for the next one.
        private void Deliver()
        {
            IInventoryItem item = undelivered;
            if (item == null) return;
            undelivered = null;
            if (!inventory.TryToAdd(this, item)) undelivered = item;
        }

        // The body that made it is gone, and its things with it.
        public void Forget() => undelivered = null;

        // Cells that only give back what an old save left in them.
        private void ShowOldCells(bool always)
        {
            for (int i = CraftMix.MaxParts; i < craftCells.Length; i++) ShowOldCell(craftCells[i], always);
            ShowOldCell(resultCell, always);
        }

        private static void ShowOldCell(UIInventorySlot cell, bool always)
        {
            if (cell == null) return;
            bool shown = always || (cell.slot != null && !cell.slot.isEmpty);
            if (cell.gameObject.activeSelf != shown) cell.gameObject.SetActive(shown);
        }

        public void BreakUp()
        {
            cancel = true;
            inProcess = false;
            undelivered = null;
            _cts.Cancel();
            _cts.Dispose();
            // The slots of the next player are collected from the cells that are shown.
            ShowOldCells(true);
        }
    }
}
