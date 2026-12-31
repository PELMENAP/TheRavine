using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public partial class WorldRegistry
    {
        private const string ChangeKey = "world_catalogue_change";

        private void NotifyWorlds()
        {
            try { AvailableWorldsChanged?.Invoke(); }
            catch (Exception ex) { logger.LogError($"World list notification failed: {ex}"); }
        }

        private bool NewNameAllowed(string name)
        {
            if (!TryGetSafeWorldDirectory(name, out _) || name.EndsWith(".", StringComparison.Ordinal) ||
                name.IndexOfAny("<>:\"|?*".ToCharArray()) >= 0) return false;
            foreach (char c in name) if (char.IsControl(c)) return false;
            string device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (device is "CON" or "PRN" or "AUX" or "NUL" ||
                device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) && char.IsDigit(device[3])) return false;
            return !AvailableWorlds.Exists(w => string.Equals(w, name, StringComparison.OrdinalIgnoreCase));
        }

        private async UniTask<bool> DestinationFreeAsync(string name)
        {
            await RecoverCatalogueAsync();
            string path = WorldStorage.DirectoryOf(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return !ExistsOnDisk(path) && !await storage.ExistsAsync(name) &&
                !await storage.Store.ExistsAsync("world_settings_" + name);
        }

        internal static bool ExistsOnDisk(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Refusing linked world directory");
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        public async UniTask<bool> DeleteWorldAsync(string worldId)
        {
            if (!CanChange(worldId) || currentWorldId.Value == worldId) return false;
            isLoading.Value = true;
            await checkpointGate.WaitAsync();
            try
            {
                if (disposed || InScene || currentWorldId.Value == worldId) return false;
                await RecoverCatalogueAsync();
                await storage.RecoverAsync(worldId);
                await ChangeCatalogueAsync(worldId, "", null, null);
                AvailableWorlds.Remove(worldId);
                NotifyWorlds();
                return true;
            }
            catch (Exception ex)
            {
                logger.LogError($"[WorldRegistry] Delete failed: {ex}");
                return false;
            }
            finally
            {
                checkpointGate.Release();
                if (!disposed) isLoading.Value = false;
            }
        }

        private bool CanChange(string world) => !disposed && !InScene && !isLoading.Value &&
            populationProvider == null && profileSessions == null && AvailableWorlds.Contains(world) &&
            TryGetSafeWorldDirectory(world, out _);

        public async UniTask<bool> RenameWorldAsync(string oldName, string newName)
        {
            newName = newName?.Trim();
            if (!CanChange(oldName) || !NewNameAllowed(newName)) return false;
            isLoading.Value = true;
            await checkpointGate.WaitAsync();
            try
            {
                if (disposed || InScene || !AvailableWorlds.Contains(oldName) || !await DestinationFreeAsync(newName)) return false;
                await storage.RecoverAsync(oldName);
                bool current = currentWorldId.Value == oldName;
                var (state, config) = await storage.LoadFullAsync(oldName);
                long captured = revision;
                state = (current ? currentState : state).Clone();
                config = (current ? currentConfig : config).Clone();
                state.EnsureWorldIdentity(oldName);
                config.worldName = newName;
                config.lastModifiedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                await ChangeCatalogueAsync(oldName, newName, state, config);
                AvailableWorlds[AvailableWorlds.IndexOf(oldName)] = newName;
                if (current)
                {
                    currentConfig.worldName = newName;
                    currentConfig.lastModifiedTime = config.lastModifiedTime;
                    hasUnsavedChanges = captured != revision;
                    currentWorldId.Value = newName;
                }
                try { WorldRenamed?.Invoke(oldName, newName); }
                catch (Exception ex) { logger.LogError($"Rename notification failed: {ex}"); }
                NotifyWorlds();
                return true;
            }
            catch (Exception ex)
            {
                logger.LogError($"[WorldRegistry] Rename failed: {ex}");
                return false;
            }
            finally
            {
                checkpointGate.Release();
                if (!disposed) isLoading.Value = false;
            }
        }

        // The catalogue is the commit point. A token inside the moved directory proves
        // ownership on rollback, even when another process has occupied the destination.
        private async UniTask ChangeCatalogueAsync(string from, string to, WorldState state, WorldConfiguration config)
        {
            var ids = new List<string>(await storage.GetAllWorldIdsAsync());
            var previous = new List<string>(ids);
            if (from != "" && !ids.Remove(from) || to != "" && ids.Contains(to))
                throw new IOException("World catalogue changed");
            if (to != "") ids.Add(to);
            string token = Guid.NewGuid().ToString("N");
            string source = from == "" ? null : WorldStorage.DirectoryOf(from);
            bool move = source != null && ExistsOnDisk(source);
            var change = new List<string> { from, to, token, move ? "move" : "metadata" };
            await storage.Store.SaveAsync(ChangeKey, change);
            storage.Flush();
            bool updatingList = false;
            try
            {
                if (to != "")
                {
                    await storage.SaveSettingsAsync(to, config);
                    await storage.Store.SaveAsync(WorldStateRepository.WorldKeyPrefix + to, state);
                    storage.Flush();
                }
                if (move)
                {
                    using (File.Open(Proof(source, token), FileMode.CreateNew, FileAccess.Write)) { }
                    Directory.Move(source, Target(to, token));
                }
                else if (to != "" && ExistsOnDisk(WorldStorage.DirectoryOf(to)))
                    throw new IOException("Destination appeared during world creation");
                updatingList = true;
                await storage.Store.SaveAsync(WorldStateRepository.WorldsListKey, ids);
                storage.Flush();
            }
            catch
            {
                // A failed flush can leave the attempted list visible in PlayerPrefs memory.
                if (updatingList)
                {
                    await storage.Store.SaveAsync(WorldStateRepository.WorldsListKey, previous);
                    storage.Flush();
                }
                await FinishChangeAsync(change, false);
                throw;
            }
            try { await FinishChangeAsync(change, true); }
            catch (Exception ex)
            {
                logger.LogWarning($"World catalogue cleanup pending: {ex.Message}");
                if (to == "")
                {
                    AvailableWorlds.Remove(from);
                    NotifyWorlds();
                    throw;
                }
            }
        }

        private static string Target(string to, string token) =>
            to == "" ? GetWorldDirectory(".deleted-" + token) : WorldStorage.DirectoryOf(to);

        private static string Proof(string directory, string token) => Path.Combine(directory, ".move-" + token);

        private async UniTask RecoverCatalogueAsync()
        {
            if (!await storage.Store.ExistsAsync(ChangeKey)) return;
            var change = await storage.Store.LoadAsync<List<string>>(ChangeKey);
            if (change == null || change.Count != 4 || !Guid.TryParseExact(change[2], "N", out _) ||
                change[3] != "move" && change[3] != "metadata" || change[3] == "move" && change[0] == "" ||
                string.Equals(change[0], change[1], StringComparison.OrdinalIgnoreCase) || change[0] != "" && !TryGetSafeWorldDirectory(change[0], out _) ||
                change[1] != "" && !TryGetSafeWorldDirectory(change[1], out _))
                throw new InvalidDataException("Invalid world catalogue journal");
            var ids = new List<string>(await storage.GetAllWorldIdsAsync());
            bool committed = change[1] != "" ? ids.Contains(change[1]) : !ids.Contains(change[0]);
            if (change[0] != "" && ids.Contains(change[0]) == committed)
                throw new InvalidDataException("Ambiguous world catalogue");
            await FinishChangeAsync(change, committed);
        }

        private async UniTask FinishChangeAsync(List<string> change, bool committed)
        {
            string from = change[0], to = change[1], token = change[2];
            if (change[3] == "move")
            {
                string source = WorldStorage.DirectoryOf(from);
                string target = Target(to, token);
                if (!committed && !ExistsOnDisk(source))
                {
                    if (!ExistsOnDisk(target) || !File.Exists(Proof(target, token)))
                        throw new IOException("Cannot locate original world directory");
                    Directory.Move(target, source);
                }
                else if (!committed && File.Exists(Proof(target, token)))
                    throw new IOException("Original world path occupied during rollback");
                if (committed && to == "")
                {
                    if (ExistsOnDisk(target))
                    {
                        if (!File.Exists(Proof(target, token))) throw new IOException("Unrecognized deletion directory");
                        Directory.Delete(target, true);
                    }
                }
                else
                {
                    if (committed && !ExistsOnDisk(target)) throw new IOException("Missing renamed world directory");
                    File.Delete(Proof(committed ? target : source, token));
                }
            }
            string obsolete = committed ? from : to;
            if (obsolete != "")
            {
                await storage.Store.DeleteAsync(WorldStateRepository.WorldKeyPrefix + obsolete);
                await storage.Store.DeleteAsync("world_settings_" + obsolete);
                storage.Flush();
            }
            await storage.Store.DeleteAsync(ChangeKey);
            storage.Flush();
        }
    }
}
