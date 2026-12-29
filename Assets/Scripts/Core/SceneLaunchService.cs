using System;
using Cysharp.Threading.Tasks;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class SceneLaunchService
{
    private readonly Func<int, UniTask<bool>> launch;
    private readonly Camera faderCamera;
    private readonly int gameSceneIndex;
    private readonly UniversalAdditionalCameraData cameraData;

    public bool CanLaunch => !SceneLoader.IsLoading && !LaunchGate.Busy;

    public SceneLaunchService(int gameIndex, Func<int, UniTask<bool>> launch,
        UniversalAdditionalCameraData cameraData, Camera faderCamera)
    {
        this.launch = launch;
        this.cameraData = cameraData;
        gameSceneIndex = gameIndex;
        this.faderCamera = faderCamera;
    }

    public UniTask<bool> LaunchGame()
    {
        if (!CanLaunch) return UniTask.FromResult(false);
        if (faderCamera != null && cameraData != null && !cameraData.cameraStack.Contains(faderCamera))
            cameraData.cameraStack.Add(faderCamera);
        return launch(gameSceneIndex);
    }
}
