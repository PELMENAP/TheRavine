using System;
using NUnit.Framework;
using Unity.Mathematics;

[Category("Core")]
public class ColonyBoardTests
{
    private static readonly float2 Forward = new(0f, 1f);
    private static readonly float2 Right = new(1f, 0f);

    private SimulationRules _rules;
    private ColonyRegistry _registry;
    private ColonyState _colony;

    [SetUp]
    public void SetUp()
    {
        _rules = TestRules.Bind();
        _registry = new ColonyRegistry();
        _colony = _registry.Add(new float2(10f, 10f), null, 8);
        _colony.AddMember(new EntityModel());
        _registry.Add(new float2(500f, 0f), null, 8).AddMember(new EntityModel());
        _registry.Add(new float2(20f, 0f), null, 8, true).AddMember(new EntityModel());
    }

    [TearDown]
    public void TearDown()
    {
        _registry.Dispose();
        TestRules.Release(_rules);
    }

    private ColonyBoardPacket Packet(float2 self, BoardState state = BoardState.Open)
        => ColonyBoardPacket.Build(_colony, state, self, 0d, in SimulationRules.Frame);

    [Test]
    public void OnlyAMemberAtTheBoardReadsIt()
    {
        Assert.AreEqual(BoardState.Open, ColonyBoard.Check(_colony, true, new float2(13f, 10f), 5f));
        Assert.AreEqual(BoardState.Away, ColonyBoard.Check(_colony, true, new float2(16f, 10f), 5f));
        Assert.AreEqual(BoardState.Dead, ColonyBoard.Check(_colony, false, new float2(10f, 10f), 5f));
        Assert.AreEqual(BoardState.NoColony, ColonyBoard.Check(null, true, new float2(10f, 10f), 5f));
        Assert.AreEqual(BoardState.NoColony, ColonyBoard.Check(_registry[2], true, new float2(20f, 0f), 5f));
    }

    [Test]
    public void AReaderAwayLearnsNothing()
    {
        _colony.Tasks.Post(TaskKind.BringFood, new float2(12f, 10f), 0d, in SimulationRules.Frame);
        Assert.IsTrue(ColonyBoardPacket.TryDecode(Packet(new float2(90f, 0f), BoardState.Away).Encode(), out ColonyBoardPacket read));
        Assert.AreEqual(BoardState.Away, read.State);
        Assert.AreEqual(0, read.ColonyId);
        Assert.AreEqual(0, read.Tasks.Length + read.Sites.Length + read.Pois.Length);
    }

    [Test]
    public void TheBoardShowsWhatTheColonyKnows_AndRoundTrips()
    {
        _colony.Tasks.Post(TaskKind.BringFood, new float2(12f, 10f), 0d, in SimulationRules.Frame);
        _colony.Pois.Offer(new float2(60f, 10f), 40f, 0f);
        _colony.Pois.Offer(new float2(-60f, 10f), 0f, 1f);
        Assert.IsTrue(ColonyBoardPacket.TryDecode(Packet(new float2(10f, 10f)).Encode(), out ColonyBoardPacket read));

        Assert.AreEqual(_colony.ColonyId, read.ColonyId);
        Assert.AreEqual(1, read.Members);
        Assert.AreEqual(1, read.Tasks.Length);
        Assert.AreEqual(TaskKind.BringFood, read.Tasks[0].Kind);
        Assert.AreEqual(2, read.Pois.Length);
        Assert.AreEqual(40f, read.Pois[0].Energy);
        Assert.IsTrue(ColonyBoardView.IsDanger(in read.Pois[1]));
    }

    [Test]
    public void ABadPacketIsDropped()
    {
        _colony.Tasks.Post(TaskKind.BringFood, new float2(12f, 10f), 0d, in SimulationRules.Frame);
        ColonyBoardPacket packet = Packet(new float2(10f, 10f));
        byte[] good = packet.Encode();
        Assert.IsFalse(ColonyBoardPacket.TryDecode(null, out _));
        Assert.IsFalse(ColonyBoardPacket.TryDecode(good.AsSpan(0, good.Length - 1).ToArray(), out _));

        packet.Tasks[0].Position = new float2(float.NaN, 0f);
        Assert.IsFalse(ColonyBoardPacket.TryDecode(packet.Encode(), out _));
        packet.Tasks[0].Position = default;
        packet.Tasks[0].Kind = TaskKind.Count;
        Assert.IsFalse(ColonyBoardPacket.TryDecode(packet.Encode(), out _));
        packet.Tasks[0].Kind = TaskKind.BringFuel;
        packet.Hunger = 2f;
        Assert.IsFalse(ColonyBoardPacket.TryDecode(packet.Encode(), out _));
    }

    [Test]
    public void OnlyCivilBoardsInSightAreNamed()
    {
        var places = new BoardPlace[ColonyBoard.MaxPlaces];
        int count = ColonyBoard.CollectPlaces(_registry, float2.zero, 100f, places);
        Assert.AreEqual(1, count);
        Assert.AreEqual(_colony.ColonyId, places[0].ColonyId);

        var read = new BoardPlace[ColonyBoard.MaxPlaces];
        Assert.IsTrue(ColonyBoard.TryDecodePlaces(ColonyBoard.EncodePlaces(new ReadOnlySpan<BoardPlace>(places, 0, count)), read, out int decoded));
        Assert.AreEqual(1, decoded);
        Assert.IsTrue(places[0].Equals(read[0]));
        Assert.IsFalse(ColonyBoard.TryDecodePlaces(new byte[7], read, out _));
        Assert.IsFalse(ColonyBoard.TryDecodePlaces(new byte[12], read, out _), "no colony has the id 0");

        Assert.IsTrue(ColonyBoard.TryNearest(read.AsSpan(0, 1), new float2(12f, 10f), 5f, out _));
        Assert.IsFalse(ColonyBoard.TryNearest(read.AsSpan(0, 1), new float2(18f, 10f), 5f, out _));
    }

    [Test]
    public void EverythingOnTheBoardFitsTheMap()
    {
        _colony.Pois.Offer(new float2(210f, 10f), 40f, 0f);
        ColonyBoardPacket packet = Packet(new float2(12f, 10f));
        float extent = ColonyBoardView.Extent(packet);
        Assert.AreEqual(200f, extent, 1e-3f);

        float2 at = ColonyBoardView.Project(new float2(210f, 10f), packet.Nest, Forward, Right, extent);
        Assert.AreEqual(1f, at.x, 1e-4f);
        Assert.AreEqual(0f, at.y, 1e-4f);
        Assert.Less(ColonyBoardView.Project(new float2(10f, 50f), packet.Nest, Forward, Right, extent).y, 0f, "ahead is up");
    }
}
