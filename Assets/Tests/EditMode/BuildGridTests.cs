using NUnit.Framework;
using TheRavine.Extensions;
using TheRavine.Generator;

[Category("Core")]
public class BuildGridTests
{
    private const int Last = MapGenerator.BuildSide - 1;
    private const int TerrainLast = MapGenerator.TerrainSide - 1;

    [Test]
    public void ConstantsTieTheTwoGridsToTheChunk()
    {
        Assert.AreEqual(2, MapGenerator.BuildSub);
        Assert.AreEqual(128, MapGenerator.BuildSide);
        Assert.AreEqual(MapGenerator.chunkSize, MapGenerator.BuildSide * MapGenerator.BuildScale);
        Assert.AreEqual(MapGenerator.TerrainScale, MapGenerator.BuildSub * MapGenerator.BuildScale);
        Assert.AreEqual(ChunkData.TerrainCells, MapGenerator.BuildCells / (MapGenerator.BuildSub * MapGenerator.BuildSub));
        Assert.AreEqual(MapGenerator.BuildSide, 1 << MapGenerator.BuildRowShift);
        Assert.AreEqual(MapGenerator.BuildSide - 1, MapGenerator.BuildRowMask);
    }

    [Test]
    public void ChunkDataAllocatesObjectLayerOnBuildCellsAndTerrainLayerOnTerrainCells()
    {
        using var chunk = new ChunkData();

        Assert.AreEqual(MapGenerator.BuildCells, ChunkData.BuildCells);
        Assert.AreEqual(ChunkData.BuildCells, chunk.Occupancy.Length);
        Assert.AreEqual(ChunkData.BuildCells, chunk.UpperCount.Length);

        Assert.AreEqual(ChunkData.TerrainCells, chunk.HeightRaw.Length);
        Assert.AreEqual(ChunkData.TerrainCells, chunk.BiomeMap.Length);
        Assert.AreEqual(ChunkData.TerrainCells, chunk.MoveCost.Length);
        Assert.AreEqual(ChunkData.TerrainCells, chunk.Climate.Length);
        Assert.AreEqual(ChunkData.TerrainCells, chunk.RiverBlend.Length);
        Assert.AreEqual(ChunkData.TerrainCells, chunk.WaterDistance.Length);
    }

    [Test]
    public void BuildIdxOfTheFourChunkCorners()
    {
        Assert.AreEqual(0, MapGenerator.BuildIdx(0, 0));
        Assert.AreEqual(Last, MapGenerator.BuildIdx(Last, 0));
        Assert.AreEqual(Last * MapGenerator.BuildSide, MapGenerator.BuildIdx(0, Last));
        Assert.AreEqual(MapGenerator.BuildCells - 1, MapGenerator.BuildIdx(Last, Last));
    }

    [Test]
    public void TerrainIdxOfBuildOfTheFourChunkCorners()
    {
        Assert.AreEqual(0, MapGenerator.TerrainIdxOfBuild(MapGenerator.BuildIdx(0, 0)));
        Assert.AreEqual(TerrainLast, MapGenerator.TerrainIdxOfBuild(MapGenerator.BuildIdx(Last, 0)));
        Assert.AreEqual(TerrainLast * MapGenerator.TerrainSide, MapGenerator.TerrainIdxOfBuild(MapGenerator.BuildIdx(0, Last)));
        Assert.AreEqual(ChunkData.TerrainCells - 1, MapGenerator.TerrainIdxOfBuild(MapGenerator.BuildIdx(Last, Last)));
    }

    [Test]
    public void BuildAnchorOfTheFourChunkCornersIsTheEvenBuildCell()
    {
        Assert.AreEqual(MapGenerator.BuildIdx(0, 0), MapGenerator.BuildAnchorOf(0));
        Assert.AreEqual(MapGenerator.BuildIdx(Last - 1, 0), MapGenerator.BuildAnchorOf(TerrainLast));
        Assert.AreEqual(MapGenerator.BuildIdx(0, Last - 1), MapGenerator.BuildAnchorOf(TerrainLast * MapGenerator.TerrainSide));
        Assert.AreEqual(MapGenerator.BuildIdx(Last - 1, Last - 1), MapGenerator.BuildAnchorOf(ChunkData.TerrainCells - 1));
    }

    [Test]
    public void EveryTerrainCellOwnsExactlyItsFourBuildCells()
    {
        var owner = new int[MapGenerator.BuildCells];
        for (int i = 0; i < owner.Length; i++) owner[i] = -1;

        for (int terrain = 0; terrain < ChunkData.TerrainCells; terrain++)
        {
            int anchor = MapGenerator.BuildAnchorOf(terrain);
            Assert.AreEqual(0, MapGenerator.BuildCellX(anchor) & 1);
            Assert.AreEqual(0, MapGenerator.BuildCellZ(anchor) & 1);
            Assert.AreEqual(terrain, MapGenerator.TerrainIdxOfBuild(anchor));

            for (int dz = 0; dz < MapGenerator.BuildSub; dz++)
            for (int dx = 0; dx < MapGenerator.BuildSub; dx++)
            {
                int build = MapGenerator.BuildIdx(MapGenerator.BuildCellX(anchor) + dx, MapGenerator.BuildCellZ(anchor) + dz);
                Assert.AreEqual(terrain, MapGenerator.TerrainIdxOfBuild(build));
                Assert.AreEqual(-1, owner[build]);
                owner[build] = terrain;
            }
        }

        for (int i = 0; i < owner.Length; i++) Assert.AreNotEqual(-1, owner[i]);
    }

    [Test]
    public void WorldPositionsAtChunkBordersLandInTheRightChunkAndCell()
    {
        Assert.AreEqual(Position2Int.Pack(0, 0), MapGenerator.WorldToChunk(Position2Int.Pack(MapGenerator.chunkSize - 1, 0)));
        Assert.AreEqual(Position2Int.Pack(1, 0), MapGenerator.WorldToChunk(Position2Int.Pack(MapGenerator.chunkSize, 0)));
        Assert.AreEqual(Position2Int.Pack(-1, -1), MapGenerator.WorldToChunk(Position2Int.Pack(-1, -1)));

        Assert.AreEqual(Last, MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(Last, 0)));
        Assert.AreEqual(0, MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(MapGenerator.chunkSize, 0)));
        Assert.AreEqual(MapGenerator.BuildCells - 1, MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(-1, -1)));
        Assert.AreEqual(MapGenerator.BuildIdx(0, Last), MapGenerator.WorldToLocalIdxBuild(Position2Int.Pack(0, -1)));

        Assert.AreEqual(TerrainLast, MapGenerator.WorldToLocalIdxTerrain(Position2Int.Pack(Last, 0)));
        Assert.AreEqual(0, MapGenerator.WorldToLocalIdxTerrain(Position2Int.Pack(MapGenerator.chunkSize, 0)));
        Assert.AreEqual(ChunkData.TerrainCells - 1, MapGenerator.WorldToLocalIdxTerrain(Position2Int.Pack(-1, -1)));
    }

    [Test]
    public void BuildCellKeysFollowWorldChunksAcrossTheBorder()
    {
        for (int x = -MapGenerator.BuildSide - 2; x <= MapGenerator.BuildSide + 2; x++)
        {
            long world = Position2Int.Pack(x, 3 - x);
            long cell = MapGenerator.BuildCellOf(world);
            Assert.AreEqual(MapGenerator.WorldToChunk(world),
                MapGenerator.CellToChunkBuild(Position2Int.GetX(cell), Position2Int.GetY(cell)));
            Assert.AreEqual(MapGenerator.WorldToLocalIdxBuild(world),
                MapGenerator.CellToLocalIdxBuild(Position2Int.GetX(cell), Position2Int.GetY(cell)));
            Assert.AreEqual(world, MapGenerator.BuildCellToWorld(cell));
        }
    }

    [Test]
    public void TerrainAndBuildFormsAgreeOnTheTerrainCellOfAWorldPosition()
    {
        for (int x = -3; x <= 3 * MapGenerator.BuildSide; x += 7)
        for (int z = -3; z <= 3 * MapGenerator.BuildSide; z += 11)
        {
            long world = Position2Int.Pack(x, z);
            Assert.AreEqual(MapGenerator.WorldToLocalIdxTerrain(world),
                MapGenerator.TerrainIdxOfBuild(MapGenerator.WorldToLocalIdxBuild(world)));
        }
    }
}
