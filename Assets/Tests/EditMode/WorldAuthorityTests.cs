using NUnit.Framework;
using TheRavine.Base;

public class WorldAuthorityTests
{
    [Test]
    public void NoNetworkSessionHasNoRemotePeers()
    {
        Assert.IsFalse(WorldAuthority.HasRemotePeers);
        Assert.IsTrue(WorldAuthority.IsAuthority);
    }

    [TearDown]
    public void TearDown() => WorldAuthority.SetReplicaSession(false);

    // replica session, network exists, listening, server, client
    [TestCase(false, false, false, false, false, WorldRole.Offline, TestName = "NoNetworkIsOffline")]
    [TestCase(false, true, false, false, false, WorldRole.Offline, TestName = "StoppedTransportOfflineSessionStaysAuthority")]
    [TestCase(false, true, true, true, true, WorldRole.Host, TestName = "HostIsAuthority")]
    [TestCase(false, true, true, true, false, WorldRole.Server, TestName = "DedicatedServerIsAuthority")]
    [TestCase(false, true, true, false, true, WorldRole.Replica, TestName = "ConnectedClientIsReplica")]
    [TestCase(true, false, false, false, false, WorldRole.Replica, TestName = "ReplicaBeforeTheNetworkExists")]
    [TestCase(true, true, false, false, false, WorldRole.Replica, TestName = "ReplicaWhileTheTransportRestartsForTheChallenge")]
    [TestCase(true, true, false, false, false, WorldRole.Replica, TestName = "ReplicaAfterTransportLoss")]
    [TestCase(true, true, true, false, true, WorldRole.Replica, TestName = "EstablishedReplica")]
    [TestCase(false, true, true, false, false, WorldRole.Replica, TestName = "ListeningWithoutARoleIsNeverAnAuthority")]
    public void RoleFollowsTheSessionAndTheTransport(bool replica, bool network, bool listening, bool server, bool client, WorldRole expected) =>
        Assert.AreEqual(expected, WorldAuthority.RoleOf(replica, network, listening, server, client));

    [Test]
    public void AReplicaSessionIsNotAnAuthorityWhileNoTransportIsRunning()
    {
        WorldAuthority.SetReplicaSession(true);
        Assert.IsTrue(WorldAuthority.IsRemoteClient);
        Assert.IsFalse(WorldAuthority.IsAuthority);
        Assert.IsFalse(WorldAuthority.UsesFirstPlayerAsViewer);
    }

    [Test]
    public void LeavingTheReplicaSessionRestoresOfflineAuthority()
    {
        WorldAuthority.SetReplicaSession(true);
        WorldAuthority.SetReplicaSession(false);
        Assert.IsTrue(WorldAuthority.IsAuthority);
        Assert.IsFalse(WorldAuthority.IsRemoteClient);
        Assert.IsTrue(WorldAuthority.UsesFirstPlayerAsViewer);
    }
}
