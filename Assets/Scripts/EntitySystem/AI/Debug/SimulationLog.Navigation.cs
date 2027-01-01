using System;
using System.Collections.Generic;
using TheRavine.Base;
using System.IO;
using TheRavine.EntitySystem.AI.Perception;

public sealed partial class SimulationLog
{
    private StreamWriter _navigation;

    private void OpenNavigation(string dir)
    {
        try
        {
            _navigation = new StreamWriter(Path.Combine(dir, $"navigation_{_stamp}.csv"));
            _navigation.WriteLine("seconds,enabled,living,regions,reserved,capacity,connections,active,pending,slots,peak_slots,workspace_bytes,"
                + "window_used,window_limit,max_used,violations,windows,expansions,allowance,schedule_ms,blocked_legs,consecutive_blocks,queue_s,waiting_s,idle_s,"
                + "discoveries,revisits,evictions,searches,replans,cache_hits,failures,repeated,visits,misses,"
                + "arrivals,failed,interrupted,distance_per_arrival,energy_per_arrival,familiar_arrivals,familiar_distance,familiar_energy,food,fuel,materials,built");
        }
        catch (Exception e)
        {
            RavineLog.Warning($"SimulationLog navigation: {e.Message}");
            CloseNavigation();
        }
    }

    private void CloseNavigation()
    {
        try { _navigation?.Dispose(); }
        catch (IOException) { }
        _navigation = null;
    }

    private void WriteNavigation(FormattableString row)
    {
        try
        {
            _navigation.WriteLine(FormattableString.Invariant(row));
            _navigation.Flush();
        }
        catch (IOException)
        {
            CloseNavigation();
        }
    }

    public void SampleNavigation(double now, SpatialMemory.Navigation nav, List<EntityModel> agents)
    {
        if (_navigation == null) return;
        var t = nav.Retired;
        long cells = 0, reserved = 0, capacity = 0, edges = 0;
        foreach (var agent in agents)
        {
            var m = agent.PersonalMemory;
            if (m == null) continue;
            cells += m.Count;
            reserved += m.Reserved;
            capacity += m.Capacity;
            edges += m.Connections;
            t.Add(m);
        }
        long n = System.Math.Max(1L, nav.Arrivals);
        int enabled = SimulationRules.Frame.SpatialMemoryEnabled ? 1 : 0;
        WriteNavigation(
            $"{now},{enabled},{agents.Count},{cells},{reserved},{capacity},{edges},{nav.Active},{nav.Pending},{nav.Slots},{nav.Peak},{nav.Bytes},{nav.Used},{nav.Limit},{nav.MaxUsed},{nav.BudgetViolations},{nav.Windows},{nav.Expansions},{nav.Allowance},{nav.ScheduleMs},{nav.BlockedLegs},{nav.ConsecutiveBlocks},{nav.QueueSeconds},{nav.WaitingSeconds},{nav.IdleSeconds},{t.Discoveries},{t.Revisits},{t.Evictions},{t.Searches},{t.Replans},{t.Hits},{t.Failures},{t.Repeated},{t.Visits},{t.Misses},{nav.Arrivals},{nav.Failed},{nav.Interrupted},{nav.Distance/n},{nav.Energy/n},{nav.FamiliarArrivals},{nav.FamiliarDistance},{nav.FamiliarEnergy},{nav.Food},{nav.Fuel},{nav.Materials},{nav.Built}");
    }
}
