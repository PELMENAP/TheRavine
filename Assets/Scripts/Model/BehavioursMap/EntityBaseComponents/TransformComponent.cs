using UnityEngine;
public sealed class TransformComponent : IComponent
{
    private readonly Transform _modelTransform, _entityTransform;

    public TransformComponent(Transform entityTransform, Transform modelTransform)
    {
        _modelTransform = modelTransform;
        _entityTransform = entityTransform;
    }

    public Vector3 GetEntityPosition() => _entityTransform.position;
    public Transform GetEntityTransform() => _entityTransform;
    public Transform GetModelTransform() => _modelTransform;

    public void Dispose()
    {
    }
}