using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Generator;

public static class GrassSoilBuffer
{
    public const int Side  = 5;
    public const int Cells = Side * Side;
    public const int GridSide  = Side * SoilGrid.Side;
    public const int GridCells = GridSide * GridSide;

    private static readonly int BufferId  = Shader.PropertyToID("_SoilBuffer");
    private static readonly int GridId    = Shader.PropertyToID("_SoilGridBuffer");
    private static readonly int OriginId  = Shader.PropertyToID("_SoilOrigin");
    private static readonly int EnabledId = Shader.PropertyToID("_SoilEnabled");

    private static GraphicsBuffer buffer;
    private static GraphicsBuffer grid;

    public static int CellUploads { get; private set; }
    public static int GridUploads { get; private set; }

    // No graphics device (dedicated server): nothing is allocated or published; SoilShaderFeed keeps its CPU state.
    public static void EnsureBound()
    {
        if (!TheRavine.Base.GraphicsDeviceAvailability.HasDevice) return;
        if (buffer != null && buffer.IsValid() && grid != null && grid.IsValid()) return;

        buffer?.Release();
        grid?.Release();

        buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Cells, sizeof(float) * 4);
        var neutral = new float4[Cells];
        for (int i = 0; i < Cells; i++) neutral[i] = new float4(1f, 0f, 0f, 0f);
        buffer.SetData(neutral);

        grid = new GraphicsBuffer(GraphicsBuffer.Target.Structured, GridCells, sizeof(float) * 2);
        grid.SetData(new float2[GridCells]);

        Shader.SetGlobalBuffer(BufferId, buffer);
        Shader.SetGlobalBuffer(GridId, grid);
        Shader.SetGlobalFloat(EnabledId, 0f);
    }

    public static void Publish(NativeArray<float4> cells, NativeArray<float2> humusCompaction, Vector4 origin, bool cellsDirty, bool gridDirty)
    {
        EnsureBound();
        if (buffer == null) return;
        if (cellsDirty) { buffer.SetData(cells); CellUploads++; }
        if (gridDirty) { grid.SetData(humusCompaction); GridUploads++; }
        Shader.SetGlobalBuffer(BufferId, buffer);
        Shader.SetGlobalBuffer(GridId, grid);
        Shader.SetGlobalVector(OriginId, origin);
        Shader.SetGlobalFloat(EnabledId, 1f);
    }

    public static void Disable() => Shader.SetGlobalFloat(EnabledId, 0f);

    public static void Release()
    {
        Disable();
        buffer?.Release();
        buffer = null;
        grid?.Release();
        grid = null;
    }
}
