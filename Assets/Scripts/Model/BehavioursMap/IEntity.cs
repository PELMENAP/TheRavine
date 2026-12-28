using System;

namespace TheRavine.EntityControl
{
    public interface IEntity : IDisposable
    {
        bool IsDisposed { get; }
        IReadOnlyValue<bool> IsActive { get; }
        event Action OnUpdate;
    }
}