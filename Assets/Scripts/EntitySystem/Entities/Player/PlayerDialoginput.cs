using UnityEngine;
using UnityEngine.UIElements;
using TheRavine.Base;

namespace TheRavine.EntityControl
{
    public class PlayerDialogInput : MonoBehaviour, IDialogListener
    {
        private UiLayer layer;
        private TextField playerText;
        private Label heardLabel;
        private VisualElement entry;
        private ActionMapController actions;
        private PlayerEntity typing;
        private IVisualElementScheduledItem hide;
        [SerializeField, Min(1)] private int speechDisplayMs = 3000;
        [SerializeField] private SpeechLexicon lexicon;
        [SerializeField] private PlayerController controller;

        private void OnEnable()
        {
            if (!GraphicsDeviceAvailability.HasDevice) return;
            DialogSystem.Instance.AddDialogListener(this);
            layer = new UiLayer("Overlay", 48);
            heardLabel = UiStyle.Reading(UiKit.Text(layer.Root, "", "speech-heard"));
            UiKit.Show(heardLabel, false);
            entry = UiKit.Box(layer.Root, "speech");
            entry.AddToClassList("ui-row");
            playerText = UiKit.Input(entry, 128);
            UiKit.PressKey(entry, "hints.say", OnDialogSend);
            UiKit.PressKey(entry, "window.close", Close);
            entry.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return) OnDialogSend();
                else if (e.keyCode == KeyCode.Escape) Close();
                else return;
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            UiKit.Show(entry, false);
        }

        private void Close()
        {
            UiKit.Show(entry, false);
            actions?.SwitchToGameplay();
            PlayerUiInput.EndTyping(ref typing);
            actions = null;
        }

        private void OnDisable()
        {
            if (layer == null) return;
            DialogSystem.Instance.RemoveDialogListener(this);
            Close();
            layer.Dispose();
            layer = null;
        }

        public Vector3 GetCurrentPosition(){
            return transform.position;
        }

        public void OnSpeechGet(Vector3 position, string label)
        {
            if (layer == null) return;
            UiKit.Set(heardLabel, label, 128);
            UiKit.Show(heardLabel, true);
            hide?.Pause();
            hide = heardLabel.schedule.Execute(() => UiKit.Show(heardLabel, false)).StartingIn(speechDisplayMs);
        }

        public void OnDialogSend()
        {
            var lex = lexicon != null ? lexicon : SpeechLexicon.Default;
            int len = lex.Encode(playerText.value, out ushort tokens);
            if (len > 0 && ResolveController() is PlayerController owner) owner.RequestSpeak(tokens, (byte)len);
            Close();
        }

        private PlayerController ResolveController()
        {
            if (controller != null && controller.IsOwner) return controller;
            controller = GetComponentInParent<PlayerController>();
            if (controller != null && controller.IsOwner) return controller;

            foreach (var candidate in FindObjectsByType<PlayerController>())
                if (candidate.IsOwner) return controller = candidate;
            return null;
        }

        public void OnDialogGetRequire()
        {
            if (layer == null || !ServiceLocator.Services.TryGet(out ActionMapController input) || !input.IsGameplayActive) return;
            actions = input;
            typing = PlayerUiInput.BeginTyping(actions);
            UiKit.Show(entry, true);
            playerText.value = "";
            playerText.Focus();
        }
    }
}
