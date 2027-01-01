using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public partial class WorldStorage
    {
        private const string Journal = "checkpoint.commit";

        internal static string DirectoryOf(string world)
        {
            if (!WorldRegistry.TryGetSafeWorldDirectory(world, out var root))
                throw new InvalidDataException("Invalid checkpoint directory");
            WorldRegistry.ExistsOnDisk(Path.GetDirectoryName(root));
            WorldRegistry.ExistsOnDisk(root);
            return root;
        }

        // Only changed files are staged. The marker is the commit point. Until it exists
        // readers use the old generation. After it exists replay must finish before load.
        internal async UniTask<bool> CommitAsync(string world, string stage, WorldState state,
            WorldConfiguration config, Func<bool> owns, Action sealedCheckpoint)
        {
            string root = DirectoryOf(world);
            string id = Path.GetFileName(stage);
            string key = "checkpoint_" + id;
            if (config.worldName != world || !float.IsFinite(config.timeScale))
                throw new InvalidDataException("Invalid checkpoint configuration");
            await Store.SaveAsync(key + "_state", state);
            await Store.SaveAsync(key + "_config", config);
            var files = await UniTask.RunOnThreadPool(() =>
            {
                var entries = new List<string> { id, state.worldIdentity };
                foreach (string path in Directory.EnumerateFiles(stage))
                {
                    string name = Path.GetFileName(path);
                    Destination(root, name);
                    entries.Add(name);
                    string digest = name == "population.bin" ? state.populationDigest : PopulationRepository.Digest(path);
                    entries.Add(new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + digest);
                }
                return entries;
            });
            await UniTask.SwitchToMainThread();
            await Store.SaveAsync(key + "_files", files);
            Flush();
            if (!owns()) return false;
            AtomicFile.WriteAllBytes(Path.Combine(root, Journal), Guid.ParseExact(id, "N").ToByteArray());
            sealedCheckpoint();
            await PublishAsync(world, state, config, files, false);
            return true;
        }

        internal async UniTask RecoverAsync(string world)
        {
            string root = DirectoryOf(world);
            string path = Path.Combine(root, Journal);
            string id;
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length != 16) throw new InvalidDataException("Incomplete checkpoint marker");
                using var reader = new BinaryReader(stream);
                id = new Guid(reader.ReadBytes(16)).ToString("N");
            }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }

            string key = "checkpoint_" + id;
            var files = await Store.LoadAsync<List<string>>(key + "_files");
            var state = await Store.LoadAsync<WorldState>(key + "_state");
            var config = await Store.LoadAsync<WorldConfiguration>(key + "_config");
            var old = await LoadDataAsync(world);
            if (files == null || files.Count < 2 || files.Count % 2 != 0 || files[0] != id ||
                state == null || config?.worldName != world || state.worldIdentity != files[1] ||
                old == null || old.worldIdentity != state.worldIdentity || old.seed != state.seed)
                throw new InvalidDataException("Checkpoint metadata missing or incompatible");
            await PublishAsync(world, state, config, files, true);
        }

        private async UniTask PublishAsync(string world, WorldState state, WorldConfiguration config,
            List<string> files, bool replay)
        {
            string root = DirectoryOf(world);
            string stage = Path.Combine(root, files[0]);
            await UniTask.RunOnThreadPool(() =>
            {
                WorldRegistry.ExistsOnDisk(stage);
                WorldRegistry.ExistsOnDisk(Path.Combine(root, "players"));
                WorldRegistry.ExistsOnDisk(Path.Combine(root, "chunks"));
                if (replay)
                {
                    for (int i = 2; i < files.Count; i += 2)
                    {
                        string target = Destination(root, files[i]);
                        string source = Path.Combine(stage, files[i]);
                        string path = WorldRegistry.ExistsOnDisk(source) ? source : target;
                        string length = new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (!files[i + 1].StartsWith(length + ":", StringComparison.Ordinal) ||
                            length + ":" + PopulationRepository.Digest(path) != files[i + 1])
                            throw new InvalidDataException("Incomplete checkpoint file: " + files[i]);
                    }
                }
                for (int i = 2; i < files.Count; i += 2)
                {
                    string target = Destination(root, files[i]);
                    string source = Path.Combine(stage, files[i]);
                    if (replay && !WorldRegistry.ExistsOnDisk(source)) continue;
                    if (File.Exists(target)) File.Replace(source, target, null);
                    else File.Move(source, target);
                }
            });
            await UniTask.SwitchToMainThread();
            await SaveFullAsync(world, state, config);
            File.Delete(Path.Combine(root, Journal));
            await DiscardAsync(stage, false);
        }

        internal async UniTask DiscardAsync(string stage, bool discardFiles = true)
        {
            try
            {
                string key = "checkpoint_" + Path.GetFileName(stage);
                await Store.DeleteAsync(key + "_files");
                await Store.DeleteAsync(key + "_state");
                await Store.DeleteAsync(key + "_config");
                if (Directory.Exists(stage)) Directory.Delete(stage, discardFiles);
            }
            catch (Exception ex) { RavineLog.Warning($"Checkpoint cleanup failed: {ex.Message}"); }
        }

        private static string Destination(string root, string name)
        {
            if (name == "population.bin" || name == "explored.bin") return Path.Combine(root, name);
            if (string.IsNullOrEmpty(name) || name.Length > 64 || name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0)
                throw new InvalidDataException("Invalid checkpoint path");
            string stem = Path.GetFileNameWithoutExtension(name);
            if (Path.GetExtension(name) == ".player" && Guid.TryParseExact(stem, "N", out _))
                return Path.Combine(root, "players", name);
            string[] xy = stem.Split('_');
            if (Path.GetExtension(name) == ".chunk" && xy.Length == 2 && int.TryParse(xy[0], out _) && int.TryParse(xy[1], out _))
                return Path.Combine(root, "chunks", name);
            throw new InvalidDataException("Unknown checkpoint file");
        }
    }
}
