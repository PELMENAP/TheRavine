using TheRavine.Events;
public sealed class EventBusComponent : IComponent
{
    public EventBus EventBus { get; set; } = new EventBus();
    public void Dispose()
    {
        EventBus.Clear();
    }
}
