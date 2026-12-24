using System;
using TheRavine.Generator;
using TheRavine.ViewControl;

public interface IEndless : IDisposable
{
    void UpdateChunk(long center);
    void Tick(long deadline);
    void OnChunkDirty(long chunkKey);
    void OnTerrainChanged(long chunkKey) { }
}

public interface IViewDirectional
{
    void SetSector(ViewSector sector);
}

public interface ISunCaster
{
    void SetSunReach(SunReach reach);
}
