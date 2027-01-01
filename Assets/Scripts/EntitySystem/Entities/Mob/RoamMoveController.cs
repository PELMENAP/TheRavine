using UnityEngine;
using Cysharp.Threading.Tasks;

using TheRavine.Extensions;
using TheRavine.Base;
using Unity.Mathematics;

namespace TheRavine.EntityControl
{
    public class RoamMoveController : MonoBehaviour
    {
        private Transform entityTransform;
        [SerializeField] private Transform pointTarget, pointRandom;
        [SerializeField] private GameObject view;
        [SerializeField] private int movementSpeed, accuracy, maxTargetDistance;
        [SerializeField] private int stepMaxDistance, stepSpread, angleDivide;
        [SerializeField] private int bezierDetail, bezierFactor;
        [SerializeField] private int movementDelay, movementDelaySpread, defaultDelay, colliderDistance;
        private Vector2 target;
        private Vector2[] bezierPoints;
        private int currentPointIndex;
        private AEntity entity;
        private MovementComponent movementComponent;

        public void SetZeroValues()
        {
        }
        public void EnableComponents()
        {
            if (view != null) view.SetActive(true);
            if (pointTarget != null) pointTarget.gameObject.SetActive(true);
            if (pointRandom != null) pointRandom.gameObject.SetActive(true);
        }
        public void DisableComponents()
        {
            if (view != null) view.SetActive(false);
            if (pointTarget != null) pointTarget.gameObject.SetActive(false);
            if (pointRandom != null) pointRandom.gameObject.SetActive(false);
        }

        public Transform GetModelTransform() => view != null ? view.transform : transform;

        public void Delete() { }

        public void Dispose()
        {
            DisableComponents();
        }
    }
}