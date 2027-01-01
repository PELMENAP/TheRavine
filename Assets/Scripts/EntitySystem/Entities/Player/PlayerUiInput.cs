using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // Gameplay also reads physical keys directly. Stop local control before
    // disabling the map so held movement and attacks are cancelled normally.
    public static class PlayerUiInput
    {
        public static bool CanPlay(PlayerEntity player) => UiFocus.Free && player != null &&
            !player.IsDisposed && player.ControlMode == PlayerControlMode.Active;

        public static PlayerEntity Local()
        {
            if (WorldAuthority.TryGetLocalClientId(out ulong id))
                return ServiceLocator.Players.GetPlayerById(id) as PlayerEntity;
            if (WorldAuthority.Role != WorldRole.Offline) return null;
            var players = ServiceLocator.Players.GetAllPlayers();
            for (int i = 0; i < players.Count; i++)
                if (players[i] is PlayerEntity player && !player.IsDisposed) return player;
            return null;
        }

        public static PlayerEntity BeginTyping(ActionMapController actions)
        {
            PlayerEntity player = Local();
            if (player == null || player.IsDisposed || player.ControlMode != PlayerControlMode.Active) player = null;
            else player.SetControlMode(PlayerControlMode.Dialogue);
            actions.DisableAll();
            actions.EnableUI();
            return player;
        }

        public static void EndTyping(ref PlayerEntity player)
        {
            if (player != null && !player.IsDisposed && player.ControlMode == PlayerControlMode.Dialogue)
                player.SetControlMode(PlayerControlMode.Active);
            player = null;
        }
    }
}
