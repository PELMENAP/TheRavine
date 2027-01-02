using System;
using TheRavine.Base;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TheRavine.Extensions
{
    public class GestureRepository
    {
        private const string FileName = "gestures.bin";
        public const long MaxFileBytes = 1L << 20;
        public const int MaxGestures = 256;
        public const int MaxNameLength = 64;
        public const int MaxSamples = 5;
        private bool _readFailed;
        private readonly List<Gesture> gestures = new();
        private static string RepositoryPath =>
            Path.Combine(Application.persistentDataPath, FileName);
        public IReadOnlyList<Gesture> Entries => gestures;
        public event Action<int> OnEntryAdded;
        public event Action<int> OnEntryRemoved;
        public void Load()
        {
            
            gestures.Clear();
            _readFailed = false;

            if (!File.Exists(RepositoryPath))
            {
                RestoreDefaults();
                return;
            }

            _readFailed = true;
            if (!AtomicFile.TryReadAllBytes(RepositoryPath, MaxFileBytes, out byte[] bytes))
            {
                RavineLog.Warning($"[GestureRepository] {FileName} is larger than {MaxFileBytes} bytes, file ignored");
                return;
            }

            List<Gesture> loadedGestures;
            try
            {
                using var io = new SaveArchive(SaveArchive.Kind.Gestures, bytes);
                loadedGestures = Transfer(io, null);
                io.Finish();
            }
            catch (Exception e)
            {
                RavineLog.Warning($"[GestureRepository] {FileName} is corrupted, file ignored: {e.Message}");
                return;
            }

            _readFailed = false;
            if (loadedGestures == null) return;

            int skipped = 0;
            for (int i = 0; i < loadedGestures.Count; i++)
            {
                if (gestures.Count >= MaxGestures || !IsValid(loadedGestures[i]))
                {
                    skipped++;
                    continue;
                }
                gestures.Add(loadedGestures[i]);
            }

            _readFailed = skipped > 0;
            if (_readFailed)
                RavineLog.Warning($"[GestureRepository] {skipped} gestures were skipped as invalid or over the limit of {MaxGestures}");
        }

        public void RestoreDefaults()
        {
            if (_readFailed) return;
            int first = gestures.Count;
            foreach (var sample in GestureDefaults.Create())
            {
                if (gestures.Count == MaxGestures) break;
                if (CountSamples(sample.Name) == 0) gestures.Add(sample);
            }
            if (gestures.Count == first) return;
            Save();
            OnEntryAdded?.Invoke(first);
        }

        private static bool IsValid(Gesture gesture)
        {
            if (gesture == null || gesture.Points == null || gesture.Theta == null) return false;
            if (gesture.Points.Length != Gesture.SAMPLING_RESOLUTION || gesture.Theta.Length != gesture.Points.Length) return false;
            if (gesture.Name != null && gesture.Name.Length > MaxNameLength) return false;

            for (int i = 0; i < gesture.Points.Length; i++)
            {
                if (!float.IsFinite(gesture.Points[i].X) || !float.IsFinite(gesture.Points[i].Y) || !float.IsFinite(gesture.Theta[i]))
                    return false;
            }
            return true;
        }

        private static List<Gesture> Transfer(SaveArchive io, List<Gesture> list)
        {
            int count = io.Count(list?.Count ?? -1, MaxGestures, 1);
            if (count < 0) return null;
            if (io.Reading) list = new List<Gesture>(count);
            for (int i = 0; i < count; i++)
            {
                var g = io.Reading ? new Gesture() : list[i];
                int fields = io.Members(g == null, 3);
                if (fields != 3) throw new InvalidDataException("Invalid gesture record");
                int n = io.Count(g.Points?.Length ?? -1, Gesture.SAMPLING_RESOLUTION, 12);
                if (n != Gesture.SAMPLING_RESOLUTION) throw new InvalidDataException("Invalid point count");
                if (io.Reading) g.Points = new Point[n];
                for (int j = 0; j < n; j++)
                {
                    float x = g.Points[j].X, y = g.Points[j].Y;
                    int stroke = g.Points[j].StrokeID;
                    io.Field(ref x);
                    io.Field(ref y);
                    io.Field(ref stroke);
                    if (io.Reading) g.Points[j] = new Point(x, y, stroke);
                }
                if (io.Count(g.Theta?.Length ?? -1, n, sizeof(float)) != n)
                    throw new InvalidDataException("Invalid descriptor count");
                if (io.Reading) g.Theta = new float[n];
                for (int j = 0; j < n; j++) io.Field(ref g.Theta[j]);
                io.Field(ref g.Name, MaxNameLength);
                if (io.Reading) list.Add(g);
            }
            return list;
        }

        public void Save()
        {
            if (_readFailed) return;

            try
            {
                using var io = new SaveArchive(SaveArchive.Kind.Gestures);
                Transfer(io, gestures);
                AtomicFile.WriteAllBytes(RepositoryPath, io.Finish());
            }
            catch (IOException e)
            {
                RavineLog.Error($"[GestureRepository] Save failed: {e.Message}");
            }
        }

        public bool Add(Point[] points, string gestureName)
        {
            if (_readFailed) return false;
            if (gestureName.Length > MaxNameLength)
            {
                RavineLog.Warning($"[GestureRepository] Gesture name is longer than {MaxNameLength} characters");
                return false;
            }

            if (gestures.Count >= MaxGestures)
            {
                RavineLog.Warning($"[GestureRepository] Gesture limit {MaxGestures} reached");
                return false;
            }

            if (CountSamples(gestureName) >= MaxSamples)
            {
                RavineLog.Warning($"[GestureRepository] Gesture already has {MaxSamples} samples");
                return false;
            }

            gestures.Add(new Gesture(points, gestureName));
            Save();

            OnEntryAdded?.Invoke(gestures.Count - 1);
            return true;
        }

        // Gestures of one name are samples of one gesture: the recogniser takes the closest of them.
        public int CountSamples(string gestureName)
        {
            int count = 0;
            foreach (Gesture gesture in gestures)
                if (gesture.Name == gestureName) count++;
            return count;
        }

        public void RemoveAt(int index)
        {
            if (_readFailed) return;
            gestures.RemoveAt(index);
            Save();

            OnEntryRemoved?.Invoke(index);
        }

    }
}