using NUnit.Framework;
using Unity.Mathematics;

[Category("Regression")]
public class ColonyNeedsCodecTests
{
    private static ColonyNeedsReading Sample() => new()
    {
        Flags = ColonyNeedsReading.TaskFlag | ColonyNeedsReading.SiteFlag | ColonyNeedsReading.MaterialFlag | ColonyNeedsReading.TargetFlag,
        TaskKind = TaskKind.BringFuel,
        Origin = new float2(20.13f, 21.77f),
        TaskPosition = new float2(28.1f, 25.4f),
        TaskDistance = 8.62f,
        TaskBudget = 0.83f,
        TaskSecondsLeft = 41.4f,
        SitePosition = new float2(30.05f, 12.5f),
        SiteTarget = new float2(31f, 13f),
        SiteDistance = 14.9f,
        SiteMissing = 17,
        SiteEnclosure = 0.42f,
    };

    private static ColonyNeedsPacket Packet()
    {
        Assert.IsTrue(ColonyNeedsCodec.TryEncode(Sample(), out ColonyNeedsPacket packet));
        return packet;
    }

    [Test]
    public void AReadingRoundTripsAtItsQuantum()
    {
        ColonyNeedsReading quantized = ColonyNeedsCodec.Quantize(Sample());

        Assert.IsTrue(ColonyNeedsCodec.TryDecode(Packet(), out ColonyNeedsReading decoded));
        Assert.IsTrue(ColonyNeedsCodec.Same(in quantized, in decoded));
        Assert.AreEqual(TaskKind.BringFuel, decoded.TaskKind);
        Assert.AreEqual(17, decoded.SiteMissing);
        Assert.AreEqual(8.5f, decoded.TaskDistance, 1e-5f);
        Assert.IsTrue(decoded.HasTarget && decoded.MaterialHeld);
    }

    [Test]
    public void ARoundTripKeepsTheQuantumAndTheErrorStaysWithinIt()
    {
        ColonyNeedsReading source = Sample();
        ColonyNeedsCodec.TryDecode(Packet(), out ColonyNeedsReading decoded);

        Assert.LessOrEqual(math.distance(source.TaskPosition, decoded.TaskPosition), ColonyNeedsCodec.PositionStep);
        Assert.LessOrEqual(math.abs(source.TaskSecondsLeft - decoded.TaskSecondsLeft), ColonyNeedsCodec.SecondsStep);
        Assert.LessOrEqual(math.abs(source.SiteEnclosure - decoded.SiteEnclosure), ColonyNeedsCodec.ShareStep);
    }

    [Test]
    public void ReadingsInOneQuantumAreTheSameAndOnesAQuantumApartAreNot()
    {
        ColonyNeedsReading a = ColonyNeedsCodec.Quantize(Sample());
        ColonyNeedsReading near = Sample();
        near.TaskDistance += 0.04f;
        near.TaskSecondsLeft += 0.05f;
        ColonyNeedsReading far = Sample();
        far.TaskSecondsLeft += 2f;

        ColonyNeedsReading nearQ = ColonyNeedsCodec.Quantize(near), farQ = ColonyNeedsCodec.Quantize(far);
        Assert.IsTrue(ColonyNeedsCodec.Same(in a, in nearQ));
        Assert.IsFalse(ColonyNeedsCodec.Same(in a, in farQ));
    }

    [Test]
    public void AnEmptyReadingRoundTripsAsEmpty()
    {
        Assert.IsTrue(ColonyNeedsCodec.TryEncode(default, out ColonyNeedsPacket packet));
        Assert.IsTrue(ColonyNeedsCodec.TryDecode(packet, out ColonyNeedsReading reading));
        Assert.IsTrue(reading.IsEmpty);
    }

    [Test]
    public void AKindOutOfRangeIsRejected()
    {
        ColonyNeedsPacket packet = Packet();
        packet.TaskKind = (byte)TaskKind.Count;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _), "kind past the last");

        packet.TaskKind = (byte)TaskKind.None;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _), "a task without a kind");

        packet.TaskKind = 200;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _));
    }

    [Test]
    public void NotFiniteOrOutOfRangeNumbersAreRejected()
    {
        ColonyNeedsPacket packet = Packet();
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            ColonyNeedsPacket p = packet;
            p.TaskDistance = bad;
            Assert.IsFalse(ColonyNeedsCodec.TryDecode(p, out _), "distance " + bad);
            p = packet;
            p.TaskX = bad;
            Assert.IsFalse(ColonyNeedsCodec.TryDecode(p, out _), "task x " + bad);
            p = packet;
            p.TargetZ = bad;
            Assert.IsFalse(ColonyNeedsCodec.TryDecode(p, out _), "target z " + bad);
            p = packet;
            p.SiteEnclosure = bad;
            Assert.IsFalse(ColonyNeedsCodec.TryDecode(p, out _), "enclosure " + bad);
            p = packet;
            p.OriginX = bad;
            Assert.IsFalse(ColonyNeedsCodec.TryDecode(p, out _), "origin " + bad);
        }

        ColonyNeedsPacket q = packet;
        q.TaskBudget = 1.5f;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(q, out _), "budget over one");
        q = packet;
        q.TaskSecondsLeft = -1f;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(q, out _), "negative time");
        q = packet;
        q.SiteX = ColonyNeedsCodec.MaxCoordinate * 2f;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(q, out _), "coordinate out of range");
    }

    [Test]
    public void AFullBuildingPlanKeepsItsEntireMissingCount()
    {
        var source = Sample();
        source.SiteMissing = BlueprintInfo.CellCap;
        Assert.Greater(source.SiteMissing, byte.MaxValue);
        Assert.IsTrue(ColonyNeedsCodec.TryEncode(source, out var packet));
        Assert.IsTrue(ColonyNeedsCodec.TryDecode(packet, out var decoded));
        Assert.AreEqual(source.SiteMissing, decoded.SiteMissing);
    }

    [Test]
    public void AnOversizedCountOrAnUnknownFlagIsRejected()
    {
        ColonyNeedsPacket packet = Packet();
        packet.SiteMissing = (ushort)(BlueprintInfo.CellCap + 1);
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _), "more missing cells than a plan holds");

        packet.SiteMissing = (ushort)BlueprintInfo.CellCap;
        Assert.IsTrue(ColonyNeedsCodec.TryDecode(packet, out _), "a full plan is allowed");

        packet.Flags |= 64;
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _), "unknown flag");

        packet = Packet();
        packet.Flags = (byte)(ColonyNeedsReading.TargetFlag | ColonyNeedsReading.TaskFlag);
        Assert.IsFalse(ColonyNeedsCodec.TryDecode(packet, out _), "a target without a site");
    }

    [Test]
    public void TheServerNeverEncodesANotFiniteReading()
    {
        ColonyNeedsReading reading = Sample();
        reading.TaskDistance = float.NaN;
        Assert.IsFalse(ColonyNeedsCodec.TryEncode(reading, out _));

        reading = Sample();
        reading.SiteMissing = 1000;
        Assert.IsFalse(ColonyNeedsCodec.TryEncode(reading, out _));

        reading = Sample();
        reading.TaskKind = TaskKind.None;
        Assert.IsFalse(ColonyNeedsCodec.TryEncode(reading, out _));
    }
}
