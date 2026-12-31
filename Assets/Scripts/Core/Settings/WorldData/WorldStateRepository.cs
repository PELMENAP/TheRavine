using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Security;
using System.Threading;


namespace TheRavine.Base
{
    public class WorldStateRepository : IFileManager<string, WorldState>
    {
        private readonly IAsyncPersistentStorage _storage;
        internal IAsyncPersistentStorage Storage => _storage;
        internal const string WorldsListKey = "worlds_list";
        internal const string WorldKeyPrefix  = "world_data_";

        public WorldStateRepository(IAsyncPersistentStorage storage)
        {
            _storage = storage;
        }

        public async UniTask SaveAsync(string worldId, WorldState data)
        {
            string key = WorldKeyPrefix + worldId;
            await _storage.SaveAsync(key, data);

            var list = await ListIdsAsync() as List<string>;
            if (!list.Contains(worldId))
            {
                list.Add(worldId);
                await _storage.SaveAsync(WorldsListKey, list);
            }
        }

        public async UniTask<WorldState> LoadAsync(string worldId)
        {
            string key = WorldKeyPrefix + worldId;
            WorldState state = await _storage.LoadAsync<WorldState>(key);
            state?.MigrateStarterKit();
            return state;
        }

        public UniTask<bool> ExistsAsync(string worldId) => ExistsAsync(worldId, default);

        public async UniTask<bool> ExistsAsync(string worldId, CancellationToken ct)
        {
            string key = WorldKeyPrefix + worldId;
            return await _storage.ExistsAsync(key, ct);
        }

        public async UniTask DeleteAsync(string worldId)
        {
            string key = WorldKeyPrefix + worldId;
            await _storage.DeleteAsync(key);

            var list = await ListIdsAsync() as List<string>;
            if (list.Remove(worldId))
                await _storage.SaveAsync(WorldsListKey, list);
        }

        public UniTask<IReadOnlyList<string>> ListIdsAsync() => ListIdsAsync(default);

        public async UniTask<IReadOnlyList<string>> ListIdsAsync(CancellationToken ct)
        {
            var list = await _storage.LoadAsync<List<string>>(WorldsListKey, ct);
            if (list == null && await _storage.ExistsAsync(WorldsListKey, ct))
                throw new InvalidDataException("Unreadable world catalogue");
            return list == null ? new List<string>() : new List<string>(list);
        }
    }
}
