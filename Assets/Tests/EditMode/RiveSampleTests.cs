using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;

[Category("Core")]
public class RiveSampleTests
{
    private sealed class MemoryStorage : IAsyncPersistentStorage
    {
        private readonly Dictionary<string, object> _data = new();

        public UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default)
        {
            _data[key] = data;
            return UniTask.CompletedTask;
        }

        public UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default) =>
            UniTask.FromResult(_data.TryGetValue(key, out object value) ? (T)value : default);

        public UniTask<bool> ExistsAsync(string key, CancellationToken ct = default) => UniTask.FromResult(_data.ContainsKey(key));

        public UniTask DeleteAsync(string key, CancellationToken ct = default)
        {
            _data.Remove(key);
            return UniTask.CompletedTask;
        }
    }

    private sealed class MemoryFiles : IFileManager<string, string>
    {
        public readonly Dictionary<string, string> Texts = new();

        public UniTask SaveAsync(string id, string text)
        {
            Texts[id] = text;
            return UniTask.CompletedTask;
        }

        public UniTask<string> LoadAsync(string id) => UniTask.FromResult(Texts.TryGetValue(id, out string text) ? text : null);

        public UniTask<bool> ExistsAsync(string id) => UniTask.FromResult(Texts.ContainsKey(id));

        public UniTask DeleteAsync(string id)
        {
            Texts.Remove(id);
            return UniTask.CompletedTask;
        }

        public UniTask<IReadOnlyList<string>> ListIdsAsync() => UniTask.FromResult<IReadOnlyList<string>>(new List<string>(Texts.Keys));
    }

    private static void Install(Dictionary<string, string> samples, MemoryFiles files, MemoryStorage storage) =>
        RiveSamples.InstallAsync(samples, files, storage).GetAwaiter().GetResult();

    [Test]
    public void EverySampleParsesAndSaysWhatItDoes()
    {
        using var runtime = new RiveRuntime(_ => UniTask.FromResult(true), new RavineLogger(null));
        var samples = RiveSamples.LoadAll(true);
        Assert.Greater(samples.Count, RiveSamples.LoadAll(false).Count);
        Assert.Greater(RiveSamples.LoadAll(false).Count, 0);
        foreach (var sample in samples)
        {
            Assert.IsNull(runtime.LoadFile(sample.Key, sample.Value), sample.Key);
            StringAssert.StartsWith("& ", sample.Value, sample.Key);
            Assert.IsNotEmpty(RiveSamples.Describe(sample.Value), sample.Key);
        }
    }

    [Test]
    public void EditedAndDeletedSamplesStayThatWay()
    {
        var files = new MemoryFiles();
        var storage = new MemoryStorage();
        var samples = new Dictionary<string, string> { ["watch"] = "& a", ["way"] = "& b" };
        Install(samples, files, storage);
        Assert.AreEqual("& a", files.Texts["watch"]);

        files.Texts["watch"] = "& mine";
        files.Texts.Remove("way");
        samples["mark"] = "& new in an update";
        Install(samples, files, storage);

        Assert.AreEqual("& mine", files.Texts["watch"]);
        Assert.IsFalse(files.Texts.ContainsKey("way"));
        Assert.AreEqual("& new in an update", files.Texts["mark"]);
    }

    [Test]
    public void ScriptOfThePlayerWithTheSameNameWins()
    {
        var files = new MemoryFiles();
        files.Texts["watch"] = "& mine";
        Install(new Dictionary<string, string> { ["watch"] = "& a" }, files, new MemoryStorage());
        Assert.AreEqual("& mine", files.Texts["watch"]);
    }
}
