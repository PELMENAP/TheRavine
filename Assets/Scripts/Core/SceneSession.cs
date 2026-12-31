using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    public sealed class SceneSession
    {
        private readonly CancellationTokenSource lifetime = new();
        private readonly List<ISetAble> started = new();
        private readonly UniTaskCompletionSource initialized = new();
        private readonly UniTaskCompletionSource stopped = new();
        private bool initializing, stopping;

        public async UniTask<bool> InitializeAsync(object[] core, object[] world, object[] gameplay, Action<string> progress = null)
        {
            if (initializing || stopping) return false;
            initializing = true;
            try
            {
                await StartStageAsync("Core", core);
                progress?.Invoke("Основные системы запущены");
                await StartStageAsync("World", world);
                progress?.Invoke("Мир загружен");
                await StartStageAsync("Gameplay", gameplay);
                lifetime.Token.ThrowIfCancellationRequested();
                return true;
            }
            catch
            {
                // A concurrent shutdown may already be awaiting this stage.
                initialized.TrySetResult();
                await ShutdownAsync();
                throw;
            }
            finally
            {
                initialized.TrySetResult();
            }
        }

        // Unity serializes these lists as MonoBehaviour arrays.
        // Record a service even when its start failed partway, so teardown reaches it.
        private async UniTask StartStageAsync(string stage, object[] services)
        {
            var token = lifetime.Token;
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < services.Length; i++)
            {
                var item = services[i];
                if (item is not ISetAble service || item is UnityEngine.Object obj && obj == null)
                    throw new InvalidOperationException($"{stage}[{i}] is missing or does not implement ISetAble");
                if (started.Contains(service)) continue;
                started.Add(service);
                try
                {
                    await service.SetUpAsync(token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    throw new InvalidOperationException($"{stage}[{i}] {service.GetType().Name} failed", ex);
                }
                token.ThrowIfCancellationRequested();
            }
        }

        public void Cancel()
        {
            if (lifetime.IsCancellationRequested) return;
            try { lifetime.Cancel(); }
            catch (Exception ex) { Debug.LogException(ex); }
        }

        public async UniTask ShutdownAsync()
        {
            if (stopping)
            {
                await stopped.Task;
                return;
            }
            stopping = true;
            try
            {
                Cancel();
                if (initializing) await initialized.Task;
                foreach (var service in started)
                {
                    try { service.BreakUp(); }
                    catch (Exception ex) { Debug.LogError($"Shutdown {service.GetType().Name} failed: {ex}"); }
                }
                started.Clear();
                lifetime.Dispose();
            }
            finally
            {
                stopped.TrySetResult();
            }
        }
    }
}
