using UnityEngine;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public class RiveInputUI : MonoBehaviour
    {
        private TextField inputField;
        private RiveRuntime runtime;
        private RavineLogger logger;

        public void Build(VisualElement row)
        {
            inputField = UiKit.Input(row, 12);
            inputField.AddToClassList("terminal-number");
            inputField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                e.StopImmediatePropagation();
                Submit();
            }, TrickleDown.TrickleDown);
            UiKit.Press(row, "get", Submit);
        }

        public void Initialize(RiveRuntime runtime, RavineLogger logger)
        {
            this.runtime = runtime;
            this.logger = logger;
        }

        private void Submit()
        {
            if (!int.TryParse(inputField.value, out int value))
            {
                logger.LogWarning("Введите целое число");
                return;
            }
            runtime.PushInput(value);
            inputField.value = "";
            AlwaysFocusedInput.Focus(inputField);
        }
    }
}
