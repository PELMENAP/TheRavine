using System.IO;
using System.Text;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEngine;

// Per-frame CSV for the stage D sector and streaming runs: sector index, active terrain blocks, built blocks,
// frame time, camera pose and daylight. Diagnostic only: it formats text every frame, so allocation and frame
// measurements are taken with the trace off.
internal sealed class LightingTrace
{
    private readonly StringBuilder line = new(160);
    private StreamWriter writer;
    private int frame, lastBuilt;
    private float start;

    public bool Running => writer != null;
    public string Path { get; private set; }

    public string Start()
    {
        if (writer != null) return Path;
        Path = System.IO.Path.Combine(Application.persistentDataPath, $"stageD-trace-{System.DateTime.Now:yyyyMMdd-HHmmss}.csv");
        writer = new StreamWriter(Path, false, Encoding.UTF8);
        writer.WriteLine("frame,t,dt_ms,sector,active_blocks,built_blocks,built_delta,day_phase,yaw,x,y,z,requested,effective,fallback");
        frame = 0;
        lastBuilt = -1;
        start = Time.unscaledTime;
        return Path;
    }

    public void Stop()
    {
        writer?.Dispose();
        writer = null;
    }

    public void Sample(MapGenerator map, Camera camera, in LightingStatus status)
    {
        if (writer == null) return;
        int built = map != null ? map.TerrainBuiltBlocks : 0;
        Vector3 p = camera != null ? camera.transform.position : Vector3.zero;
        float yaw = camera != null ? camera.transform.eulerAngles.y : 0f;
        line.Clear()
            .Append(frame++).Append(',').Append(Time.unscaledTime - start).Append(',').Append(Time.unscaledDeltaTime * 1000f).Append(',')
            .Append(map != null ? map.Sector.Index : -1).Append(',').Append(map != null ? map.TerrainActiveBlocks : 0).Append(',')
            .Append(built).Append(',').Append(lastBuilt < 0 ? 0 : built - lastBuilt).Append(',').Append(WorldDayPhase.Value).Append(',')
            .Append(yaw).Append(',').Append(p.x).Append(',').Append(p.y).Append(',').Append(p.z).Append(',')
            .Append(status.Requested).Append(',').Append(status.Effective).Append(',').Append(status.Fallback);
        lastBuilt = built;
        writer.WriteLine(line);
    }
}
