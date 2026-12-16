using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SceneLoader
{
    private const float FadeTimeoutSeconds = 4f;
#if UNITY_EDITOR
    private const string TestScenePath = "Assets/Scenes/TestScene/FreeScene.unity";
#endif
    private static UniTaskCompletionSource transition;
    public static bool IsLoading => transition != null;
    public static UniTask WhenIdle => transition == null ? UniTask.CompletedTask : transition.Task;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => transition = null;

    // True when the scene was loaded. A transition that is already running, or one withdrawn through cancelled while the screen
    // was fading, loads nothing; a withdrawn one fades back so the scene it left is visible again. Once the load has started it
    // cannot be taken back.
    public static async UniTask<bool> LoadScene(int index, Func<UniTask> beforeLoad = null, Func<bool> cancelled = null, bool test = false)
    {
        if (IsLoading) return false;
        bool available = index >= 0 && index < SceneManager.sceneCountInBuildSettings;
#if UNITY_EDITOR
        if (!available && test && index >= 0)
            available = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.SceneAsset>(TestScenePath) != null;
#endif
        if (!available)
        {
            Debug.LogWarning($"Scene {index} is unavailable");
            return false;
        }

        var done = transition = new UniTaskCompletionSource();
        try
        {
            if (TheRavine.Base.GraphicsDeviceAvailability.HasDevice) await FadeInAsync();
            if (cancelled?.Invoke() == true)
            {
                if (TheRavine.Base.GraphicsDeviceAvailability.HasDevice) FaderOnTransit.Instance.FadeOut(null);
                return false;
            }

            try { if (beforeLoad != null) await beforeLoad(); }
            catch (Exception ex) { Debug.LogError($"SceneLoader: beforeLoad failed: {ex}"); }

            AsyncOperation operation = BeginLoad(index, test);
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
        }
    }

    private static AsyncOperation BeginLoad(int index, bool test)
    {
#if UNITY_EDITOR
        if (test && index >= SceneManager.sceneCountInBuildSettings)
            return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                TestScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#endif
        return SceneManager.LoadSceneAsync(index);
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
