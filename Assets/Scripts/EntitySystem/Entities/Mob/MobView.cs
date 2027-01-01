using UnityEngine;
using Unity.Netcode;

namespace TheRavine.EntityControl
{
    public class MobView : NetworkBehaviour
    {
        private AEntity mobEntity;
        [SerializeField] private Vector2 direction;
        private RoamMoveController moveController;
        [SerializeField] private Animator animator;

        private void Awake()
        {
            moveController = GetComponentInChildren<RoamMoveController>(true);
        }

        internal void Bind(MobEntity mob)
        {
            if (mob == null || mob.IsDisposed) return;
            mobEntity = mob;
            if (!mobEntity.HasComponent<TransformComponent>())
                mobEntity.AddComponentToEntity(new TransformComponent(transform,
                    moveController != null ? moveController.GetModelTransform() : transform));
        }
        
        public void EnableView()
        {
            if (moveController != null) moveController.EnableComponents();
        }
        public void DisableView()
        {
            if (moveController != null) moveController.DisableComponents();
        }
    }
}