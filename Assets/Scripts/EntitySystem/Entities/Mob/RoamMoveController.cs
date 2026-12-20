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
        private bool side = true, isActive = false;
        private Vector2[] bezierPoints;
        private int currentPointIndex;
        private AEntity entity;
        private MovementComponent movementComponent;

        public void SetZeroValues()
        {
        }
        public void EnableComponents()
        {
            isActive = true;
            view.SetActive(true);
            pointTarget.gameObject.SetActive(true);
            pointRandom.gameObject.SetActive(true);
        }
        public void DisableComponents()
        {
            isActive = false;
            view.SetActive(false);
            pointTarget.gameObject.SetActive(false);
            pointRandom.gameObject.SetActive(false);
        }

        public Transform GetModelTransform() => entityTransform;

        public void Delete() { }

        public void Dispose()
        {
            throw new System.NotImplementedException();
        }
    }
}