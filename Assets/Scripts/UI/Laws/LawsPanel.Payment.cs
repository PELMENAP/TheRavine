using System;
using System.Globalization;
using UnityEngine.UIElements;
using TheRavine.Base;
using static TheRavine.UI.Laws.LawsView;

namespace TheRavine.UI.Laws
{
    public sealed partial class LawsPanel
    {
        private string amount, offer, refusal;
        private bool viaColony;
        private LawPayment review;
        private Button submit, confirm, cancel;
        private Label after, error, summary;
        private VisualElement controls, confirmation;
        private LobbyAction Act => here.Draft ? LobbyAction.Propose : here.World ? LobbyAction.Oppose : LobbyAction.Support;
        private int Target => here.Draft ? 0 : here.World ? here.Axis : here.Law;
        private int Colony => viaColony ? view.ColonyAuthor : 0;
        private float[] Changes => here.Draft ? delta : null;
        private string Money() => Player.LawsMoney < 0 ? Loc.Get("laws.unavailable") : Loc.Format("laws.money", Player.LawsMoney);

        private void Invalidate()
        {
            review = null;
            refusal = null;
            if (discard)
            {
                discard = false;
                while (banner.childCount > 1) banner.RemoveAt(1);
                nav.parent.SetEnabled(true);
                propose.SetEnabled(true);
                Message("");
            }
            if (confirmation != null)
            {
                Show(confirmation, false);
                Show(submit, true);
            }
        }

        private TextField Field(VisualElement parent, string value, Action<string> change)
        {
            var field = UiKit.Input(parent, 32);
            field.AddToClassList("laws-field");
            field.SetValueWithoutNotify(value);
            field.RegisterCallback<FocusInEvent>(_ => field.AddToClassList("laws-focused"));
            field.RegisterCallback<FocusOutEvent>(_ => field.RemoveFromClassList("laws-focused"));
            field.RegisterValueChangedCallback(e =>
            {
                Invalidate();
                change(e.newValue);
                UpdateValues();
            });
            return field;
        }

        private void BuildPayment()
        {
            controls = Box("ui-row", actions);
            if (solo && view.Economy)
            {
                var route = UiKit.PressKey(controls, viaColony ? "laws.personal" : "laws.via", () =>
                {
                    Invalidate();
                    viaColony = !viaColony;
                    Rebuild(false);
                });
                route.tooltip = Loc.Get("laws.switch");
            }
            if (viaColony && view.Economy)
            {
                Copy(Loc.Get("laws.via") + (Colony == 0 ? "" : " · " + Author(Colony)), controls);
                Copy(Loc.Get("laws.offer"), controls);
                moneyInput = Field(controls, offer ??= "1", value => offer = value);
            }
            if (!here.Draft)
            {
                Copy(Loc.Get(viaColony ? "laws.theirEnergy" : "body.energy"), controls);
                TextField field = null;
                void Adjust(int direction)
                {
                    if (!Number(field.value, out float value)) value = view.MinimumInvestment;
                    field.value = Exact(Math.Max(view.MinimumInvestment, value + direction * Step(view.MinimumInvestment)));
                }
                UiKit.Press(controls, "−", () => Adjust(-1));
                energyInput = field = Field(controls, amount ??= Exact(view.MinimumInvestment), value => amount = value);
                UiKit.Press(controls, "+", () => Adjust(1));
            }
            else Copy(Loc.Format("laws.fee", Exact(view.Proposal)), controls);
            after = UiKit.Text(actions, "", "laws-number");
            error = UiKit.Text(actions, "", "laws-error");
            error.AddToClassList("laws-copy");
            var bottom = Box("ui-row", actions);
            submit = UiKit.PressKey(bottom, here.Draft ? "laws.propose" : here.World ? "laws.oppose" : "laws.support", Review);
            UiKit.MarkAction(submit);
            confirmation = Box("ui-row", bottom);
            confirmation.AddToClassList("ui-grow");
            summary = UiKit.Text(confirmation, "", "laws-title");
            summary.AddToClassList("laws-flex");
            confirm = UiKit.PressKey(confirmation, "laws.confirm", Commit);
            UiKit.MarkAction(confirm);
            cancel = UiKit.PressKey(confirmation, "menu.cancel", () => { Invalidate(); UpdatePayment(); submit.Focus(); });
            Show(confirmation, false);
        }

        private string Check(out float energy, out long coins)
        {
            energy = view.Proposal;
            coins = 0;
            if (stale || !float.IsFinite(energy) || energy < 0) return Loc.Get("laws.loading");
            if (Player.LawsPending) return Loc.Get("laws.pending");
            if (!WorldAuthority.TryGetLocalClientId(out ulong id) || CodexAuthor.ForPlayer(id) != author ||
                !ServiceLocator.Players.TryGetPlayerById(id, out var owner) || !ReferenceEquals(owner, Player) || Player.IsDisposed)
                return Loc.Get("laws.unavailable");
            if (!viaColony && (!WorldAuthority.IsSoloAuthority || service == null ||
                !ServiceLocator.Services.TryGet(out WorldCodexService current) || !ReferenceEquals(current, service)))
                return Error(CodexError.NotAuthority);
            if (viaColony && !view.Economy) return Loc.Get("laws.solo");
            if (here.Draft)
            {
                if (draftError != null) return draftError;
                if (view.Laws.Length >= view.Capacity) return Error(CodexError.CodexFull);
                if (service != null)
                {
                    var problem = service.Check(delta);
                    if (problem != CodexError.None) return Error(problem);
                    if (SimulationRules.Active.CodexProposeCost != energy) return Loc.Get("laws.changedCost");
                }
            }
            else
            {
                if (!Number(amount, out energy) || energy <= 0) return Error(CodexError.BadValue);
                if (energy < view.MinimumInvestment) return Loc.Format("laws.minimum", Exact(view.MinimumInvestment));
                if (!here.World)
                {
                    if (view.IndexOf(Target) < 0 || service != null && !service.TryGetLaw(Target, out _)) return Error(CodexError.NoSuchLaw);
                    if (CodexMath.Cost(LawRecord.DeltaReadOnly(in view.Laws[view.IndexOf(Target)]), view.Prices) > view.Budget)
                        return Error(CodexError.Inadmissible);
                }
            }
            if (viaColony)
            {
                if (Colony == 0) return Loc.Get("laws.NoColony");
                if (!long.TryParse(offer, NumberStyles.None, CultureInfo.InvariantCulture, out coins) || coins < 1)
                    return Loc.Get("laws.BadRequest");
                if (Player.LawsMoney < 0) return Loc.Get("laws.unavailable");
                if (coins > Player.LawsMoney) return Loc.Get("laws.NoMoney");
            }
            else if (energy > service.Balance(author)) return Error(CodexError.InsufficientEnergy);
            return null;
        }

        private static string Error(CodexError code) => Loc.Get("laws.error." + code);

        private void UpdatePayment()
        {
            if (discard) return;
            bool waiting = Player.LawsPending;
            detail.SetEnabled(!waiting);
            nav.SetEnabled(!waiting);
            propose.SetEnabled(!waiting && !here.Draft);
            back.SetEnabled(!waiting);
            if (actions.childCount == 0)
            {
                if (waiting) Message(Loc.Get("laws.pending"));
                return;
            }
            Show(controls, !viaColony || view.Economy);
            controls.SetEnabled(!waiting);
            string problem = Check(out float energy, out long coins);
            if (problem != null && review != null) Invalidate();
            string reason = waiting ? Loc.Get("laws.pending") : refusal ?? problem ?? "";
            Set(error, reason);
            Show(error, reason.Length > 0);
            error.EnableInClassList("laws-error", !waiting);
            string remaining = "";
            if (viaColony && Player.LawsMoney >= coins && coins > 0)
                remaining = Loc.Format("laws.balance", Money(), Player.LawsMoney - coins);
            else if (!viaColony && service != null && energy >= 0 && energy <= service.Balance(author))
                remaining = Loc.Format("laws.balance", Loc.Format("laws.energy", Exact(service.Balance(author))),
                    Exact(service.Balance(author) - energy));
            Set(after, remaining);
            Show(after, remaining.Length > 0);
            submit.SetEnabled(problem == null);
            moneyInput?.EnableInClassList("laws-danger", viaColony && (coins < 1 || coins > Player.LawsMoney) && Colony != 0 && !waiting);
            energyInput?.EnableInClassList("laws-danger", !waiting && (!Number(amount, out float value) || value < view.MinimumInvestment));
            Show(submit, review == null);
            Show(confirmation, review != null);
        }

        private void Review()
        {
            if (review != null || discard || Player.LawsPending || !IsOpen) return;
            refusal = Check(out float energy, out long coins);
            if (refusal != null) { UpdatePayment(); return; }
            review = new LawPayment(Act, Target, author, Colony, energy, coins, Changes);
            string target = here.Draft ? Loc.Get("laws.draft") : here.World ? Loc.Format("laws.reviewAxis", Axis(here.Axis)) :
                Loc.Format("laws.reviewLaw", here.Law);
            Set(summary, viaColony ? Loc.Format("laws.reviewVia", target, coins, Author(Colony), Exact(energy))
                : Loc.Format("laws.review", target, Exact(energy)));
            UpdatePayment();
            if (here.Draft)
            {
                directions.schedule.Execute(() => { if (here.Draft && review != null) detail.ScrollTo(directions); });
            }
            cancel.Focus();
        }

        private void Commit()
        {
            var intent = review;
            if (intent == null || discard || Player.LawsPending || !IsOpen || !UiFocus.Owns(this)) return;
            Invalidate();
            refusal = Check(out float energy, out long coins);
            if (refusal != null || !intent.Take(Act, Target, author, Colony, energy, coins, Changes))
            {
                refusal ??= Loc.Get("laws.changedCost");
                UpdatePayment();
                return;
            }
            if (viaColony)
            {
                if (!Player.RequestLawPayment(intent.Action, intent.Target, intent.Delta, intent.Energy, intent.Offer, intent.Colony))
                    refusal = Loc.Get("laws.unavailable");
                UpdatePayment();
                ReceivePayment();
                return;
            }
            CodexError problem;
            int id = 0;
            bool ok = intent.Action switch
            {
                LobbyAction.Propose => service.TryPropose(author, intent.Delta, out id, out problem),
                LobbyAction.Support => service.TryInvest(author, intent.Target, intent.Energy, out problem),
                _ => service.TryOppose(author, intent.Target, intent.Energy, out problem)
            };
            if (ok) Accepted(id);
            else { refusal = Error(problem); UpdatePayment(); }
        }

        private int expectedLaw;
        private void ReceivePayment()
        {
            if (Player.TakeLawResult(out LobbyResultEvent reply))
            {
                var result = (LobbyResult)reply.Result;
                Invalidate();
                Message("");
                if (result == LobbyResult.Accepted) Accepted(reply.LawId);
                else
                {
                    refusal = result == LobbyResult.Refused ? Error((CodexError)reply.Error) : Loc.Get("laws." + result);
                    if (reply.Asked > 0) refusal += " " + Loc.Format("laws.asked", reply.Asked);
                    if (actions.childCount == 0) Message(refusal, true);
                    UpdatePayment();
                }
            }
            if (expectedLaw > 0 && view.IndexOf(expectedLaw) >= 0)
            {
                int id = expectedLaw;
                expectedLaw = 0;
                search.SetValueWithoutNotify("");
                Select(id, false, false);
                if (rows.TryGetValue(id, out var selected))
                    selected.schedule.Execute(() => { if (selected.panel != null) list.ScrollTo(selected); });
                Message(Loc.Format("laws.acceptedId", id));
            }
        }

        private void Accepted(int id)
        {
            if (id > 0)
            {
                draft.Clear();
                history.Clear();
                expectedLaw = id;
                here = new Location { Detail = true };
                expired = false;
                amount = offer = null;
                Invalidate();
                Rebuild(true);
            }
            Message(id > 0 ? "" : Loc.Get("laws.accepted"));
            UpdatePayment();
        }
    }
}
