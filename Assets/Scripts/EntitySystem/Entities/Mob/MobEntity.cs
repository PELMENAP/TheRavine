using UnityEngine;
using System;

namespace TheRavine.EntityControl
{
    public class MobEntity : AEntity
    {
        [SerializeField] private Vector2 direction;
        private readonly RoamMoveController moveController;
        [SerializeField] private Animator animator;
        public MobEntity(EntityInfo entityInfo, RavineLogger logger)
        {
            base.AddComponentToEntity(new MainComponent(entityInfo.name, entityInfo.Prefab, 0));
        }
        public override void SetUp()
        {
            // The constructor owns MainComponent. MobController owns movement registration.
        }
        public override void Init()
        {
            base.Activate();
        }
        public override void UpdateEntityCycle()
        {
        }
    }
}
