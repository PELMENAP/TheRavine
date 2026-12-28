using Unity.Netcode;

namespace TheRavine.EntityControl
{
    public abstract class AEntityViewModel : NetworkBehaviour
    {
        public IEntity Entity { get; private set; }


        public void Initialize(IEntity entity)
        {
            Unbind();
            Entity = entity;
            SetupSubscriptions();
        }

        protected virtual void SetupSubscriptions()
        {
            Entity.IsActive.Changed += ActiveChanged;
            ActiveChanged(Entity.IsActive.CurrentValue);
            Entity.OnUpdate += OnViewUpdate;
        }

        private void ActiveChanged(bool active)
        {
            if (active) OnViewEnable();
            else OnViewDisable();
        }

        protected void Unbind()
        {
            if (Entity == null) return;
            Entity.IsActive.Changed -= ActiveChanged;
            Entity.OnUpdate -= OnViewUpdate;
        }

        public override void OnNetworkDespawn()
        {
            Unbind();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            Unbind();
            base.OnDestroy();
        }
        protected abstract void OnViewUpdate();
        protected abstract void OnViewDisable();
        protected abstract void OnViewEnable();
    }
}