using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// Frame Timing Stats feed FrameTimingManager (FrameBottleneckClassifier) at a small per-frame cost, so a build gets them only
// when it is a development build; a release build keeps them off, together with the debug dashboard that reads them. The
// project setting is put back after the build, so building does not change what is committed.
public sealed class FrameTimingBuildSetup : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    private const string PreviousKey = "FrameTimingBuildSetup.Previous";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        bool development = (report.summary.options & BuildOptions.Development) != 0;
        SessionState.SetInt(PreviousKey, PlayerSettings.enableFrameTimingStats ? 1 : 0);
        PlayerSettings.enableFrameTimingStats = development;
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        int previous = SessionState.GetInt(PreviousKey, -1);
        if (previous < 0) return;
        PlayerSettings.enableFrameTimingStats = previous == 1;
        SessionState.EraseInt(PreviousKey);
    }
}
