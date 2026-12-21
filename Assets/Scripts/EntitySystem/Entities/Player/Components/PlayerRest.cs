namespace TheRavine.EntityControl
{
    public enum RestResult : byte
    {
        Started,
        Ended,
        Dead,
        Hungry,
        NotReady,
    }

    // The rest of one body, kept by the server. The toggle starts it for a live body that hunger does not block;
    // a move request above the minimum, hunger and death end it. The sprint flag moves a body only at a speed above the minimum.
    public struct PlayerRest
    {
        public bool Resting { get; private set; }

        public RestResult Toggle(PlayerBody body)
        {
            if (body == null || !body.IsAvailable)
            {
                Resting = false;
                return RestResult.Dead;
            }
            if (Resting)
            {
                Resting = false;
                return RestResult.Ended;
            }
            if (body.RestBlockedByHunger()) return RestResult.Hungry;
            Resting = true;
            return RestResult.Started;
        }

        public bool NoteMove(float speed, float minimum)
        {
            if (!Resting || !(speed > minimum)) return false;
            Resting = false;
            return true;
        }

        // True when the rest ended now; reason is Dead or Hungry.
        public bool Check(PlayerBody body, out RestResult reason)
        {
            reason = RestResult.Started;
            if (!Resting) return false;
            if (body == null || !body.IsAvailable) reason = RestResult.Dead;
            else if (body.RestBlockedByHunger()) reason = RestResult.Hungry;
            else return false;
            Resting = false;
            return true;
        }

        public void Clear() => Resting = false;
    }
}
