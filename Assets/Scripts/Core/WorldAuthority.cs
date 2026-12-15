using Unity.Netcode;

namespace TheRavine.Base
{
    public enum WorldRole { Offline, Host, Server, Replica }

    public static class WorldAuthority
    {
        private static bool replicaSession;
        public static void SetReplicaSession(bool replica) => replicaSession = replica;

        // The one decision every role query reads. A replica session stays a replica from the moment the client starts until the
        // session is torn down, so a stopped transport (challenge retry, lost connection, shutdown) never turns it into an
        // offline authority. Offline, host and dedicated server are the authorities.
        public static WorldRole RoleOf(bool replica, bool hasNetwork, bool listening, bool isServer, bool isClient)
        {
            if (replica) return WorldRole.Replica;
            if (!hasNetwork || !listening) return WorldRole.Offline;
            if (isServer) return isClient ? WorldRole.Host : WorldRole.Server;
            return WorldRole.Replica;
        }

        public static WorldRole Role
        {
            get
            {
                NetworkManager network = NetworkManager.Singleton;
                return network == null ? RoleOf(replicaSession, false, false, false, false)
                    : RoleOf(replicaSession, true, network.IsListening, network.IsServer, network.IsClient);
            }
        }

        public static bool IsRemoteClient => Role == WorldRole.Replica;

        public static bool TryGetLocalClientId(out ulong clientId)
        {
            NetworkManager network = NetworkManager.Singleton;
            if (network != null && network.IsClient)
            {
                clientId = network.LocalClientId;
                return true;
            }
            clientId = default;
            return false;
        }

        public static bool UsesFirstPlayerAsViewer
        {
            get
            {
                WorldRole role = Role;
                return role == WorldRole.Offline || role == WorldRole.Server;
            }
        }

        public static bool IsAuthority => Role != WorldRole.Replica;

        public static bool HasRemotePeers
        {
            get
            {
                NetworkManager network = NetworkManager.Singleton;
                if (network == null || !network.IsListening)
                    return false;

                return !network.IsServer || network.ConnectedClientsIds.Count > 1;
            }
        }
    }
}
