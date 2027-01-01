using System;
using UnityEngine;

namespace TheRavine.EntityControl
{
    public abstract class AEntityView : MonoBehaviour
    {

        protected AEntityViewModel ViewModel { get; private set; }

        public void Initialize(AEntityViewModel viewModel)
        {
            Unbind();
            ViewModel = viewModel;
            SetupBindings();
        }

        protected virtual void Unbind() { }

        protected virtual void OnDestroy() => Unbind();

        protected abstract void SetupBindings();
    }
}