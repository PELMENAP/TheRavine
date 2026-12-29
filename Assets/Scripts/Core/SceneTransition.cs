using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SceneLoader
{
    private const float FadeTimeoutSeconds = 4f;
    private static UniTaskCompletionSource transition;
    public static bool IsLoading => transition != null;
    public static UniTask WhenIdle => transition == null ? UniTask.CompletedTask : transition.Task;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => transition = null;

    public static async UniTask<bool> LoadScene(int index, Func<UniTask> beforeLoad = null, Func<bool> cancelled = null)
    {
        if (IsLoading) return false;
        bool available = index >= 0 && index < SceneManager.sceneCountInBuildSettings;
        if (!available)
        {
            Debug.LogWarning($"Scene {index} is unavailable");
            return false;
        }

        var done = transition = new UniTaskCompletionSource();
        try
        {
            UiFocus.Set(done, true);
            if (TheRavine.Base.GraphicsDeviceAvailability.HasDevice) await FadeInAsync();
            if (cancelled?.Invoke() == true)
            {
                if (TheRavine.Base.GraphicsDeviceAvailability.HasDevice) FaderOnTransit.Instance.FadeOut(null);
                return false;
            }

            try { if (beforeLoad != null) await beforeLoad(); }
            catch (Exception ex) { Debug.LogError($"SceneLoader: beforeLoad failed: {ex}"); }

            AsyncOperation operation = SceneManager.LoadSceneAsync(index);
            if (operation == null) throw new InvalidOperationException($"Scene {index} could not be loaded");
            await Awaitable.FromAsyncOperation(operation);
            return true;
        }
        catch
        {
            if (TheRavine.Base.GraphicsDeviceAvailability.HasDevice) FaderOnTransit.Instance.FadeOut(null);
            throw;
        }
        finally
        {
            if (ReferenceEquals(transition, done)) transition = null;
            done.TrySetResult();
            UiFocus.Set(done, false);
        }
    }

    private static async UniTask FadeInAsync()
    {
        bool faded = false;
        float deadline = Time.unscaledTime + FadeTimeoutSeconds;
        try
        {
            FaderOnTransit.Instance.FadeIn(() => faded = true);
            await UniTask.WaitUntil(() => faded || Time.unscaledTime >= deadline);
        }
        catch (Exception ex)
        {
            Debug.LogError($"SceneLoader: fade failed: {ex}");
        }
    }
}
