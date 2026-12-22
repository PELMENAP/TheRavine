using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    // Scripts that come with the game. Each is copied once into the player's own files and belongs to the player
    // from then on: an edited copy is never overwritten and a deleted one does not come back by itself.
    public static class RiveSamples
    {
        private const string PlayerFolder = "Rive/Player";
        private const string DeveloperFolder = "Rive/Developer";
        private const string InstalledKey = "script_samples_installed";

        // The developer samples use commands that a release build does not have.
        public static SortedDictionary<string, string> LoadAll(bool developer)
        {
            var samples = new SortedDictionary<string, string>();
            Read(PlayerFolder, samples);
            if (developer) Read(DeveloperFolder, samples);
            return samples;
        }

        public static async UniTask InstallAsync(IReadOnlyDictionary<string, string> samples,
            IFileManager<string, string> files, IAsyncPersistentStorage storage)
        {
            var installed = await storage.LoadAsync<List<string>>(InstalledKey) ?? new List<string>();
            int before = installed.Count;
            foreach (var sample in samples)
            {
                if (installed.Contains(sample.Key)) continue;
                if (!await files.ExistsAsync(sample.Key)) await files.SaveAsync(sample.Key, sample.Value);
                installed.Add(sample.Key);
            }
            if (installed.Count > before) await storage.SaveAsync(InstalledKey, installed);
        }

        // The first line of a sample is a comment that says what it does.
        public static string Describe(string source)
        {
            int end = source.IndexOf('\n');
            return (end < 0 ? source : source.Substring(0, end)).TrimStart('&', ' ');
        }

        private static void Read(string folder, SortedDictionary<string, string> into)
        {
            foreach (var asset in Resources.LoadAll<TextAsset>(folder))
                into[asset.name] = asset.text.Replace("\r", string.Empty);
        }
    }
}
