using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;
using TheRavine.EntityControl;
using Cysharp.Threading.Tasks;

namespace TheRavine.Extensions
{
    public class GestureRecognizer : MonoBehaviour
    {
        [Header("References")]
        public Transform gestureOnScreenPrefab;
        public InputActionReference pointerPosition;
        public InputActionReference pointerContact;

        public InputActionReference gestureAreaEnable;
        public InputActionReference gestureRecognizeEnable;

        public RectTransform drawAreaRect;
        public GameObject gestureSettings;
        public TextMeshProUGUI messageText;
        public TMP_InputField newGestureNameInput;
        public Button enableGestureSettings;
        public Button addGestureButton;
        public GestureLibraryView libraryView;

        [Header("Recognition")]
        [SerializeField, Range(0f, 1f)] private float minScore = 0.75f;
        [SerializeField, Min(0f)] private float minPointDistance = 3f;
        [SerializeField, Min(1f)] private float minGestureSize = 24f;

        private readonly GestureRepository repository = new();
        private readonly List<Point> points = new();
        private List<LineRenderer> currentGestureLines = new();
        private readonly Stack<List<LineRenderer>> gestureHistory = new();

        private LineRenderer currentLine;
        private int strokeId = -1;
        private bool isInitialized;
        private bool isPhysicallyDown;
        private bool isStrokeActive;
        private Vector2 pointerPos;
        private Vector2 lastPoint;
        private bool strokeHasPoint;
        private Camera mainCamera;

        private void Awake()
        {
            addGestureButton.onClick.AddListener(AddGesture);
            enableGestureSettings.onClick.AddListener(ChangeSettings);

            gestureAreaEnable.action.performed += ToggleDrawArea;
            gestureRecognizeEnable.action.performed += RecognizeGesture;

            gestureSettings.SetActive(false);
        }

        private void OnDestroy()
        {
            ServiceLocator.Players.PlayerRegistered -= BindCamera;
            ServiceLocator.Players.PlayerUnregistered -= UnbindCamera;
            libraryView.Selected -= SelectGesture;
            addGestureButton.onClick.RemoveListener(AddGesture);
            enableGestureSettings.onClick.RemoveListener(ChangeSettings);

            gestureAreaEnable.action.performed -= ToggleDrawArea;
            gestureRecognizeEnable.action.performed -= RecognizeGesture;
        }

        public void ChangeSettings()
        {
            if (!isInitialized) return;

            bool turningOn = !gestureSettings.activeSelf;
            gestureSettings.SetActive(turningOn);
            drawAreaRect.gameObject.SetActive(turningOn);

            if (!turningOn)
                ArchiveCurrentGesture();
        }

        private void Start()
        {
            messageText.text = "";
            drawAreaRect.gameObject.SetActive(false);
            repository.Load();
            libraryView.Initialize(repository);
            libraryView.Selected += SelectGesture;

            ServiceLocator.Players.PlayerRegistered += BindCamera;
            ServiceLocator.Players.PlayerUnregistered += UnbindCamera;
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
        }

        private void Update()
        {
            if (!isInitialized) return;

            if (drawAreaRect.gameObject.activeSelf)
                HandleDrawingInput();
        }

        private void ToggleDrawArea(InputAction.CallbackContext callbackContext)
        {
            bool turningOn = !drawAreaRect.gameObject.activeSelf;
            drawAreaRect.gameObject.SetActive(turningOn);

            if (!turningOn)
                ArchiveCurrentGesture();
        }

        private void HandleDrawingInput()
        {
            pointerPos = pointerPosition.action.ReadValue<Vector2>();

            bool isPressed = pointerContact.action.IsPressed();
            bool insideArea = drawAreaRect.rect.Contains(drawAreaRect.InverseTransformPoint(pointerPos));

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

            Transform tmpGesture = Instantiate(gestureOnScreenPrefab, transform.position, transform.rotation, transform);
            currentLine = tmpGesture.GetComponent<LineRenderer>();
            currentGestureLines.Add(currentLine);
        }

        private void HandlePointerDrag()
        {
            if (strokeHasPoint && (pointerPos - lastPoint).sqrMagnitude < minPointDistance * minPointDistance) return;
            strokeHasPoint = true;
            lastPoint = pointerPos;

            points.Add(new Point(pointerPos.x, -pointerPos.y, strokeId));

            int vertexCount = currentLine.positionCount + 1;
            currentLine.positionCount = vertexCount;
            currentLine.SetPosition(
                vertexCount - 1,
                mainCamera.ScreenToWorldPoint(new Vector3(pointerPos.x, pointerPos.y, 10))
            );
        }

        private void ArchiveCurrentGesture()
        {
            if (currentGestureLines.Count == 0) return;

            gestureHistory.Push(new List<LineRenderer>(currentGestureLines));

            currentGestureLines.Clear();
            points.Clear();
            strokeId = -1;
        }

        private void DestroyCurrentGesture()
        {
            foreach (LineRenderer line in currentGestureLines)
            {
                if (line != null)
                    Destroy(line.gameObject);
            }

            currentGestureLines.Clear();
            points.Clear();
            strokeId = -1;
        }

        private void DestroyArchivedGesture()
        {
            currentGestureLines = gestureHistory.Pop();
            foreach (LineRenderer line in currentGestureLines)
            {
                if (line != null)
                    Destroy(line.gameObject);
            }

            currentGestureLines.Clear();
        }

        private void RecognizeGesture(InputAction.CallbackContext callbackContext)
        {
            if (!drawAreaRect.gameObject.activeSelf) return;

            if (points.Count == 0)
            {
                if (gestureHistory.Count > 0)
                {
                    DestroyArchivedGesture();
                }
                messageText.text = "Нарисуйте жест перед распознаванием";
                return;
            }

            if (!IsLargeEnough())
            {
                messageText.text = "Жест слишком маленький";
                DestroyCurrentGesture();
                return;
            }

            Gesture candidate = new(points.ToArray(), "");
            Result gestureResult = PointCloudRecognizerPlus.Classify(candidate, repository.Entries);
            if (gestureResult.Score < minScore)
            {
                messageText.text = repository.Entries.Count == 0
                    ? "Библиотека жестов пуста"
                    : $"Жест не распознан, ближайший: {gestureResult.GestureClass} ({gestureResult.Score:F2})";
                DestroyCurrentGesture();
                return;
            }

            string gestureName = gestureResult.GestureClass;

            messageText.text = gestureName.StartsWith("~", StringComparison.Ordinal)
                ? $"Команда: {gestureName} ({gestureResult.Score:F2})"
                : $"{gestureName} {gestureResult.Score:F2}";

            GestureCommandBus.Dispatch(gestureName);

            DestroyCurrentGesture();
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
            newGestureNameInput.text = gestureName;
            messageText.text = "Нарисуйте ещё один образец и добавьте его";
        }

        private void AddGesture()
        {
            string gestureName = newGestureNameInput.text.Trim();

            if (points.Count == 0 || string.IsNullOrEmpty(gestureName))
            {
                messageText.text = "Нарисуйте жест и введите его название перед добавлением";
                return;
            }

            if (repository.CountSamples(gestureName) >= GestureRepository.MaxSamples)
            {
                messageText.text = $"У жеста уже {GestureRepository.MaxSamples} образцов, сначала удалите лишний";
                return;
            }

            if (!IsLargeEnough() || !repository.Add(points.ToArray(), gestureName))
            {
                messageText.text = $"Жест не добавлен: он слишком маленький, название длиннее {GestureRepository.MaxNameLength} символов или библиотека полна";
                return;
            }

            // The name stays, so the next drawing becomes the next sample.
            DestroyCurrentGesture();
            messageText.text = $"Жест '{gestureName}': образец {repository.CountSamples(gestureName)} из {GestureRepository.MaxSamples}";
        }
    }
}