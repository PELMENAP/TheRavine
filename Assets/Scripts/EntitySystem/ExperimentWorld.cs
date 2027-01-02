#if UNITY_EDITOR
using System;
using Cysharp.Threading.Tasks;
using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEngine;

namespace TheRavine.EntityControl
{
    // Attached in memory by HeadlessSimulation. All Awake calls (including rule binding)
    // finish before Start. EntityManager remains the sole owner of the simulation clock.
    [DefaultExecutionOrder(-100)]
    public sealed class ExperimentWorld : MonoBehaviour
    {
        public ObjectSystem objects;
        public MapGenerator map;
        public DayCycle day;
        public string directory;

        private readonly SceneSession session = new();
        private EntityManager manager;

        private void Awake()
        {
            if (!Application.isBatchMode) return;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
        }

        private void Start() => StartWorldAsync().Forget();

        private async UniTask StartWorldAsync()
        {
            manager = GetComponent<EntityManager>();
            if (!Application.isBatchMode || GraphicsDeviceAvailability.HasDevice ||
                WorldAuthority.Role != WorldRole.Offline || !manager.isActiveAndEnabled || !SimulationRules.IsBound)
                throw new InvalidOperationException("Expected an offline experiment with bound rules");

            objects.SkipViewPools = true;
            if (day != null)
            {
                ServiceLocator.Register(day);
                day.AdvanceExperiment(0f);
            }
            if (await session.InitializeAsync(new object[] { objects }, new object[] { map }, Array.Empty<object>()))
                EntitySystem.BindFoodIndex(map, objects);
        }

        private void Update()
        {
            if (day != null) day.AdvanceExperiment(SimulationClock.DeltaTime);
        }

        private void OnDisable() => StopWorldAsync().Forget();

        private async UniTask StopWorldAsync()
        {
            if (manager == null) return;
            try
            {
                manager.enabled = false;
                await manager.StopStartupAsync();
                manager.CompletePending();
            }
            finally
            {
                await session.ShutdownAsync();
                manager.ReleaseServices();
                ServiceLocator.ClearSession();
                WorldDayPhase.Clear();
            }
        }
    }
}
#endif
