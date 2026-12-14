namespace TheRavine.Base
{
    // The settings the player has accepted, shared by every controller of the process. The controller is recreated when the scene
    // services are rebuilt; the replacement starts from the latest accepted selection and not from the defaults, and every write
    // is ordered by the ticket of the edit it carries, so a delayed write or a late flush of an old owner cannot replace a newer one.
    public sealed class SettingsLedger
    {
        private GlobalSettings _accepted;
        private long _ticket;

        public SettingsWriteSequencer Writes { get; } = new();

        public static SettingsLedger Process { get; private set; } = new();

        public static void ResetProcess() => Process = new SettingsLedger();

        public bool HasAccepted => _accepted != null;
        public long AcceptedTicket => _ticket;
        public bool HasUnstored => _accepted != null && _ticket > Writes.StoredTicket;

        public GlobalSettings Latest() => _accepted?.Clone();

        // The snapshot is never modified after it is recorded, so a write that runs later reads what was accepted.
        public GlobalSettings AcceptedSnapshot => _accepted;

        public long Record(GlobalSettings settings)
        {
            _accepted = settings.Clone();
            _ticket = Writes.Stamp();
            return _ticket;
        }
    }
}
