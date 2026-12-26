using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;

namespace TheRavine.Generator
{
    // Raw copies of chunks, taken on the main thread in one pass so that they belong to one moment of the world.
    // A worker turns them into file bytes. The buffers are kept between checkpoints.
    public sealed class ChunkImages
    {
        private struct Image
        {
            public long Key;
            public byte DetailLevel;
            public int ErosionEpoch;
            public long LastTick, ObjectTick;
            public int Objects, ObjectCount;
            public int Edits, EditCount;
            public ChunkEcology Ecology;
        }

        private readonly List<Image> _images = new();
        private ObjectInstInfo[] _objects = new ObjectInstInfo[64];
        private int[] _editCells = new int[16];
        private float[] _editHeights = new float[16];
        private float[] _compaction = new float[SoilGrid.Cells];
        private int _objectCount, _editCount;

        public int Count => _images.Count;

        public void Clear()
        {
            _images.Clear();
            _objectCount = 0;
            _editCount = 0;
        }

        // The ecology object is taken by reference: a capture replaces it and never changes it.
        public int Add(long chunkKey, ChunkData chunk)
        {
            int row = _images.Count;
            var image = new Image
            {
                Key = chunkKey, DetailLevel = chunk.DetailLevel, ErosionEpoch = chunk.ErosionEpoch,
                LastTick = chunk.LastTick, ObjectTick = chunk.ObjectTick, Ecology = chunk.Ecology,
                Objects = _objectCount, ObjectCount = chunk.Objects.Length, Edits = _editCount, EditCount = chunk.HeightEdits.Count,
            };

            if (image.ObjectCount > 0)
            {
                Fit(ref _objects, _objectCount + image.ObjectCount);
                NativeArray<ObjectInstInfo>.Copy(chunk.Objects.AsArray(), 0, _objects, _objectCount, image.ObjectCount);
                _objectCount += image.ObjectCount;
            }

            if (image.EditCount > 0)
            {
                Fit(ref _editCells, _editCount + image.EditCount);
                Fit(ref _editHeights, _editCount + image.EditCount);
                var edits = chunk.HeightEdits.GetKeyValueArrays(Allocator.Temp);
                NativeArray<int>.Copy(edits.Keys, 0, _editCells, _editCount, image.EditCount);
                NativeArray<float>.Copy(edits.Values, 0, _editHeights, _editCount, image.EditCount);
                edits.Dispose();
                _editCount += image.EditCount;
            }

            Fit(ref _compaction, (row + 1) * SoilGrid.Cells);
            NativeArray<float>.Copy(chunk.Compaction, 0, _compaction, row * SoilGrid.Cells, SoilGrid.Cells);
            _images.Add(image);
            return row;
        }

        private static void Fit<T>(ref T[] array, int length)
        {
            if (array.Length < length) Array.Resize(ref array, Math.Max(array.Length * 2, length));
        }

        public void Write(BinaryWriter writer, int row)
        {
            Image image = _images[row];
            writer.Write(image.Key);
            writer.Write(image.DetailLevel);
            writer.Write(image.ErosionEpoch);
            writer.Write(image.LastTick);
            writer.Write(image.ObjectTick);
            writer.Write(image.ObjectCount);
            for (int i = 0; i < image.ObjectCount; i++) WriteObject(writer, _objects[image.Objects + i]);

            writer.Write(image.EditCount);
            for (int i = image.Edits; i < image.Edits + image.EditCount; i++)
            {
                writer.Write(_editCells[i]);
                writer.Write(_editHeights[i]);
            }

            var ecology = image.Ecology;
            writer.Write(ecology?.Fertility ?? -1f);
            writer.Write(ecology?.Depletion ?? 0f);
            var humus = ecology?.Humus;
            if (humus != null && humus.Length != SoilGrid.Cells) humus = null;
            float share = humus == null && ecology != null ? ecology.SoilEnergy / SoilGrid.Cells : 0f;
            for (int i = 0; i < SoilGrid.Cells; i++) writer.Write(humus != null ? humus[i] : share);
            int compaction = row * SoilGrid.Cells;
            for (int i = 0; i < SoilGrid.Cells; i++) writer.Write(SoilGrid.Quantize(_compaction[compaction + i]));
            WriteCorpses(writer, ecology);
            int seedSpecies = ecology?.TreeSeeds?.Length ?? 0;
            writer.Write(seedSpecies);
            for (int i = 0; i < seedSpecies; i++)
            {
                writer.Write(ecology.TreeSeeds[i].Sapling);
                writer.Write(ecology.TreeSeeds[i].Seeds);
            }
        }

        private static void WriteCorpses(BinaryWriter writer, ChunkEcology ecology)
        {
            int corpses = ecology?.Corpses.Count ?? 0;
            writer.Write(corpses);
            for (int i = 0; i < corpses; i++)
            {
                var corpse = ecology.Corpses[i];
                writer.Write(corpse.Cell);
                writer.Write(corpse.Energy);
                writer.Write(corpse.TabooColony);
                writer.Write(corpse.StrainId);
                writer.Write(corpse.LineageId);
                int count = corpse.Codons?.Length ?? 0;
                writer.Write(count);
                for (int j = 0; j < count; j++) writer.Write(corpse.Codons[j]);
            }
        }

        private static unsafe void WriteObject(BinaryWriter writer, ObjectInstInfo obj)
        {
            writer.Write(obj.PrefabID);
            writer.Write(obj.Position.x);
            writer.Write(obj.Position.y);
            writer.Write(obj.Position.z);
            writer.Write(obj.Amount);
            writer.Write(obj.PrimaryIdx);
            writer.Write(obj.SpawnConfig);
            writer.Write(obj.BaseLevel);
            writer.Write((byte)Math.Max((int)obj.Levels, 1));
            writer.Write((byte)obj.SecondaryCount);
            for (int k = 0; k < obj.SecondaryCount; k++) writer.Write((int)obj.SecondaryIdxs[k]);
        }
    }
}
