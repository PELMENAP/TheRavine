using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    // One short line per result of a build, a mark or a meal: what went well only in the event log, a refusal on screen with the denial tone.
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
