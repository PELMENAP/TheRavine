using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl;

public sealed partial class ColonyPopulation
{
    private struct PendingSuccession
    {
        public PlayerBody Body;
        public float3 Position;
        public DeathCause Cause;
        public Action<BodyHeir> Done;
    }

    private readonly Queue<PlayerBody> _pendingChildren = new();
    private readonly Queue<PendingSuccession> _pendingSuccession = new();

    public void EnrollBody(PlayerBody body)
    {
        if (body == null) return;
        if (body.EntityId <= 0) body.AssignId(++_nextEntityId);
        else if (body.EntityId > _nextEntityId) _nextEntityId = body.EntityId;
        body.BindTuning(in _tuning);
        Lineage.Birth(body.EntityId, body.ParentId, body.MateId, SimulationClock.Time - body.TimeAlive, body.MateLoci);
    }

    public void QueueChildOf(PlayerBody body)
    {
        if (body != null) _pendingChildren.Enqueue(body);
    }

    public void QueueSuccession(PlayerBody body, float3 position, DeathCause cause, Action<BodyHeir> done)
    {
        if (body == null || done == null) return;
        _pendingSuccession.Enqueue(new PendingSuccession { Body = body, Position = position, Cause = cause, Done = done });
    }

    public void ProcessPendingBodies()
    {
        while (_pendingChildren.Count > 0) SpawnChildOf(_pendingChildren.Dequeue());
        while (_pendingSuccession.Count > 0)
        {
            var item = _pendingSuccession.Dequeue();
            BodyHeir heir = default;
            try
            {
                heir = PassAway(item.Body, item.Position, item.Cause);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            item.Done(heir);
        }
    }

    private BodyHeir PassAway(PlayerBody body, float3 position, DeathCause cause)
    {
        float2 at = position.xz;
        var colony = body.Colony;
        float energy = math.max(body.Stats != null && !body.Stats.IsDisposed ? body.Stats.En : 0f, 0f);

        _ledger.Flows.SpawnStart += energy;
        _food.DropCorpse(body, at, energy, colony, cause);
        colony?.Stats.RecordDeath(body.TimeAlive, cause);
        BroadcastDeath(colony, at, body.LineageId, null, cause);
        LifeLog?.Death(body.EntityId, colony != null ? colony.ColonyId : 0, cause, body.TimeAlive);
        Lineage.Death(body.EntityId, SimulationClock.Time);

        var heir = FindHeir(body.EntityId, position);
        if (heir == null) return default;

        var state = new BodyHeir
        {
            Genes = heir.Genes,
            Age = heir.TimeAlive,
            MateLoci = heir.MateLoci,
            EntityId = heir.EntityId,
            ParentId = heir.Parent.EntityId,
            MateId = heir.MateId,
            Colony = heir.Colony != null && !heir.Colony.IsWild ? heir.Colony : null,
            Position = heir.Position,
            HealthFraction = heir.Stats.MaxHealth > 0f ? math.saturate(heir.Stats.Hp / heir.Stats.MaxHealth) : 1f,
            Energy = heir.BodyEnergy,
            Skills = CaptureSkills(heir),
        };
        ReleaseSilently(heir);
        return state;
    }

    private SkillInheritance CaptureSkills(EntityModel heir)
    {
        var colony = heir.Colony;
        if (_skills == null || colony == null) return null;
        return SkillInheritance.Capture(_skills, heir.ManagerIndex, SimulationClock.Time, colony.SkillTopology, in SimulationRules.Frame);
    }

    private EntityModel FindHeir(int bodyId, float3 from)
    {
        EntityModel best = null;
        float bestSq = float.MaxValue;
        float bestAge = float.MaxValue;
        for (int i = 0; i < _entities.Count; i++)
        {
            var e = _entities[i];
            if (e.IsDisposed || e.IsDeathPending || !Lineage.IsDescendant(e.EntityId, bodyId)) continue;
            float sq = math.lengthsq((float3)e.Position - from);
            if (!BodyHeir.Prefers(sq, e.TimeAlive, bestSq, bestAge)) continue;
            best = e;
            bestSq = sq;
            bestAge = e.TimeAlive;
        }
        return best;
    }

    // Who FindHeir would choose for a death here and now, and how many living descendants the body has.
    public HeirPreview PreviewHeir(int bodyId, float3 from)
    {
        var preview = new HeirPreview();
        var heir = FindHeir(bodyId, from);
        if (heir == null) return preview;
        preview.Distance = math.distance(((float3)heir.Position).xz, from.xz);
        for (int i = 0; i < _entities.Count; i++)
        {
            var e = _entities[i];
            if (!e.IsDisposed && !e.IsDeathPending && Lineage.IsDescendant(e.EntityId, bodyId)) preview.Descendants++;
        }
        return preview;
    }

    private void ReleaseSilently(EntityModel model)
    {
        model.OnReproduceRequest -= SpawnChild;
        model.OnJoinColony -= QueueJoin;
        model.MarkDeathPending();
        HandleLeaderDeath(model);
        model.DropHeldObject(model.Position2D);
        _ledger.Flows.DeathLoss += model.BodyEnergy;
        RemoveEntitySwapBack(model);

        if (_deferredCount == _deferredDispose.Length)
            Array.Resize(ref _deferredDispose, Math.Max(_deferredDispose.Length << 1, 8));
        _deferredDispose[_deferredCount++] = model;

        var view = model.SelfObject;
        if (view == null) return;
        view.SetActive(false);
        UnityEngine.Object.Destroy(view);
    }
}
