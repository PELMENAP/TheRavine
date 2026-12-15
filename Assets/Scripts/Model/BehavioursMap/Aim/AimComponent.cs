namespace TheRavine.EntityControl
{
    public sealed class AimComponent : IComponent
    {
        public int CrosshairDistance { get; }
        public int MaxCrosshairDistance { get; }
        public int PickDistance { get; }

        public AimComponent(EntityAimInfo info)
        {
            CrosshairDistance = info.CrosshairDistance;
            MaxCrosshairDistance = info.MaxCrosshairDistance;
            PickDistance = info.PickDistance;
        }

        public void Dispose()
        {

        }
    }
}