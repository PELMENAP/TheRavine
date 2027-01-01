using Cysharp.Threading.Tasks;
using System.Threading;


namespace TheRavine.Base
{
    // PlayerPrefs roots are explicitly listed by SaveCodec: settings, world configuration,
    // world state, inventory slot, string and List<string>. Unsupported roots are errors.
    public interface IAsyncPersistentStorage
    {
        UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default);
        UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default);
        UniTask<bool> ExistsAsync(string key, CancellationToken ct = default);
        UniTask DeleteAsync(string key, CancellationToken ct = default);
    }
}