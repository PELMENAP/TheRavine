using UnityEngine;

public interface IEntityMotor
{
    Vector3 Position();
    void BindSlot(int slot);
    void BeginMove(Vector3 target, float speed, float energyCostPerSec, double deadline);
    void BeginMove(Vector3 target, Vector3 control, float speed, float energyCostPerSec, double deadline);
    bool IsMoving { get; }
    MoveResult LastMove { get; }
    float DrainEnergy();
    void Stop();
    void ApplyKnockback(Unity.Mathematics.float2 direction, float speed, float seconds) { }
}

public interface IEntityDeathHandler
{
    void OnDeath();
}
