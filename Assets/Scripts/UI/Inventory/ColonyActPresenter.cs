using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    // One short line per result of a build or a mark: placed, mended and marked quietly, a refusal with its reason and the denial tone.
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

        public void OnMark(byte kind, bool ok) => Show(HudText.MarkResult(kind, ok), ok);

        private void Show(string text, bool quiet)
        {
            if (message == null) return;
            if (quiet)
            {
                if (message.IsShowing) return;
                message.Show(text, seconds);
                return;
            }

            message.Show(text, seconds);
            UISoundSystem.Instance?.PlayDeny();
        }
    }
}
