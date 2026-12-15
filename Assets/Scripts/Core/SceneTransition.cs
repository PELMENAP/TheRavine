using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public class SceneLoader
{
    private const float FadeTimeoutSeconds = 4f;
    private bool _isLoading = false;

    // True when the scene was loaded. A transition that is already running, or one withdrawn through cancelled while the screen
    // was fading, loads nothing; a withdrawn one fades back so the scene it left is visible again. Once the load has started it
    // cannot be taken back.
    public async UniTask<bool> LoadScene(int numberSceneToTranslate, Func<UniTask> beforeLoad = null, Func<bool> cancelled = null)
    {
        if (_isLoading) return false;

        _isLoading = true;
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

            var operation = SceneManager.LoadSceneAsync(numberSceneToTranslate);
            while (!operation.isDone) await UniTask.Yield();
            return true;
        }
        finally
        {
            _isLoading = false;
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
