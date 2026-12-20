// Window sums of what the tick batches scheduled, written by SimulationLog into the perf columns and reset after every
// sample. Enabled only while a log with perf columns is open; otherwise Note returns at once.
public static class SchedulingCounters
{
    public static bool Enabled;

    // The performance overlay reads the newest batch. Only the Last* values are kept for it; the window sums stay with Enabled.
    public static bool Observed;
    public static int LastActive;
    public static int LastInstinctRows;
    public static int LastUtilityRows;
    public static int LastSurveyRows;
    public static bool LastDense;

    // CSV columns, in the order WriteValue is called for them.
    public static readonly string[] Columns =
    {
        "sched_batches", "sched_active_agents", "sched_instinct_rows", "sched_utility_rows", "sched_survey_rows",
        "sched_range_rows", "sched_batches_dense", "sched_batches_sparse", "sched_rows_per_active",
    };

    public static int Batches;
    public static int ActiveAgents;
    public static int InstinctRows;
    public static int UtilityRows;
    public static int SurveyRows;
    public static int RangeRows;
    public static int DenseBatches;
    public static int SparseBatches;

    public static void Note(int active, int instinctRows, int utilityRows, int surveyRows, int rangeRows, bool dense)
    {
        if (!Enabled && !Observed) return;
        LastActive = active;
        LastInstinctRows = instinctRows;
        LastUtilityRows = utilityRows;
        LastSurveyRows = surveyRows;
        LastDense = dense;
        if (!Enabled) return;
        Batches++;
        ActiveAgents += active;
        InstinctRows += instinctRows;
        UtilityRows  += utilityRows;
        SurveyRows   += surveyRows;
        RangeRows    += rangeRows;
        if (dense) DenseBatches++;
        else SparseBatches++;
    }

    // (instinct + utility rows) / (2 * active agents); -1 without active agents.
    public static float RowsPerActive()
        => ActiveAgents > 0 ? (InstinctRows + UtilityRows) / (2f * ActiveAgents) : -1f;

    public const int CountColumns = 8;

    // Count of Columns[column] for column < CountColumns; the last column is RowsPerActive.
    public static int CountOf(int column) => column switch
    {
        0 => Batches,
        1 => ActiveAgents,
        2 => InstinctRows,
        3 => UtilityRows,
        4 => SurveyRows,
        5 => RangeRows,
        6 => DenseBatches,
        _ => SparseBatches,
    };

    public static void Reset()
    {
        Batches = ActiveAgents = InstinctRows = UtilityRows = SurveyRows = RangeRows = DenseBatches = SparseBatches = 0;
    }
}
