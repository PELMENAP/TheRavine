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
    public async UniTask<bool> LoadScene(int numberSceneToTranslate, Action beforeLoad = null, Func<bool> cancelled = null)
    {
        if (_isLoading) return false;

        _isLoading = true;
        bool waitFading = true;

        float fadeDeadline = Time.unscaledTime + FadeTimeoutSeconds;
        try
        {
            FaderOnTransit.Instance.FadeIn(() => waitFading = false);
        }
        catch (Exception ex)
        {
            waitFading = false;
            Debug.LogError($"SceneLoader: fade failed: {ex}");
        }

        await UniTask.WaitUntil(() => waitFading == false || Time.unscaledTime >= fadeDeadline);

        if (cancelled != null && cancelled())
        {
            _isLoading = false;
            try { FaderOnTransit.Instance.FadeOut(null); }
            catch (Exception ex) { Debug.LogError($"SceneLoader: fade back failed: {ex}"); }
            return false;
        }

        try
        {
            beforeLoad?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.LogError($"SceneLoader: beforeLoad failed: {ex}");
        }

        var loadScene = SceneManager.LoadSceneAsync(numberSceneToTranslate);
        loadScene.allowSceneActivation = false; 

        while (!loadScene.isDone)
        {
            if (loadScene.progress >= 0.9f)
            {
                loadScene.allowSceneActivation = true;
            }

            await UniTask.Yield();
        }

        _isLoading = false;
        return true;
    }
}