using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;

[Category("Regression")]
public class WorldRegistryPathTests
{
    [Test]
    public void ConnectionProtocolUsesTheCurrentVersion()
    {
        var type = Type.GetType("NetworkConnectionManager, Assembly-CSharp");
        Assert.IsNotNull(type);
        var version = type.GetField("ProtocolVersion");
        Assert.IsNotNull(version);
        Assert.AreEqual((ushort)17, version.GetRawConstantValue());
    }

    private static string Root => Path.GetFullPath(Path.Combine(Application.persistentDataPath, "worlds"));

    [Test]
    public void ValidNameResolvesDirectlyUnderTheWorldsRoot()
    {
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory("world one", out var path));
        Assert.AreEqual(Path.Combine(Root, "world one"), path);
    }

    [TestCase("..")]
    [TestCase(".")]
    [TestCase("../outside")]
    [TestCase("..\\outside")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    [TestCase("/etc")]
    [TestCase("\\\\server\\share")]
    [TestCase("C:\\Windows")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(" world")]
    [TestCase("world ")]
    [TestCase(null)]
    public void NamesThatCouldEscapeTheRootAreRefused(string name)
    {
        Assert.IsFalse(WorldRegistry.TryGetSafeWorldDirectory(name, out var path), name);
        Assert.IsNull(path);
    }

    [Test]
    public void OverlongAndControlCharacterNamesAreRefused()
    {
        Assert.IsFalse(WorldRegistry.TryGetSafeWorldDirectory(new string('a', 5000), out _));
        Assert.IsFalse(WorldRegistry.TryGetSafeWorldDirectory("bad\0name", out _));
    }
    [Test]
    public void ProfileAdmissionMessagesRoundTripAndRejectMalformedInput()
    {
        string world = Guid.NewGuid().ToString("N");
        string legacy = "old_world";
        byte[] nonce = new byte[PlayerProfileStore.TokenBytes];
        byte[] proof = new byte[PlayerProfileStore.TokenBytes];
        nonce[0] = 4;
        proof[0] = 9;
        Guid profileId = Guid.NewGuid();
        string reason = PlayerAdmissionProtocol.CreateChallengeReason(world, legacy, nonce);
        Assert.IsTrue(PlayerAdmissionProtocol.TryReadChallengeReason(reason, out string decodedWorld, out string decodedLegacy, out byte[] decodedNonce));
        Assert.AreEqual(world, decodedWorld);
        Assert.AreEqual(legacy, decodedLegacy);
        CollectionAssert.AreEqual(nonce, decodedNonce);
        Assert.IsFalse(PlayerAdmissionProtocol.TryReadChallengeReason(reason + ":extra", out _, out _, out _));
        Assert.IsFalse(PlayerAdmissionProtocol.TryReadChallengeReason(new string('x', 513), out _, out _, out _));
        byte[] request = PlayerAdmissionProtocol.CreateRequest(nonce, profileId, proof);
        Assert.IsTrue(PlayerAdmissionProtocol.TryReadRequest(request, out byte[] decodedChallenge, out Guid decodedProfile, out byte[] decodedProof));
        CollectionAssert.AreEqual(nonce, decodedChallenge);
        Assert.AreEqual(profileId, decodedProfile);
        CollectionAssert.AreEqual(proof, decodedProof);
        Array.Resize(ref request, request.Length - 1);
        Assert.IsFalse(PlayerAdmissionProtocol.TryReadRequest(request, out _, out _, out _));
    }

    [Test]
    public void AdmissionReservesOnlyVerifiedProfilesAndReleasesUnclaimedSessions()
    {
        string world = "reserve_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var sessions = new PlayerProfileSessions(new PlayerProfileStore(world));
            Assert.IsTrue(sessions.TryIssue(1, out var original, out byte[] token));
            Assert.IsTrue(sessions.Detach(1));
            Assert.IsTrue(sessions.TryCreateChallenge(9, 5, 2, out byte[] nonce));
            byte[] wrongToken = (byte[])token.Clone();
            wrongToken[0] ^= 1;
            byte[] wrongProof = PlayerProfileStore.CreateProof(wrongToken, nonce);
            Assert.IsFalse(PlayerAdmissionReservations.TryReserve(2, sessions, original.Id, nonce, wrongProof, 10));
            byte[] proof = PlayerProfileStore.CreateProof(token, nonce);
            Assert.IsFalse(PlayerAdmissionReservations.TryReserve(2, sessions, original.Id, nonce, proof, 10));
            Assert.IsTrue(sessions.TryCreateChallenge(10, 5, 2, out nonce));
            proof = PlayerProfileStore.CreateProof(token, nonce);
            Assert.IsTrue(PlayerAdmissionReservations.TryReserve(2, sessions, original.Id, nonce, proof, 11));
            Assert.IsFalse(PlayerAdmissionReservations.TryReserve(3, sessions, original.Id, nonce, proof, 11));
            Assert.IsTrue(PlayerAdmissionReservations.TryClaim(2, sessions, out var claimed));
            Assert.AreEqual(original.Id, claimed.Id);
            PlayerAdmissionReservations.Release(2);
            Assert.IsTrue(sessions.TryGet(2, out _));
            Assert.IsTrue(sessions.Detach(2));
            Assert.IsTrue(sessions.TryCreateChallenge(12, 5, 2, out nonce));
            proof = PlayerProfileStore.CreateProof(token, nonce);
            Assert.IsTrue(PlayerAdmissionReservations.TryReserve(4, sessions, original.Id, nonce, proof, 13));
            PlayerAdmissionReservations.Release(4);
            Assert.IsTrue(sessions.TryAttach(5, original.Id, token, out _));
        }
        finally
        {
            PlayerAdmissionReservations.Clear();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void ProfileChallengesAreBoundedExpiringAndSingleUse()
    {
        string world = "challenge_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var sessions = new PlayerProfileSessions(new PlayerProfileStore(world));
            Assert.IsTrue(sessions.TryCreateChallenge(10, 5, 1, out byte[] first));
            Assert.IsFalse(sessions.TryCreateChallenge(11, 5, 1, out _));
            Assert.IsTrue(sessions.ConsumeChallenge(first, 12));
            Assert.IsFalse(sessions.ConsumeChallenge(first, 12));
            Assert.IsTrue(sessions.TryCreateChallenge(12, 5, 1, out byte[] expired));
            Assert.IsFalse(sessions.ConsumeChallenge(expired, 17));
            Assert.IsTrue(sessions.TryCreateChallenge(18, 5, 1, out byte[] cancelled));
            sessions.CancelChallenge(cancelled);
            Assert.IsFalse(sessions.ConsumeChallenge(cancelled, 19));
            Assert.IsTrue(sessions.TryCreateChallenge(20, 1, 1, out _));
            Assert.IsTrue(sessions.TryCreateChallenge(22, 1, 1, out _));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void PlayerProfilesRequireTheirOwnTokensAndRemainBoundToTheirWorld()
    {
        string world = "pt_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        string otherWorld = world + "_other";
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(otherWorld, out string otherRoot));
        try
        {
            var store = new PlayerProfileStore(world);
            var first = store.Issue(out byte[] firstToken);
            var second = store.Issue(out byte[] secondToken);
            first.HasBody = true;
            first.Position = new WorldState.Vec3(new Vector3(1f, 2f, 3f));
            first.Health = 12f;
            first.Energy = 7f;
            first.Skills = new PlayerSkillSave
            {
                skillCount = 2, genes = new float[6], forest = new float[4],
                levels = new[] { 1f, 2f }, peaks = new[] { 3f, 4f }, active = new ulong[] { 1, 2 },
                bridges = new ushort[] { 5 }, phiPeak = 4f, autoMode = true, xpPool = 7.25f
            };
            first.HasInventoryLayout = true;
            first.Inventory = new[]
            {
                new SerializableInventorySlot { title = "stone", amount = 3, isEmpty = false, maxStack = 16 },
                new SerializableInventorySlot(),
                new SerializableInventorySlot { title = "stone", amount = 4, isEmpty = false, maxStack = 16 }
            };
            second.HasBody = true;
            second.Position = new WorldState.Vec3(new Vector3(9f, 8f, 7f));
            second.Inventory = new[] { new SerializableInventorySlot { title = "wood", amount = 4, isEmpty = false } };
            store.Save(first);
            store.Save(second);

            Assert.IsFalse(store.Authenticate(first.Id, secondToken, out _));
            Assert.IsFalse(new PlayerProfileStore(otherWorld).Authenticate(first.Id, firstToken, out _));
            Assert.IsTrue(store.Authenticate(second.Id, secondToken, out var loadedSecond));
            Assert.IsTrue(store.Authenticate(first.Id, firstToken, out var loadedFirst));
            Assert.AreEqual("wood", loadedSecond.Inventory[0].title);
            Assert.AreEqual(9f, loadedSecond.Position.x);
            Assert.AreEqual("stone", loadedFirst.Inventory[0].title);
            Assert.AreEqual(16, loadedFirst.Inventory[0].maxStack);
            Assert.IsTrue(loadedFirst.HasInventoryLayout);
            Assert.IsTrue(loadedFirst.Inventory[1].isEmpty);
            Assert.AreEqual(4, loadedFirst.Inventory[2].amount);
            Assert.AreEqual(1f, loadedFirst.Position.x);
            Assert.AreEqual(12f, loadedFirst.Health);
            Assert.AreEqual(7f, loadedFirst.Energy);
            CollectionAssert.AreEqual(new[] { 1f, 2f }, loadedFirst.Skills.levels);
            CollectionAssert.AreEqual(new ushort[] { 5 }, loadedFirst.Skills.bridges);
            Assert.IsTrue(loadedFirst.Skills.autoMode);
            Assert.AreEqual(7.25f, loadedFirst.Skills.xpPool);
            var sessions = new PlayerProfileSessions(store);
            Assert.IsTrue(sessions.TryAttach(100, first.Id, firstToken, out _));
            Assert.IsFalse(sessions.TryAttach(101, first.Id, firstToken, out _));
            Assert.IsTrue(sessions.TryAttach(102, second.Id, secondToken, out _));
            Assert.IsTrue(sessions.Detach(100));
            Assert.IsTrue(sessions.Detach(102));
            byte[] challenge = new byte[PlayerProfileStore.TokenBytes];
            challenge[0] = 17;
            byte[] firstProof = PlayerProfileStore.CreateProof(firstToken, challenge);
            byte[] secondProof = PlayerProfileStore.CreateProof(secondToken, challenge);
            byte[] differentChallenge = (byte[])challenge.Clone();
            differentChallenge[0]++;
            Assert.IsFalse(sessions.TryAttachProof(199, first.Id, differentChallenge, firstProof, out _));
            Assert.IsFalse(sessions.TryAttachProof(199, first.Id, challenge, secondProof, out _));
            Assert.IsTrue(sessions.TryAttachProof(200, second.Id, challenge, secondProof, out var rejoinedSecond));
            Assert.IsTrue(sessions.TryAttachProof(201, first.Id, challenge, firstProof, out var rejoinedFirst));
            Assert.AreEqual("wood", rejoinedSecond.Inventory[0].title);
            Assert.AreEqual("stone", rejoinedFirst.Inventory[0].title);
            Assert.IsTrue(rejoinedFirst.Inventory[1].isEmpty);
            Assert.AreEqual(4, rejoinedFirst.Inventory[2].amount);
            rejoinedFirst.Inventory[0].amount = 2;
            Assert.IsTrue(sessions.DeferSaveAndDetach(201));
            Assert.IsTrue(sessions.TryAttachProof(202, first.Id, challenge, firstProof, out var recovered));
            Assert.AreEqual(2, recovered.Inventory[0].amount);
            Assert.IsTrue(store.Authenticate(first.Id, firstToken, out var persisted));
            Assert.AreEqual(2, persisted.Inventory[0].amount);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (Directory.Exists(otherRoot)) Directory.Delete(otherRoot, true);
        }
    }

    private static void WriteLegacyProfile(string root, PlayerProfileData profile, int version)
    {
        string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(0x46505256);
        writer.Write(version);
        writer.Write(profile.Id.ToByteArray());
        writer.Write(profile.TokenHash);
        writer.Write(profile.HasBody);
        writer.Write(profile.Position.x);
        writer.Write(profile.Position.y);
        writer.Write(profile.Position.z);
        writer.Write(profile.Health);
        writer.Write(profile.Energy);
        writer.Write(profile.Inventory.Length);
        foreach (var slot in profile.Inventory)
        {
            writer.Write(slot.isEmpty);
            writer.Write(slot.amount);
            byte[] title = Encoding.UTF8.GetBytes(slot.title);
            writer.Write(title.Length);
            writer.Write(title);
            if (version >= 3) writer.Write(slot.maxStack);
        }
        if (version >= 2) writer.Write(false);
    }

    [Test]
    public void LegacyPlayerProfileRemainsReadableWithoutSkills()
    {
        string world = "oldpt_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out byte[] token);
            WriteLegacyProfile(root, profile, 1);
            Assert.IsTrue(store.Authenticate(profile.Id, token, out var loaded));
            Assert.IsNull(loaded.Skills);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void VersionTwoProfileWithoutStackLimitRemainsReadable()
    {
        string world = "v2pt_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out byte[] token);
            profile.Inventory = new[] { new SerializableInventorySlot { title = "stone", amount = 3, isEmpty = false, maxStack = 16 } };
            WriteLegacyProfile(root, profile, 2);
            Assert.IsTrue(store.Authenticate(profile.Id, token, out var loaded));
            Assert.AreEqual("stone", loaded.Inventory[0].title);
            Assert.AreEqual(3, loaded.Inventory[0].amount);
            Assert.AreEqual(0, loaded.Inventory[0].maxStack);
            Assert.IsFalse(loaded.HasInventoryLayout);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void VersionThreeProfileRetainsQuantitiesWithoutLayoutFlag()
    {
        string world = "v3pt_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out byte[] token);
            profile.Inventory = new[] { new SerializableInventorySlot { title = "stone", amount = 3, isEmpty = false, maxStack = 16 } };
            WriteLegacyProfile(root, profile, 3);
            Assert.IsTrue(store.Authenticate(profile.Id, token, out var loaded));
            Assert.IsFalse(loaded.HasInventoryLayout);
            Assert.AreEqual(3, loaded.Inventory[0].amount);
            Assert.AreEqual(16, loaded.Inventory[0].maxStack);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void PlayerProfileRejectsTruncationAndUnboundedInventoryCount()
    {
        string world = "badpt_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        Assert.IsTrue(WorldRegistry.TryGetSafeWorldDirectory(world, out string root));
        try
        {
            var store = new PlayerProfileStore(world);
            var profile = store.Issue(out byte[] token);
            string path = Path.Combine(root, "players", profile.Id.ToString("N") + ".player");
            byte[] good = File.ReadAllBytes(path);
            byte[] bad = (byte[])good.Clone();
            BitConverter.GetBytes(int.MaxValue).CopyTo(bad, 77);
            File.WriteAllBytes(path, bad);
            Assert.IsFalse(store.Authenticate(profile.Id, token, out _));
            Array.Resize(ref good, 12);
            File.WriteAllBytes(path, good);
            Assert.DoesNotThrow(() => Assert.IsFalse(store.TryLoad(profile.Id, out _)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Test]
    public void LocalProfileIsRestoredOnlyForItsWorld()
    {
        string world = "lp_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        string other = world + "_other";
        string key = "player_profile_" + world;
        Guid id = Guid.NewGuid();
        byte[] token = new byte[PlayerProfileStore.TokenBytes];
        for (int i = 0; i < token.Length; i++) token[i] = (byte)(i + 1);
        try
        {
            Assert.AreEqual(LocalProfileStatus.Missing, LocalPlayerProfile.Load(world, out _, out _));
            LocalPlayerProfile.Save(world, id, token);
            Assert.AreEqual(LocalProfileStatus.Valid, LocalPlayerProfile.Load(world, out Guid loadedId, out byte[] loadedToken));
            Assert.AreEqual(id, loadedId);
            CollectionAssert.AreEqual(token, loadedToken);
            Assert.AreEqual(LocalProfileStatus.Missing, LocalPlayerProfile.Load(other, out _, out _));
            PlayerPrefs.SetString(key, "bad data");
            Assert.AreEqual(LocalProfileStatus.Invalid, LocalPlayerProfile.Load(world, out _, out _));
        }
        finally
        {
            PlayerPrefs.DeleteKey(key);
        }
    }

    [Test]
    public void TheGenerationOfTheLineIsKeptByACloneAndAbsentInAFreshWorld()
    {
        Assert.AreEqual(0, new WorldState().lineGeneration);
        Assert.AreEqual(3, new WorldState { lineGeneration = 3 }.Clone().lineGeneration);
        Assert.AreEqual(0UL, new WorldState().lineRecipes);
        Assert.AreEqual(1UL << 63 | 5UL, new WorldState { lineRecipes = 1UL << 63 | 5UL }.Clone().lineRecipes);
    }

    [Test]
    public void WorldIdentitySurvivesRenameAndMigratesLocalCredentials()
    {
        string legacy = "old_" + Guid.NewGuid().ToString("N").Substring(0, 20);
        var state = new WorldState();
        Assert.IsTrue(state.EnsureWorldIdentity(legacy));
        string identity = state.worldIdentity;
        Assert.IsFalse(state.EnsureWorldIdentity("renamed"));
        Assert.AreEqual(identity, state.Clone().worldIdentity);
        Assert.AreEqual(legacy, state.Clone().legacyProfileWorldId);
        var id = Guid.NewGuid();
        var token = new byte[PlayerProfileStore.TokenBytes];
        token[0] = 23;
        try
        {
            LocalPlayerProfile.Save(legacy, id, token);
            Assert.AreEqual(LocalProfileStatus.Valid, LocalPlayerProfile.LoadForWorld(identity, legacy, out Guid loaded, out byte[] savedToken));
            Assert.AreEqual(id, loaded);
            CollectionAssert.AreEqual(token, savedToken);
            Assert.AreEqual(LocalProfileStatus.Missing, LocalPlayerProfile.Load(identity, out _, out _));
            LocalPlayerProfile.CompleteMigration(identity, legacy);
            PlayerPrefs.DeleteKey("player_profile_" + legacy);
            Assert.AreEqual(LocalProfileStatus.Valid, LocalPlayerProfile.LoadForWorld(identity, legacy, out loaded, out savedToken));
            Assert.AreEqual(id, loaded);
            CollectionAssert.AreEqual(token, savedToken);
            var other = new WorldState();
            other.EnsureWorldIdentity(null);
            Assert.AreNotEqual(identity, other.worldIdentity);
            Assert.AreEqual(LocalProfileStatus.Missing, LocalPlayerProfile.LoadForWorld(other.worldIdentity, null, out _, out _));
        }
        finally
        {
            PlayerPrefs.DeleteKey("player_profile_" + legacy);
            PlayerPrefs.DeleteKey("player_profile_" + identity);
        }
    }

    [Test]
    public void StarterKitMigrationPreservesCycleCountAndCloneState()
    {
        var legacyIssued = new WorldState { cycleCount = 7 };
        legacyIssued.MigrateStarterKit();
        Assert.AreEqual(true, legacyIssued.starterKitIssued);
        Assert.AreEqual(7, legacyIssued.cycleCount);
        var saved = legacyIssued.Clone();
        Assert.IsTrue(legacyIssued.Equals(saved));
        Assert.AreEqual(true, saved.starterKitIssued);

        var fresh = new WorldState { cycleCount = 0 };
        fresh.MigrateStarterKit();
        Assert.AreEqual(false, fresh.starterKitIssued);
        fresh.starterKitIssued = true;
        Assert.AreEqual(0, fresh.cycleCount);
        Assert.AreEqual(true, fresh.Clone().starterKitIssued);
        Assert.IsFalse(fresh.Equals(new WorldState { cycleCount = 0, starterKitIssued = false }));

        var explicitlyNotIssued = new WorldState { cycleCount = 5, starterKitIssued = false };
        explicitlyNotIssued.MigrateStarterKit();
        Assert.AreEqual(false, explicitlyNotIssued.starterKitIssued);
        Assert.AreEqual(5, explicitlyNotIssued.cycleCount);
    }

}
