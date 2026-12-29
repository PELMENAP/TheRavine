using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    // One short line per result of an act for the colony or the body: a success goes to the event log, a refusal on screen with the denial tone.
    public sealed class ColonyActPresenter
    {
        private readonly HudMessage message;
        private readonly float seconds;

        public ColonyActPresenter(HudMessage message, float seconds)
        {
            this.message = message;
            this.seconds = seconds;
        }

        public void OnBuild(byte result) => Show(HudText.BuildResult(result), HudText.BuildIsQuiet(result));

        public void OnForage(byte result) => Show(HudText.ForageText(result), HudText.ForageIsQuiet(result));

        public void OnMark(byte kind, bool ok) => Show(HudText.MarkResult(kind, ok), ok);

        public void OnDeposit(byte result) => Show(HudText.DepositResult(result), HudText.DepositIsQuiet(result));

        public void OnNothingHeld() => Show(HudText.NothingHeld, false);

        public void OnRest(byte result)
        {
            if (result == (byte)RestResult.Hungry) Show(HudText.RestHungry, false);
        }

        public void OnCourt(byte result)
        {
            if (result != (byte)CourtResult.Queued) Show(HudText.CourtRefusal(result), false);
        }

        // A birth is rare and ends a wait, so it is shown on screen without the denial tone.
        public void OnBirth(byte outcome)
        {
            if (outcome == BirthOutcome.Born) message?.Show(HudText.Birth(outcome), seconds, rank: HudMessage.Priority.World);
            else if (outcome != BirthOutcome.None) Show(HudText.Birth(outcome), false);
        }

        private void Show(string text, bool quiet)
        {
            if (quiet)
            {
                EventJournal.Add(text);
                return;
            }
            if (message == null) return;

            message.Show(text, seconds);
            UISoundSystem.Instance?.PlayDeny();
        }
    }
}
