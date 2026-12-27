using UnityEngine;
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Threading;

using TheRavine.Base;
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
        private CraftPanel panel;
        private CraftAmbient ambient;
        // The answer to the last request that was turned down, until the cells change.
        private CraftRefusal refusal;
        // The panel stays with the result after the cells are empty, until the inventory is closed.
        private bool resultSeen;
        private bool cellsShown;
        public bool ReadoutShown => panel != null && panel.IsShown;
        public IReadOnlyList<UIInventorySlot> CraftCells => craftCells;
        public UIInventorySlot ResultCell => resultCell;
        private UnityEngine.UIElements.VisualElement readout;

        public void Build(UnityEngine.UIElements.VisualElement parent, UnityEngine.UIElements.VisualElement actions)
        {
            readout = parent;
            craftPresenter.Build(actions, OnCraftAction);
        }

        public void Show(bool shown) => craftPresenter.Show(shown);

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
            ambient = CraftAmbient.None;
            refusal = CraftRefusal.None;
            resultSeen = false;
            panel = CraftPanel.Create(RefreshReadout, ChooseAmbient, readout);
            craftPresenter.ShownChanged += OnCellsShown;
            cellsShown = craftPresenter.Shown;
        }

        public bool OnInventoryCraftCheck(object sender)
        {
            ShowOldCells(false);
            if (!ReferenceEquals(sender, this)) refusal = CraftRefusal.None;
            if (inProcess)
            {
                RefreshReadout();
                return false;
            }
            Deliver();

            bool possible = TryReadMix(out CraftMix mix) && undelivered == null;
            craftPresenter.CraftPossible(possible);
            RefreshReadout();
            Foresee(in mix, possible, !ReferenceEquals(sender, this) && !ReadoutShown);
            return possible;
        }

        private void OnCellsShown(bool shown)
        {
            cellsShown = shown;
            if (!shown) resultSeen = false;
            RefreshReadout();
        }

        private void ChooseAmbient(CraftAmbient chosen)
        {
            if (inProcess) return;
            ambient = chosen;
            refusal = CraftRefusal.None;
            RefreshReadout();
        }

        // Empty cells with nothing to tell show nothing. A choice lasts while its surroundings are there and the readout is seen.
        private void RefreshReadout()
        {
            if (panel == null) return;
            if (!cellsShown || !UiElements.State.IsOn(UiElement.CraftReadout))
            {
                HideReadout();
                return;
            }
            CraftRefusal lack = ReadMix(1, out CraftMix mix);
            bool empty = lack == CraftRefusal.BadMix;
            if (empty && !inProcess && !resultSeen)
            {
                HideReadout();
                return;
            }

            ref readonly var r = ref SimulationRules.Frame;
            CraftSurroundings present = player.ToldSurroundings;
            if (!inProcess && !(present.Of(ambient) > 0f)) ambient = CraftAmbient.None;
            if (empty) lack = CraftRefusal.None;
            else if (lack == CraftRefusal.None && mix.TotalUnits < r.CraftMinUnits) lack = CraftRefusal.BadMix;

            CraftCatalog catalog = CraftCatalog.For(objects.infoRegistry);
            MaterialVector shift = CraftLaw.ShiftOf(ambient, present.Of(ambient), in r);
            CraftReading reading = CraftView.Read(lack, in mix, in shift, catalog, player.ToldRecipes, in r);
            panel.SetReading(in reading, catalog, refusal, reading.Known ? TitleOf(catalog.At(reading.Recipe).ResultId) : null);
            panel.SetSurroundings(present, ambient, !inProcess);
            panel.Show();
        }

        private void HideReadout()
        {
            if (!inProcess) ambient = CraftAmbient.None;
            panel.Hide();
        }

        private string TitleOf(int objectId) => objects.GetInfo(objectId)?.InventoryItemInfo?.title;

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

        private bool TryReadMix(out CraftMix mix) => ReadMix(SimulationRules.Frame.CraftMinUnits, out mix) == CraftRefusal.None;

        // The first cells are the parts; of each at most what one part may hold is used.
        private CraftRefusal ReadMix(int minUnits, out CraftMix mix)
        {
            mix = default;
            ref readonly var r = ref SimulationRules.Frame;
            for (int i = 0; i < craftCells.Length && i < CraftMix.MaxParts; i++)
            {
                InventorySlot slot = craftCells[i] != null ? craftCells[i].slot : null;
                if (slot == null || slot.isEmpty) continue;
                if (!slot.quality.IsSound || slot.item.info.prefab == null || !objects.TryGetIdByPrefab(slot.item.info.prefab, out int id) ||
                    objects.GetInfo(id) is not { IsMaterial: true })
                {
                    mix = default;
                    return CraftRefusal.NotMaterial;
                }

                int part = 0;
                while (part < mix.Count && mix.IdAt(part) != id) part++;
                if (part == mix.Count) mix.Add(id, Math.Min(slot.amount, r.CraftMaxUnitsPerPart));
                else mix.SetUnits(part, Math.Min(mix.UnitsAt(part) + slot.amount, r.CraftMaxUnitsPerPart));
            }
            return mix.TryNormalise(minUnits, r.CraftMaxUnitsPerPart, out mix) ? CraftRefusal.None : CraftRefusal.BadMix;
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
            refusal = CraftRefusal.None;
            craftPresenter.CraftPossible(false);
            RefreshReadout();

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
            CraftRefusal local = !TryReadMix(out CraftMix mix) ? CraftRefusal.BadMix
                : !inventory.HasFreeSlot ? CraftRefusal.NoRoom
                : player == null || !player.RequestCraft(in mix, ambient) ? CraftRefusal.NoStock
                : CraftRefusal.None;
            if (local != CraftRefusal.None) Finish(CraftOutcome.Refuse(local));
        }

        public void OnResult(in CraftOutcome outcome, int put, int back)
        {
            if (outcome.Made)
            {
                IInventoryItem made = infoManager.GetInventoryItemByInfo(objects.GetInfo(outcome.ResultId)?.InventoryItemInfo, outcome.Units);
                if (made != null) made.state.quality = outcome.Quality;
                undelivered = made;
            }
            if (!outcome.Refused)
            {
                resultSeen = cellsShown;
                if (panel != null) panel.SetResult(in outcome, TitleOf(outcome.ResultId), back, put);
            }
            Finish(outcome);
        }

        private void Finish(CraftOutcome outcome)
        {
            inProcess = false;
            refusal = outcome.Refusal;
            UISoundSystem.Instance?.Play(CraftView.ToneOf(in outcome));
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
            if (cell.View != null) UiKit.Show(cell.View, shown);
        }

        public void BreakUp()
        {
            cancel = true;
            inProcess = false;
            undelivered = null;
            craftPresenter.ShownChanged -= OnCellsShown;
            if (panel != null) panel.Close();
            panel = null;
            _cts.Cancel();
            _cts.Dispose();
            // The slots of the next player are collected from the cells that are shown.
            ShowOldCells(true);
        }
    }
}
