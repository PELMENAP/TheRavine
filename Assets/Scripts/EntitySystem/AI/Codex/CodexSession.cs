namespace TheRavine.EntitySystem.AI.Codex
{
    // Reads live for one window. A paid request lives for the connection and is consumed only once.
    public sealed class CodexSession
    {
        private uint sequence, pending, lastReceived;
        private LobbyAction action;
        private LobbyResultEvent? receipt;
        public uint Opening { get; private set; }
        public bool Open { get; private set; }
        public bool Pending => pending != 0 || receipt.HasValue;

        public void Watch(bool open)
        {
            Open = open;
            Opening++;
        }

        public bool Accepts(uint opening) => Open && opening == Opening;

        public uint Begin(LobbyAction requested)
        {
            if (!Open || Pending) return 0;
            if (++sequence == 0) sequence++;
            action = requested;
            pending = sequence;
            return pending;
        }

        // Server side. Reliable requests are ordered. Zero is reserved for the terminal.
        public bool Admit(uint serial)
        {
            if (serial == 0 || lastReceived != 0 && unchecked((int)(serial - lastReceived)) <= 0) return false;
            lastReceived = serial;
            return true;
        }

        public bool Receive(uint serial, LobbyResultEvent result)
        {
            if (serial == 0 || serial != pending) return false;
            pending = 0;
            // A successful investment also returns a law id, but it does not create a law.
            if (action != LobbyAction.Propose) result.LawId = 0;
            receipt = result;
            return true;
        }

        public bool Take(out LobbyResultEvent result)
        {
            result = receipt.GetValueOrDefault();
            if (!receipt.HasValue) return false;
            receipt = null;
            return true;
        }

        public void Disconnect()
        {
            Watch(false);
            pending = lastReceived = 0;
            receipt = null;
        }
    }
}
