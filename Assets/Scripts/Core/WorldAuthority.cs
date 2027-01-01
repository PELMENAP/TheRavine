using System.Collections.Generic;
using Unity.Netcode;

namespace TheRavine.Base
{
    public enum WorldRole { Offline, Host, Server, Replica }

    public static class WorldAuthority
    {
        private static bool replicaSession;
        public static void SetReplicaSession(bool replica) => replicaSession = replica;

        // A replica stays a replica until the session is torn down, so a stopped transport
        // never turns it into an offline authority.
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

        // A host counts itself among the connected ids and a dedicated server does not:
        // tell the local peer apart by identity, not by list size.
        public static int CountRemotePeers(IReadOnlyList<ulong> connected, ulong serverClientId)
        {
            int remote = 0;
            for (int i = 0; i < connected.Count; i++)
                if (connected[i] != serverClientId) remote++;
            return remote;
        }

        public static bool HasPeers(bool listening, bool isServer, int remoteClients) =>
            listening && (!isServer || remoteClients > 0);

        public static bool HasRemotePeers
        {
            get
            {
                NetworkManager network = NetworkManager.Singleton;
                if (network == null || !network.IsListening) return false;
                return HasPeers(true, network.IsServer, network.IsServer ? CountRemotePeers(network.ConnectedClientsIds, NetworkManager.ServerClientId) : 0);
            }
        }

        public static bool Solo(WorldRole role, bool hasPeers) => role != WorldRole.Replica && !hasPeers;

        public static bool IsSoloAuthority => Solo(Role, HasRemotePeers);
    }
}
