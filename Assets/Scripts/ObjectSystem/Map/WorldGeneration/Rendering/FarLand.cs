using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.Extensions;

namespace TheRavine.Generator.EndlessGenerators
{
    // Large shapes of the land around the viewer, sampled from the generator of the chunks, for what is not explored yet.
    // A ring texture along x made of tiles of the size of one chunk job; the depth is fixed.
    public sealed class FarLand : IDisposable
    {
        private const int Side = MapGenerator.TerrainSide;
        private const int StepCells = 32;
        private const float TexelSize = StepCells * MapGenerator.TerrainScale;
        private const float TileSize = Side * TexelSize;
        private const int ChunksPerTexelShift = 1;

        private static readonly int LandId = Shader.PropertyToID("_FarLand");
        private static readonly int AreaId = Shader.PropertyToID("_FarLandArea");

        private readonly MapGenerator generator;
        private readonly int tilesX;
        private readonly int tilesZ;
        private readonly Texture2D texture;
        private readonly Queue<int2> pending = new(64);

        private int centerTile;
        private bool hasCenter;
        private bool dirty;
#if UNITY_EDITOR
        internal bool Uploaded => hasCenter && !dirty && pending.Count == 0;
#endif

        public FarLand(MapGenerator generator, float reachX, float depth)
        {
            this.generator = generator;
            // The viewer stands anywhere in the middle tile, so one tile more on each side.
            tilesX = 2 * ((int)math.ceil(reachX / TileSize) + 1);
            tilesZ = 2 * (int)math.ceil(depth / TileSize);

            texture = new Texture2D(tilesX * Side, tilesZ * Side, TextureFormat.RGBAHalf, false, true)
            {
                name = "FarLand",
                filterMode = FilterMode.Bilinear,
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp
            };
            Shader.SetGlobalTexture(LandId, texture);
            Shader.SetGlobalVector(AreaId, new Vector4(1f / (tilesX * TileSize), 1f / (tilesZ * TileSize), 0.5f, 0f));
        }

        public void MoveTo(float x)
        {
            int tile = (int)math.floor(x / TileSize);
            int shift = hasCenter ? tile - centerTile : tilesX;
            if (shift == 0) return;
            centerTile = tile;
            hasCenter = true;

            if (math.abs(shift) >= tilesX)
            {
                pending.Clear();
                for (int i = 0; i < tilesX; i++) Request(tile - tilesX / 2 + i);
                while (pending.Count > 0) Sample(pending.Dequeue());
                return;
            }

            for (int i = 0; i < math.abs(shift); i++)
                Request(shift > 0 ? tile + tilesX / 2 - 1 - i : tile - tilesX / 2 + i);
        }

        private void Request(int tileX)
        {
            for (int z = -tilesZ / 2; z < tilesZ / 2; z++) pending.Enqueue(new int2(tileX, z));
        }

        // One tile costs about as much as the noise of one chunk.
        public void Tick()
        {
            if (pending.Count > 0) Sample(pending.Dequeue());
            if (!dirty || pending.Count > 0) return;
            dirty = false;
            texture.Apply(false, false);
        }

        private void Sample(int2 tile)
        {
            if (tile.x < centerTile - tilesX / 2 || tile.x >= centerTile + tilesX / 2) return;

            int firstChunk = (tile.y * Side) >> ChunksPerTexelShift;
            ChunkGenerator first = generator.GeneratorAt(firstChunk);
            ChunkGenerator last = generator.GeneratorAt(firstChunk + (Side >> ChunksPerTexelShift) - 1);
            Write(tile, first);
            if (last != first) Write(tile, last);
            dirty = true;
        }

        // Only the rows whose chunks this generator builds.
        private void Write(int2 tile, ChunkGenerator source)
        {
            int2 origin = tile * (Side * StepCells) + StepCells / 2;
            source.SampleFar(origin.x, origin.y, StepCells, out NativeArray<float>.ReadOnly heights, out NativeArray<float2>.ReadOnly climate);

            int column = tile.x % tilesX;
            if (column < 0) column += tilesX;
            int row = tile.y + tilesZ / 2;
            int width = tilesX * Side;
            NativeArray<half4> pixels = texture.GetPixelData<half4>(0);
            for (int z = 0; z < Side; z++)
            {
                if (generator.GeneratorAt((tile.y * Side + z) >> ChunksPerTexelShift) != source) continue;
                int from = z * Side;
                int to = (row * Side + z) * width + column * Side;
                for (int x = 0; x < Side; x++)
                    pixels[to + x] = new half4(new float4(heights[from + x] * MapGenerator.maxTerrainHeight, climate[from + x], 1f));
            }
        }

        public void Dispose()
        {
            if (texture != null) UnityEngine.Object.Destroy(texture);
        }
    }
}
