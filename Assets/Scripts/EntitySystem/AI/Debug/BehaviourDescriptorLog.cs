using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Mathematics;

using TheRavine.Base;

public sealed class BehaviourDescriptorLog : IAgentSoaTable, IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const int Actions = ActionCatalog.Count;
    private const int Goals   = SharedHierarchicalBrain.GoalCount;

    private readonly int _capacity;

    private readonly NativeColumn<int>   _actions;
    private readonly NativeColumn<int>   _goals;
    private readonly NativeColumn<float> _distance;
    private readonly NativeColumn<float> _lastX;
    private readonly NativeColumn<float> _lastZ;
    private readonly NativeColumn<byte>  _hasLast;
    private readonly NativeColumn<int>   _speech;
    private readonly NativeColumn<int>   _attacks;
    private readonly NativeColumn<int>   _food;

    private StreamWriter _writer;
    private double _windowStart;
    private bool _disposed;

    public BehaviourDescriptorLog(int capacity)
    {
        _capacity = math.max(capacity, 1);
        _actions  = new NativeColumn<int>(_capacity, Actions);
        _goals    = new NativeColumn<int>(_capacity, Goals);
        _distance = new NativeColumn<float>(_capacity);
        _lastX    = new NativeColumn<float>(_capacity);
        _lastZ    = new NativeColumn<float>(_capacity);
        _hasLast  = new NativeColumn<byte>(_capacity);
        _speech   = new NativeColumn<int>(_capacity);
        _attacks  = new NativeColumn<int>(_capacity);
        _food     = new NativeColumn<int>(_capacity);
    }

    public void Reset(int index)
    {
        if ((uint)index >= (uint)_capacity) return;
        ClearRow(index);
        _hasLast[index] = 0;
    }

    public void NoteAction(int index, int action, int goal)
    {
        if ((uint)index >= (uint)_capacity) return;
        if ((uint)action < (uint)Actions) _actions[index * Actions + action]++;
        if ((uint)goal < (uint)Goals) _goals[index * Goals + goal]++;
    }

    public void NoteMove(int index, float2 position)
    {
        if ((uint)index >= (uint)_capacity) return;
        if (_hasLast[index] != 0)
            _distance[index] += math.length(position - new float2(_lastX[index], _lastZ[index]));
        _lastX[index]   = position.x;
        _lastZ[index]   = position.y;
        _hasLast[index] = 1;
    }

    public void NoteSpeech(int index)
    {
        if ((uint)index < (uint)_capacity) _speech[index]++;
    }

    public void NoteAttack(int index)
    {
        if ((uint)index < (uint)_capacity) _attacks[index]++;
    }

    public void NoteFood(int index)
    {
        if ((uint)index < (uint)_capacity) _food[index]++;
    }

    public void RemoveSwapBack(int index, int last)
    {
        if ((uint)index >= (uint)_capacity || (uint)last >= (uint)_capacity) return;
        _actions.RemoveSwapBack(index, last);
        _goals.RemoveSwapBack(index, last);
        _distance.RemoveSwapBack(index, last);
        _lastX.RemoveSwapBack(index, last);
        _lastZ.RemoveSwapBack(index, last);
        _hasLast.RemoveSwapBack(index, last);
        _speech.RemoveSwapBack(index, last);
        _attacks.RemoveSwapBack(index, last);
        _food.RemoveSwapBack(index, last);
    }

    public int ActionCount(int index, int action) => _actions[index * Actions + action];
    public int GoalCount(int index, int goal)     => _goals[index * Goals + goal];
    public float Distance(int index)              => _distance[index];
    public int SpeechCount(int index)             => _speech[index];
    public int AttackCount(int index)             => _attacks[index];
    public int FoodCount(int index)               => _food[index];

    private void ClearRow(int index)
    {
        _actions.ResetRow(index);
        _goals.ResetRow(index);
        _distance[index] = 0f;
        _speech[index]   = 0;
        _attacks[index]  = 0;
        _food[index]     = 0;
    }

    public void Sample(string stamp, double now, List<EntityModel> entities)
    {
        if (_disposed || entities == null) return;
        if (_writer == null && !Open(stamp)) return;

        float window = (float)(now - _windowStart);
        _windowStart = now;
        float time = (float)now;
        float floor = SimulationRules.Frame.CuriosityEnergyFloor;
        var sb = new StringBuilder(256);

        try
        {
            int n = Math.Min(entities.Count, _capacity);
            for (int i = 0; i < n; i++)
            {
                var e = entities[i];
                if (e == null || e.IsDisposed || e.IsDeathPending || e.ManagerIndex != i) continue;
                var colony = e.Colony;
                if (colony == null) continue;

                sb.Clear();
                sb.Append(time.ToString("G6", Inv)).Append(',');
                sb.Append(e.EntityId.ToString(Inv)).Append(',');
                sb.Append(colony.ColonyId.ToString(Inv)).Append(',');
                sb.Append(ColonyArms.Name(colony.Arm)).Append(',');
                sb.Append(CasteLabel(e)).Append(',');
                sb.Append(e.TimeAlive.ToString("G6", Inv));

                int started = 0;
                for (int a = 0; a < Actions; a++) started += _actions[i * Actions + a];
                float invStarted = started > 0 ? 1f / started : 0f;
                for (int a = 0; a < Actions; a++)
                    sb.Append(',').Append((_actions[i * Actions + a] * invStarted).ToString("G6", Inv));

                int goalTotal = 0;
                for (int g = 0; g < Goals; g++) goalTotal += _goals[i * Goals + g];
                float invGoals = goalTotal > 0 ? 1f / goalTotal : 0f;
                for (int g = 0; g < Goals; g++)
                    sb.Append(',').Append((_goals[i * Goals + g] * invGoals).ToString("G6", Inv));

                float observed = math.max(math.min(window, e.TimeAlive), 1e-3f);
                float maxEnergy = math.max(e.Stats.MaxEnergy, 1e-3f);
                sb.Append(',').Append(_distance[i].ToString("G6", Inv));
                sb.Append(',').Append((_speech[i] / observed).ToString("G6", Inv));
                sb.Append(',').Append(_attacks[i].ToString(Inv));
                sb.Append(',').Append(_food[i].ToString(Inv));
                sb.Append(',').Append(SharedHierarchicalBrain.EnergySurplus(e.Stats.En / maxEnergy, floor).ToString("G6", Inv));
                var genes = e.Brain.Context.CoordMLP.Params;
                var span = GeneticParameters.AsReadOnlySpan(in genes);
                for (int k = 0; k < SimulationRules.PredispositionSize; k++)
                    sb.Append(',').Append(span[GeneticParameters.IdxPredisposition0 + k].ToString("G6", Inv));
                _writer.WriteLine(sb.ToString());

                ClearRow(i);
            }
            _writer.Flush();
        }
        catch (Exception ex)
        {
            RavineLog.Warning($"BehaviourDescriptorLog: запись остановлена: {ex.Message}");
            Dispose();
        }
    }

    private static string CasteLabel(EntityModel e)
    {
        if (e.IsWild) return "wild";
        if (!e.CasteFixed || e.IsJuvenile) return "juvenile";
        return e.Caste.ToString().ToLowerInvariant();
    }

    private bool Open(string stamp)
    {
        try
        {
            string dir = NeuralModelStorage.DebugDirectory;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            _writer = new StreamWriter(Path.Combine(dir, $"behaviour_descriptors_{stamp}.csv"), false, new UTF8Encoding(false));
            _writer.WriteLine(BuildHeader());
            _writer.Flush();
            return true;
        }
        catch (Exception e)
        {
            RavineLog.Warning($"BehaviourDescriptorLog: не удалось открыть файл лога: {e.Message}");
            _writer?.Dispose();
            _writer = null;
            _disposed = true;
            return false;
        }
    }

    private static string BuildHeader()
    {
        var sb = new StringBuilder(512);
        sb.Append("time_s,agent_id,colony_id,arm,caste,age_s");
        string[] actions = Enum.GetNames(typeof(EntityAction));
        for (int a = 0; a < Actions; a++) sb.Append(',').Append(SnakeCase(actions[a])).Append("_share");
        string[] goals = Enum.GetNames(typeof(SharedHierarchicalBrain.Goal));
        for (int g = 0; g < Goals; g++) sb.Append(",goal_").Append(SnakeCase(goals[g])).Append("_share");
        sb.Append(",distance,speech_rate,attacks,food_eaten,energy_surplus");
        for (int i = 0; i < SimulationRules.PredispositionSize; i++) sb.Append(",predisposition_").Append(i);
        return sb.ToString();
    }

    private static string SnakeCase(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char ch = name[i];
            if (char.IsUpper(ch) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        _actions.Dispose();
        _goals.Dispose();
        _distance.Dispose();
        _lastX.Dispose();
        _lastZ.Dispose();
        _hasLast.Dispose();
        _speech.Dispose();
        _attacks.Dispose();
        _food.Dispose();
        _writer?.Dispose();
        _writer = null;
        _disposed = true;
    }
}
