using System;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Base;

public enum TransitResult : byte
{
    Ok,
    Closed,
    InvalidStop,
    NoCarriageAtStop,
    Full,
    NoMoney,
    NotFound,
    AlreadyAboard,
}

/// <summary>
/// Authoritative simulation of the overhead trolleybus loop.
/// Equal rules apply to agents, caravan cargo, and player bodies via <see cref="TryBoard"/> / <see cref="TryAlight"/>.
/// Zero allocation per tick in <see cref="Step"/>.
/// </summary>
public sealed class TransitService
{
    public sealed class Carriage
    {
        public int Id;
        public float ArcDistance;
        public float DwellLeft;
        public int DwellStopIndex = -1;
        public sbyte Direction = 1;
        public int SpanIndex;
        public float U;
        public int[] PassengerAccounts = Array.Empty<int>();
        public int[] PassengerTargets = Array.Empty<int>();
        public int PassengerCount;
        public int[] CargoIds = Array.Empty<int>();
        public int[] CargoTargets = Array.Empty<int>();
        public int CargoCount;

        public int UsedSlots => PassengerCount + CargoCount;
        public bool IsDwelling => DwellLeft > 0f && DwellStopIndex >= 0;

        public void ResetSlots(int capacity)
        {
            if (PassengerAccounts.Length != capacity)
            {
                PassengerAccounts = new int[capacity];
                PassengerTargets = new int[capacity];
                CargoIds = new int[capacity];
                CargoTargets = new int[capacity];
            }
            else
            {
                Array.Clear(PassengerAccounts, 0, PassengerAccounts.Length);
                Array.Clear(PassengerTargets, 0, PassengerTargets.Length);
                Array.Clear(CargoIds, 0, CargoIds.Length);
                Array.Clear(CargoTargets, 0, CargoTargets.Length);
            }
            PassengerCount = 0;
            CargoCount = 0;
        }
    }

    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private Carriage[] _carriages = Array.Empty<Carriage>();
    private int _nextId = 1;
    private int _contractRevision = 1;
    private double _upkeepElapsed;

    public TransitNetwork Network { get; private set; }
    public int CarriageCount => _carriages.Length;
    public int ContractRevision => _contractRevision;
    public Carriage GetCarriage(int index) => _carriages[index];
    public bool HasLoop => Network != null && Network.HasLoop;
    public long FaresCollected { get; private set; }
    public long UpkeepAccrued { get; private set; }
    public bool Seeded { get; private set; }

    public TransitService(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
        Network = TransitNetwork.Empty();
    }

    /// <summary>
    /// Installs a validated immutable network and seeds one carriage per stop at uniform arc spacing.
    /// </summary>
    public void Seed(TransitNetwork network) => SeedInternal(network, resetIds: true);

    /// <summary>
    /// Swaps in a new immutable transit contract (e.g. from WorldCodexService parliament edits).
    /// Keeps carriage IDs monotonic so stale carriage references held by caravans cannot alias to new carriages.
    /// </summary>
    public void ReplaceContract(TransitNetwork network) => SeedInternal(network, resetIds: false);

    private void SeedInternal(TransitNetwork network, bool resetIds)
    {
        Network = network ?? TransitNetwork.Empty();
        if (resetIds) _nextId = 1;
        _contractRevision++;
        _upkeepElapsed = 0d;
        int n = Network.HasLoop ? math.min(Network.StopCount, SimulationRules.MaxTransitCarriages) : 0;
        _carriages = new Carriage[n];
        int cap = math.max(_rules.TransitCarriageCapacity, 1);

        if (n > 0)
        {
            float spacing = Network.TotalLength / n;
            for (int i = 0; i < n; i++)
            {
                var c = new Carriage
                {
                    Id = _nextId++,
                    ArcDistance = i * spacing,
                    DwellLeft = 0f,
                    DwellStopIndex = -1,
                    Direction = 1,
                };
                c.ResetSlots(cap);
                Network.LocateArc(c.ArcDistance, out c.SpanIndex, out c.U);
                // If spawned directly on a stop, enter dwell cleanly so initial boarding works immediately.
                int atStop = FindStopAtArc(c.ArcDistance, 1e-2f);
                if (atStop >= 0 && _rules.TransitDwellSeconds > 0f)
                {
                    c.DwellStopIndex = atStop;
                    c.DwellLeft = _rules.TransitDwellSeconds;
                }
                _carriages[i] = c;
            }
        }
        Seeded = true;
    }

    public bool TryGetStopForColony(int colonyId, out int stopIndex, out TransitNetwork.Stop stop)
    {
        if (Network == null || !Network.HasLoop)
        {
            stopIndex = -1;
            stop = default;
            return false;
        }
        stopIndex = Network.FindStopByColony(colonyId);
        if (stopIndex < 0)
        {
            stop = default;
            return false;
        }
        stop = Network.GetStop(stopIndex);
        return true;
    }

    public bool TryGetCarriagePosition(int carriageId, out Vector3 worldPos, out bool isDwelling, out int dwellStopIndex)
    {
        Carriage c = FindCarriage(carriageId);
        if (c == null || Network == null || !Network.HasLoop)
        {
            worldPos = Vector3.zero;
            isDwelling = false;
            dwellStopIndex = -1;
            return false;
        }
        worldPos = Network.EvaluateSpan(c.SpanIndex, c.U);
        isDwelling = c.IsDwelling;
        dwellStopIndex = c.DwellStopIndex;
        return true;
    }

    public void Step(float dt)
    {
        if (!_rules.TransitEnabled || Network == null || !Network.HasLoop || _carriages.Length == 0 || !(dt > 0f)) return;

        float totalLen = Network.TotalLength;
        float speed = _rules.TransitSpeed;
        float dwellSeconds = _rules.TransitDwellSeconds;
        int n = _carriages.Length;
        // Clamp effective headway strictly below uniform spacing so carriages can never permanently deadlock the loop.
        float maxHeadway = n > 1 ? (totalLen / n) * 0.9f : 0f;
        float minHeadway = math.min(_rules.TransitMinHeadway, maxHeadway);

        for (int i = 0; i < n; i++)
        {
            Carriage c = _carriages[i];
            if (c.DwellLeft > 0f)
            {
                c.DwellLeft -= dt;
                if (c.DwellLeft <= 0f)
                {
                    c.DwellLeft = 0f;
                    c.DwellStopIndex = -1;
                }
                continue;
            }

            float step = speed * dt;
            if (n > 1 && minHeadway > 0f)
            {
                float ahead = NearestCarriageAhead(i, totalLen);
                float allowed = ahead - minHeadway;
                if (allowed <= 0f) continue;
                if (step > allowed) step = allowed;
            }

            float prev = c.ArcDistance;
            float next = prev + step;
            int crossedStop = FindFirstStopCrossed(prev, step, totalLen);
            if (crossedStop >= 0 && dwellSeconds > 0f)
            {
                c.ArcDistance = Network.GetStop(crossedStop).ArcDistance;
                c.DwellStopIndex = crossedStop;
                c.DwellLeft = dwellSeconds;
            }
            else
            {
                c.ArcDistance = Network.WrapArc(next);
            }
            Network.LocateArc(c.ArcDistance, out c.SpanIndex, out c.U);
        }

        if (_rules.TransitUpkeepPerMinute > 0L)
        {
            _upkeepElapsed += dt;
            while (_upkeepElapsed >= 60d)
            {
                _upkeepElapsed -= 60d;
                UpkeepAccrued += _rules.TransitUpkeepPerMinute;
            }
        }
    }

    /// <summary>
    /// Boards any body (agent, trader, or player) onto a dwelling carriage at <paramref name="stopIndex"/>.
    /// Identical law for all accounts; optional fare transfers to <see cref="MoneyAccounts.Vault"/>.
    /// </summary>
    public TransitResult TryBoard(int account, int stopIndex, int targetStopIndex, out int carriageId)
    {
        carriageId = 0;
        if (!_rules.TransitEnabled || Network == null || !Network.HasLoop) return TransitResult.Closed;
        if (account == 0 || (uint)stopIndex >= (uint)Network.StopCount || (uint)targetStopIndex >= (uint)Network.StopCount || stopIndex == targetStopIndex)
            return TransitResult.InvalidStop;
        if (FindPassengerCarriage(account) != null) return TransitResult.AlreadyAboard;

        Carriage chosen = FindBoardingCarriage(stopIndex, out bool anyAtStop);
        if (chosen == null) return anyAtStop ? TransitResult.Full : TransitResult.NoCarriageAtStop;

        TransitResult fareResult = ChargeFare(account);
        if (fareResult != TransitResult.Ok) return fareResult;

        int slot = chosen.PassengerCount++;
        chosen.PassengerAccounts[slot] = account;
        chosen.PassengerTargets[slot] = targetStopIndex;
        carriageId = chosen.Id;
        return TransitResult.Ok;
    }

    /// <summary>
    /// Alights any body from the carriage it is riding (only during dwell at a stop).
    /// </summary>
    public TransitResult TryAlight(int account, int carriageId, out int alightedStopIndex)
    {
        alightedStopIndex = -1;
        if (!_rules.TransitEnabled || Network == null || !Network.HasLoop) return TransitResult.Closed;
        Carriage c = FindCarriage(carriageId);
        if (c == null) return TransitResult.NotFound;
        if (!c.IsDwelling) return TransitResult.NoCarriageAtStop;

        int idx = -1;
        for (int i = 0; i < c.PassengerCount; i++)
            if (c.PassengerAccounts[i] == account) { idx = i; break; }
        if (idx < 0) return TransitResult.NotFound;

        int last = --c.PassengerCount;
        if (idx != last)
        {
            c.PassengerAccounts[idx] = c.PassengerAccounts[last];
            c.PassengerTargets[idx] = c.PassengerTargets[last];
        }
        c.PassengerAccounts[last] = 0;
        c.PassengerTargets[last] = 0;
        alightedStopIndex = c.DwellStopIndex;
        return TransitResult.Ok;
    }

    /// <summary>
    /// Boards a caravan cargo slot using the same capacity pool, dwell rule, and fare transfer to Vault.
    /// </summary>
    public TransitResult TryBoardCargo(int caravanId, int payerAccount, int stopIndex, int targetStopIndex, out int carriageId)
    {
        carriageId = 0;
        if (!_rules.TransitEnabled || Network == null || !Network.HasLoop) return TransitResult.Closed;
        if (caravanId <= 0 || (uint)stopIndex >= (uint)Network.StopCount || (uint)targetStopIndex >= (uint)Network.StopCount || stopIndex == targetStopIndex)
            return TransitResult.InvalidStop;
        if (FindCargoCarriage(caravanId) != null) return TransitResult.AlreadyAboard;

        Carriage chosen = FindBoardingCarriage(stopIndex, out bool anyAtStop);
        if (chosen == null) return anyAtStop ? TransitResult.Full : TransitResult.NoCarriageAtStop;

        if (payerAccount != 0)
        {
            TransitResult fareResult = ChargeFare(payerAccount);
            if (fareResult != TransitResult.Ok) return fareResult;
        }
        else if (_rules.TransitFare > 0L)
        {
            return TransitResult.NoMoney;
        }

        int slot = chosen.CargoCount++;
        chosen.CargoIds[slot] = caravanId;
        chosen.CargoTargets[slot] = targetStopIndex;
        carriageId = chosen.Id;
        return TransitResult.Ok;
    }

    /// <summary>
    /// Removes a caravan cargo slot from its carriage (used when alighting at a stop or releasing on loss/settlement).
    /// </summary>
    public TransitResult TryAlightCargo(int caravanId, int carriageId, out int alightedStopIndex, bool requireDwell = true)
    {
        alightedStopIndex = -1;
        Carriage c = carriageId != 0 ? FindCarriage(carriageId) : FindCargoCarriage(caravanId);
        if (c == null) return TransitResult.NotFound;
        if (requireDwell && !c.IsDwelling) return TransitResult.NoCarriageAtStop;

        int idx = -1;
        for (int i = 0; i < c.CargoCount; i++)
            if (c.CargoIds[i] == caravanId) { idx = i; break; }
        if (idx < 0) return TransitResult.NotFound;

        int last = --c.CargoCount;
        if (idx != last)
        {
            c.CargoIds[idx] = c.CargoIds[last];
            c.CargoTargets[idx] = c.CargoTargets[last];
        }
        c.CargoIds[last] = 0;
        c.CargoTargets[last] = 0;
        alightedStopIndex = c.DwellStopIndex;
        return TransitResult.Ok;
    }

    /// <summary>
    /// Re-attaches a previously saved caravan cargo slot to its carriage after restoring both TransitService and CaravanTrade.
    /// </summary>
    public bool ReattachCargo(int caravanId, int carriageId, int targetStopIndex)
    {
        if (caravanId <= 0 || carriageId <= 0 || Network == null || !Network.HasLoop) return false;
        if ((uint)targetStopIndex >= (uint)Network.StopCount) return false;
        Carriage c = FindCarriage(carriageId);
        if (c == null) return false;
        if (FindCargoCarriage(caravanId) != null) return true;
        int cap = math.max(_rules.TransitCarriageCapacity, 1);
        if (c.UsedSlots >= cap) return false;

        int slot = c.CargoCount++;
        c.CargoIds[slot] = caravanId;
        c.CargoTargets[slot] = targetStopIndex;
        return true;
    }

    public TransitSave Capture()
    {
        TransitSave save = Network != null
            ? Network.ToContract(Seeded)
            : new TransitSave { version = TransitSave.CurrentVersion, seeded = Seeded, stops = Array.Empty<TransitStopSave>() };
        save.nextId = _nextId;
        save.carriages = new TransitCarriageSave[_carriages.Length];
        for (int i = 0; i < _carriages.Length; i++)
        {
            Carriage c = _carriages[i];
            save.carriages[i] = new TransitCarriageSave
            {
                id = c.Id,
                arcDistance = c.ArcDistance,
                dwellLeft = c.DwellLeft,
                direction = c.Direction,
                passengerCount = c.PassengerCount,
                cargoCount = c.CargoCount,
            };
        }
        return save;
    }

    public bool Restore(TransitSave save, Func<float2, float> sampleGroundY, Func<float2, float> sampleWaterY)
    {
        if (save == null || save.version != TransitSave.CurrentVersion) return false;
        TransitNetwork network = TransitNetwork.FromContract(
            save,
            _rules.TransitPoleSpacing,
            _rules.TransitPoleHeight,
            _rules.TransitPoleBaseClearance,
            _rules.TransitWireSag,
            sampleGroundY,
            sampleWaterY,
            _rules.TransitLineHeightMultiplier,
            _rules.TransitPoleEmbedDepth);

        Network = network;
        Seeded = save.seeded;
        if (!network.HasLoop || save.carriages == null || save.carriages.Length == 0)
        {
            if (save.seeded && network.HasLoop) Seed(network);
            else _carriages = Array.Empty<Carriage>();
            return true;
        }

        int cap = math.max(_rules.TransitCarriageCapacity, 1);
        int maxCount = math.min(save.carriages.Length, SimulationRules.MaxTransitCarriages);
        var restored = new System.Collections.Generic.List<Carriage>(maxCount);
        var seenIds = new System.Collections.Generic.HashSet<int>();
        int highestId = math.max(save.nextId, 1);
        bool sound = true;

        for (int i = 0; i < maxCount; i++)
        {
            TransitCarriageSave s = save.carriages[i];
            if (s == null || s.id <= 0 || !seenIds.Add(s.id) ||
                !math.isfinite(s.arcDistance) || !math.isfinite(s.dwellLeft) || s.dwellLeft < 0f ||
                s.passengerCount < 0 || s.cargoCount < 0 || s.direction == 0)
            {
                sound = false;
                continue;
            }
            highestId = math.max(highestId, s.id + 1);
            float maxDwell = _rules.TransitDwellSeconds > 0f ? _rules.TransitDwellSeconds : 0f;
            var c = new Carriage
            {
                Id = s.id,
                ArcDistance = network.WrapArc(s.arcDistance),
                DwellLeft = math.clamp(s.dwellLeft, 0f, maxDwell),
                Direction = s.direction >= 0 ? (sbyte)1 : (sbyte)-1,
            };
            c.ResetSlots(cap);
            network.LocateArc(c.ArcDistance, out c.SpanIndex, out c.U);
            if (c.DwellLeft > 0f)
                c.DwellStopIndex = FindStopAtArc(c.ArcDistance, 0.5f);
            restored.Add(c);
        }

        _carriages = restored.ToArray();
        _nextId = highestId;
        _contractRevision++;
        return sound;
    }

    private TransitResult ChargeFare(int account)
    {
        long fare = _rules.TransitFare;
        if (fare <= 0L) return TransitResult.Ok;
        if (_accounts == null) return TransitResult.NoMoney;
        if (_accounts.TryTransfer(account, MoneyAccounts.Vault, fare, MoneyReason.Transit) != MoneyResult.Ok)
            return TransitResult.NoMoney;
        FaresCollected += fare;
        return TransitResult.Ok;
    }

    private Carriage FindCarriage(int id)
    {
        if (id <= 0) return null;
        for (int i = 0; i < _carriages.Length; i++)
            if (_carriages[i].Id == id) return _carriages[i];
        return null;
    }

    private Carriage FindBoardingCarriage(int stopIndex, out bool anyAtStop)
    {
        anyAtStop = false;
        int cap = math.max(_rules.TransitCarriageCapacity, 1);
        for (int i = 0; i < _carriages.Length; i++)
        {
            Carriage c = _carriages[i];
            if (!c.IsDwelling || c.DwellStopIndex != stopIndex) continue;
            anyAtStop = true;
            if (c.UsedSlots < cap) return c;
        }
        return null;
    }

    private Carriage FindPassengerCarriage(int account)
    {
        for (int i = 0; i < _carriages.Length; i++)
        {
            Carriage c = _carriages[i];
            for (int p = 0; p < c.PassengerCount; p++)
                if (c.PassengerAccounts[p] == account) return c;
        }
        return null;
    }

    private Carriage FindCargoCarriage(int caravanId)
    {
        for (int i = 0; i < _carriages.Length; i++)
        {
            Carriage c = _carriages[i];
            for (int k = 0; k < c.CargoCount; k++)
                if (c.CargoIds[k] == caravanId) return c;
        }
        return null;
    }

    private float NearestCarriageAhead(int selfIndex, float totalLen)
    {
        float myArc = _carriages[selfIndex].ArcDistance;
        float best = totalLen;
        for (int j = 0; j < _carriages.Length; j++)
        {
            if (j == selfIndex) continue;
            float d = _carriages[j].ArcDistance - myArc;
            if (d <= 0f) d += totalLen;
            if (d < best) best = d;
        }
        return best;
    }

    private int FindStopAtArc(float arc, float tolerance)
    {
        for (int i = 0; i < Network.StopCount; i++)
        {
            float d = math.abs(Network.GetStop(i).ArcDistance - arc);
            d = math.min(d, Network.TotalLength - d);
            if (d <= tolerance) return i;
        }
        return -1;
    }

    private int FindFirstStopCrossed(float startArc, float step, float totalLen)
    {
        int bestStop = -1;
        float bestDist = step + 1e-4f;
        for (int i = 0; i < Network.StopCount; i++)
        {
            float d = Network.GetStop(i).ArcDistance - startArc;
            if (d <= 1e-4f) d += totalLen;
            if (d <= bestDist)
            {
                bestDist = d;
                bestStop = i;
            }
        }
        return bestStop;
    }
}
