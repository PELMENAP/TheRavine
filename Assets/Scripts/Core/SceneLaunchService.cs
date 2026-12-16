using System;
using Cysharp.Threading.Tasks;
using TheRavine.Base;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public sealed class SceneLaunchService
{
    private readonly Func<int, bool, UniTask<bool>> launch;
    private readonly Camera faderCamera;
    private readonly int gameSceneIndex;
    private readonly int testSceneIndex;
    private readonly UniversalAdditionalCameraData cameraData;

    public bool CanLaunch => !SceneLoader.IsLoading && !LaunchGate.Busy;

    public SceneLaunchService(int gameIndex, int testIndex, Func<int, bool, UniTask<bool>> launch,
        UniversalAdditionalCameraData cameraData, Camera faderCamera)
    {
        this.launch = launch;
        this.cameraData = cameraData;
        gameSceneIndex = gameIndex;
        testSceneIndex = testIndex;
        this.faderCamera = faderCamera;
    }

    public UniTask<bool> LaunchGame() => LaunchScene(gameSceneIndex, false);
    public UniTask<bool> LaunchTest() => LaunchScene(testSceneIndex, true);

    private UniTask<bool> LaunchScene(int index, bool test)
    {
        if (!CanLaunch) return UniTask.FromResult(false);
        if (faderCamera != null && cameraData != null && !cameraData.cameraStack.Contains(faderCamera))
            cameraData.cameraStack.Add(faderCamera);
        return launch(index, test);
    }
}
