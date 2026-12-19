using System;

// The persistent per-agent tables that follow a row removal. Built once at start-up, outside the tick; the removal loop
// walks a plain array, so it neither allocates nor needs to change when a table is added. The registry never owns
// the tables: whoever allocated a table disposes it. Batch-local scratch (SurveySystem), the motion ownership map,
// colony membership and the spatial-grid snapshot are not agent rows and stay outside the registry.
public sealed class AgentSoaRegistry
{
    private IAgentSoaTable[] _tables = new IAgentSoaTable[16];
    private string[] _names = new string[16];
    private int _count;
    private bool _sealed;

    public int Count => _count;
    public bool IsSealed => _sealed;

    public string NameAt(int i) => (uint)i < (uint)_count ? _names[i] : null;
    public IAgentSoaTable TableAt(int i) => (uint)i < (uint)_count ? _tables[i] : null;

    public bool Contains(IAgentSoaTable table)
    {
        for (int i = 0; i < _count; i++)
            if (ReferenceEquals(_tables[i], table)) return true;
        return false;
    }

    public void Register(string name, IAgentSoaTable table)
    {
        if (table == null) throw new ArgumentNullException(nameof(table), "agent table '" + name + "' is null; use RegisterIfPresent for optional tables");
        if (_sealed) throw new InvalidOperationException("agent table registry is sealed; '" + name + "' registered too late");
        for (int i = 0; i < _count; i++)
            if (ReferenceEquals(_tables[i], table) || _names[i] == name)
                throw new InvalidOperationException("agent table '" + name + "' is registered twice");

        if (_count == _tables.Length)
        {
            Array.Resize(ref _tables, _count * 2);
            Array.Resize(ref _names, _count * 2);
        }
        _tables[_count] = table;
        _names[_count]  = name;
        _count++;
    }

    // An optional table that is disabled is not allocated and is skipped; a present one is registered like any other.
    public void RegisterIfPresent(string name, IAgentSoaTable table)
    {
        if (table != null) Register(name, table);
    }

    public void Seal() => _sealed = true;

    public void RemoveSwapBack(int index, int last)
    {
        var tables = _tables;
        for (int i = 0, n = _count; i < n; i++) tables[i].RemoveSwapBack(index, last);
    }
}
