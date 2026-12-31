using UnityEngine;

public sealed class MimicLegDriver : MonoBehaviour
{
    private void LateUpdate() => MimicLegSystem.Run();
    private void OnApplicationQuit() => MimicLegSystem.OnDriverClosed(this);
    private void OnDestroy() => MimicLegSystem.OnDriverClosed(this);
}
