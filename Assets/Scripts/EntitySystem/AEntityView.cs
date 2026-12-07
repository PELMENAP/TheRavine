using System;
using UnityEngine;
using R3;

namespace TheRavine.EntityControl
{
    public abstract class AEntityView : MonoBehaviour
    {
        private DisposableBag bindings;

        protected AEntityViewModel ViewModel { get; private set; }

        public void Initialize(AEntityViewModel viewModel)
        {
            bindings.Clear();
            ViewModel = viewModel;
            SetupBindings();
        }

        protected void Bind(IDisposable subscription) => bindings.Add(subscription);

        protected virtual void OnDestroy() => bindings.Dispose();

        protected abstract void SetupBindings();
    }
}