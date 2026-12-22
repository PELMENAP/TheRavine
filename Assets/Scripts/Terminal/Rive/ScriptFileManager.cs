using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using System;
using UnityEngine;

namespace TheRavine.Base
{

    public class ScriptFileManager : IFileManager<string, string>
    {
        private readonly IAsyncPersistentStorage _storage;
        private const string FilesListKey = "script_files_list";
        private const string FileKeyPrefix = "script_file_";
        private const string HandlersKey = "script_event_handlers";

        public ScriptFileManager(IAsyncPersistentStorage storage)
        {
            _storage = storage;
        }

        public async UniTask SaveAsync(string fileName, string content)
        {
            string contentKey = FileKeyPrefix + fileName;
            await _storage.SaveAsync(contentKey, content);

            var list = await ListIdsAsync() as List<string>;
            if (!list.Contains(fileName))
            {
                list.Add(fileName);
                await _storage.SaveAsync(FilesListKey, list);
            }
        }

        public async UniTask<string> LoadAsync(string fileName)
        {
            string contentKey = FileKeyPrefix + fileName;
            return await _storage.LoadAsync<string>(contentKey);
        }

        public async UniTask<bool> ExistsAsync(string fileName)
        {
            string contentKey = FileKeyPrefix + fileName;
            return await _storage.ExistsAsync(contentKey);
        }

        public async UniTask DeleteAsync(string fileName)
        {
            string contentKey = FileKeyPrefix + fileName;
            await _storage.DeleteAsync(contentKey);

            var list = await ListIdsAsync() as List<string>;
            if (list.Remove(fileName))
                await _storage.SaveAsync(FilesListKey, list);
        }

        public async UniTask<IReadOnlyList<string>> ListIdsAsync()
        {
            var list = await _storage.LoadAsync<List<string>>(FilesListKey);
            return list ?? new List<string>();
        }

        public UniTask InstallSamplesAsync() => RiveSamples.InstallAsync(RiveSamples.LoadAll(Debug.isDebugBuild), this, _storage);

        // One line per handler: event, script, arguments.
        public async UniTask SaveHandlersAsync(IReadOnlyList<RiveHandler> handlers)
        {
            var lines = new List<string>(handlers.Count);
            foreach (var handler in handlers)
                lines.Add($"{handler.EventName} {handler.FileName} {string.Join(" ", handler.Args)}".TrimEnd());
            await _storage.SaveAsync(HandlersKey, lines);
        }

        public async UniTask LoadHandlersAsync(RiveRuntime runtime)
        {
            var lines = await _storage.LoadAsync<List<string>>(HandlersKey);
            if (lines == null) return;

            for (int i = 0; i < lines.Count && i < RiveRuntime.MaxHandlers; i++)
            {
                var parts = (lines[i] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;

                var args = new int[parts.Length - 2];
                bool valid = true;
                for (int a = 0; a < args.Length; a++) valid &= int.TryParse(parts[a + 2], out args[a]);
                if (valid) runtime.AddHandler(parts[0], parts[1], args);
            }
        }
    }
}