using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using TheRavine.Base;
using TheRavine.EntityControl;
using Cysharp.Threading.Tasks;

namespace TheRavine.Extensions
{
    public class GestureRecognizer : MonoBehaviour
    {
        [Header("References")]
        public InputActionReference pointerPosition;
        public InputActionReference pointerContact;

        public InputActionReference gestureAreaEnable;
        public InputActionReference gestureRecognizeEnable;

        private UiLayer layer;
        private VisualElement backdrop, sidebar;
        private GesturePreview pad;
        private Label messageText;
        private TextField nameInput;
        private InputAction closeLibrary, dismiss, closePad;
        private ActionMapController actions;
        private IVisualElementScheduledItem capture;
        private bool editing, visible;
        private PlayerEntity typing;
        private string selected;
        [SerializeField, Min(64)] private int maxRecordedPoints = 8192;
        [SerializeField, Min(1)] private int captureIntervalMs = 16;
        public GestureLibraryView libraryView;

        [Header("Recognition")]
        [SerializeField, Range(0f, 1f)] private float minScore = 0.75f;
        [SerializeField, Min(0f)] private float minPointDistance = 3f;
        [SerializeField, Min(1f)] private float minGestureSize = 24f;

        private readonly GestureRepository repository = new();
        private readonly List<Point> points = new();
        private int strokeId = -1;
        private bool isInitialized;
        private bool isPhysicallyDown;
        private bool isStrokeActive;
        private Vector2 pointerPos;
        private Vector2 lastPoint;
        private bool strokeHasPoint;
        private Camera mainCamera;

        private void Start()
        {
            if (!GraphicsDeviceAvailability.HasDevice) return;
            actions = ServiceLocator.GetService<ActionMapController>();
            layer = new UiLayer("GestureEditor", 75, transform);
            backdrop = UiKit.Box(layer.Root, "window-backdrop");
            var window = UiKit.Window(backdrop, "gesture");
            var header = UiKit.Box(window, "ui-row");
            UiKit.TextKey(header, "gestures.title", "section-title");
            UiKit.Box(header, "ui-grow");
            UiKit.PressKey(header, "gestures.redraw", DestroyCurrentGesture);
            UiKit.PressKey(header, "gestures.recognize", () => RecognizeGesture(default));
            UiKit.PressKey(header, "window.close", Close);
            var body = UiKit.Box(window, "gesture-body");
            sidebar = UiKit.Box(body, "gesture-list");
            nameInput = UiKit.Input(sidebar, GestureRepository.MaxNameLength);
            nameInput.style.flexGrow = 0;
            UiKit.PressKey(sidebar, "gestures.save", AddGesture);
            UiKit.PressKey(sidebar, "gestures.rename", Rename);
            UiKit.PressKey(sidebar, "gestures.defaults", repository.RestoreDefaults);
            repository.Load();
            libraryView.Initialize(repository, sidebar);
            libraryView.Selected += SelectGesture;
            pad = UiKit.Add(body, new GesturePreview(), "gesture-pad");
            pad.Show(points, true);
            messageText = UiStyle.Reading(UiKit.Text(window, ""));
            capture = pad.schedule.Execute(HandleDrawingInput).Every(captureIntervalMs);
            capture.Pause();
            UiKit.Show(backdrop, false);
            dismiss = new InputAction("Close gestures", InputActionType.Button, "<Keyboard>/escape", "press(behavior=1)");
            dismiss.performed += _ => { if (UiFocus.ClaimEscape(this, Time.frameCount)) Close(); };
            gestureAreaEnable.action.performed += ToggleDrawArea;
            gestureRecognizeEnable.action.performed += TapAlt;
            // Editing disables Gameplay. Keep only the same tap binding available to close the library.
            closePad = gestureAreaEnable.action.Clone();
            closePad.performed += ToggleDrawArea;
            closeLibrary = gestureRecognizeEnable.action.Clone();
            closeLibrary.performed += TapAlt;
            ServiceLocator.Players.PlayerRegistered += BindCamera;
            ServiceLocator.Players.PlayerUnregistered += UnbindCamera;
            UiFocus.DismissRequested += Close;
            foreach (var player in ServiceLocator.Players.GetAllPlayers()) BindCamera(player);
        }

        private AEntity cameraOwner;

        private async void BindCamera(AEntity player)
        {
            if (!TheRavine.Base.WorldAuthority.TryGetLocalClientId(out var id) ||
                player.GetEntityComponent<MainComponent>()?.GetClientID() != id) return;
            cameraOwner = player;
            if (await UniTask.WaitUntil(() => cameraOwner != player || player.IsDisposed || player.HasComponent<CameraComponent>(),
                cancellationToken: destroyCancellationToken).SuppressCancellationThrow()) return;
            if (cameraOwner != player || player.IsDisposed) return;
            mainCamera = player.GetEntityComponent<CameraComponent>().GetCamera();
            isInitialized = mainCamera != null;
        }

        private void UnbindCamera(AEntity player)
        {
            if (cameraOwner != player) return;
            cameraOwner = null;
            mainCamera = null;
            isInitialized = false;
            Close();
        }

        private void OnDestroy()
        {
            if (layer == null) return;
            ServiceLocator.Players.PlayerRegistered -= BindCamera;
            ServiceLocator.Players.PlayerUnregistered -= UnbindCamera;
            UiFocus.DismissRequested -= Close;
            libraryView.Selected -= SelectGesture;
            libraryView.Release();
            gestureAreaEnable.action.performed -= ToggleDrawArea;
            gestureRecognizeEnable.action.performed -= TapAlt;
            closeLibrary.performed -= TapAlt;
            closeLibrary.Dispose();
            closePad.Dispose();
            dismiss.Dispose();
            UiFocus.Set(this, false);
            layer.Dispose();
        }

        private void TapAlt(InputAction.CallbackContext context)
        {
            if (visible && !editing) RecognizeGesture(context);
            else ChangeSettings();
        }

        public void ChangeSettings()
        {
            if (visible) Close();
            else Show(true);
        }

        private void ToggleDrawArea(InputAction.CallbackContext context)
        {
            if (visible) Close();
            else Show(false);
        }

        private void Show(bool settings)
        {
            if (!isInitialized || !actions.IsGameplayActive || WindowPanel.AnyOpen ||
                cameraOwner is not PlayerEntity player || player.IsDisposed || player.ControlMode != PlayerControlMode.Active) return;
            if (!UiFocus.Free) return;
            UiFocus.Set(this, true);
            visible = true;
            editing = settings;
            typing = PlayerUiInput.BeginTyping(actions);
            closeLibrary.Enable();
            if (!editing) closePad.Enable();
            dismiss.Enable();
            UiKit.Show(sidebar, editing);
            UiKit.Show(backdrop, true);
            if (editing) nameInput.Focus();
            UiKit.Set(messageText, Loc.Get("gestures.draw"));
            capture.Resume();
        }

        private void Close()
        {
            if (!visible) return;
            visible = false;
            UiFocus.Set(this, false);
            closeLibrary.Disable();
            closePad.Disable();
            dismiss.Disable();
            capture.Pause();
            DestroyCurrentGesture();
            UiKit.Show(backdrop, false);
            if (UiFocus.Free)
            {
                actions.SwitchToGameplay();
                PlayerUiInput.EndTyping(ref typing);
            }
            typing = null;
            editing = false;
        }

        private void Rename()
        {
            string next = nameInput.value.Trim();
            if (string.IsNullOrEmpty(selected) || repository.CountSamples(selected) == 0 || next.Length == 0 ||
                next.Length > GestureRepository.MaxNameLength || repository.CountSamples(next) != 0)
            {
                UiKit.Set(messageText, Loc.Get("gestures.choose"));
                return;
            }
            foreach (Gesture gesture in repository.Entries)
                if (gesture.Name == selected) gesture.Name = next;
            selected = next;
            repository.Save();
            libraryView.Refresh();
            UiKit.Set(messageText, Loc.Get("gestures.renamed"));
        }

        private void HandleDrawingInput()
        {
            if (!visible || !UiFocus.Owns(this)) { Close(); return; }
            var pointer = UnityEngine.InputSystem.Pointer.current;
            if (pointer == null) return;
            pointerPos = pointer.position.ReadValue();
            bool isPressed = pointer.press.isPressed;
            var position = RuntimePanelUtils.ScreenToPanel(pad.panel, new Vector2(pointerPos.x, Screen.height - pointerPos.y));
            bool insideArea = pad.worldBound.Contains(position);

            if (!isPressed)
            {
                isPhysicallyDown = false;
                isStrokeActive = false;
                return;
            }

            if (!insideArea)
            {
                isPhysicallyDown = true;
                return;
            }

            if (!isPhysicallyDown)
            {
                isPhysicallyDown = true;
                isStrokeActive = true;
                HandlePointerDown();
            }

            if (isStrokeActive)
                HandlePointerDrag();
        }

        private void HandlePointerDown()
        {
            ++strokeId;
            strokeHasPoint = false;

        }

        private void HandlePointerDrag()
        {
            if (strokeHasPoint && (pointerPos - lastPoint).sqrMagnitude < minPointDistance * minPointDistance) return;
            strokeHasPoint = true;
            lastPoint = pointerPos;

            if (points.Count >= maxRecordedPoints) return;
            points.Add(new Point(pointerPos.x, -pointerPos.y, strokeId));

            pad.MarkDirtyRepaint();
        }

        private void DestroyCurrentGesture()
        {
            points.Clear();
            isStrokeActive = isPhysicallyDown = false;
            strokeId = -1;
            pad.MarkDirtyRepaint();
        }

        private void RecognizeGesture(InputAction.CallbackContext callbackContext)
        {
            if (!visible) return;
            if (points.Count == 0)
            {
                UiKit.Set(messageText, Loc.Get("gestures.draw_first"));
                return;
            }

            if (!IsLargeEnough())
            {
                UiKit.Set(messageText, Loc.Get("gestures.small"));
                DestroyCurrentGesture();
                return;
            }

            Gesture candidate = new(points.ToArray(), "");
            Result gestureResult = PointCloudRecognizerPlus.Classify(candidate, repository.Entries);
            if (string.IsNullOrEmpty(gestureResult.GestureClass) || gestureResult.Score < minScore)
            {
                UiKit.Set(messageText, repository.Entries.Count == 0
                    ? Loc.Get("gestures.empty")
                    : Loc.Format("gestures.nearest", gestureResult.GestureClass, gestureResult.Score));
                DestroyCurrentGesture();
                return;
            }

            string gestureName = gestureResult.GestureClass;

            UiKit.Set(messageText, gestureName.StartsWith("~", StringComparison.Ordinal)
                ? Loc.Format("gestures.command", gestureName, gestureResult.Score)
                : $"{gestureName} {gestureResult.Score:F2}");

            Close();
            GestureCommandBus.Dispatch(gestureName);
        }

        private bool IsLargeEnough()
        {
            Vector2 min = new(points[0].X, points[0].Y), max = min;
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 p = new(points[i].X, points[i].Y);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Mathf.Max(max.x - min.x, max.y - min.y) >= minGestureSize;
        }

        private void SelectGesture(string gestureName)
        {
            selected = gestureName;
            nameInput.value = gestureName;
            UiKit.Set(messageText, Loc.Get("gestures.another"));
        }

        private void AddGesture()
        {
            string gestureName = nameInput.value.Trim();

            if (points.Count == 0 || string.IsNullOrEmpty(gestureName))
            {
                UiKit.Set(messageText, Loc.Get("gestures.name"));
                return;
            }

            if (repository.CountSamples(gestureName) >= GestureRepository.MaxSamples)
            {
                UiKit.Set(messageText, Loc.Format("gestures.full", GestureRepository.MaxSamples));
                return;
            }

            if (!IsLargeEnough() || !repository.Add(points.ToArray(), gestureName))
            {
                UiKit.Set(messageText, Loc.Format("gestures.failed", GestureRepository.MaxNameLength));
                return;
            }

            // The name stays, so the next drawing becomes the next sample.
            DestroyCurrentGesture();
            UiKit.Set(messageText, Loc.Format("gestures.added", gestureName, repository.CountSamples(gestureName), GestureRepository.MaxSamples));
        }
    }
}
