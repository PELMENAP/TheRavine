using System;
using UnityEngine;
using UnityEngine.UIElements;

public class FaderOnTransit : MonoBehaviour
{
    private const string Fader_path = "Objects/Fader";

    private UiLayer layer;
    private VisualElement curtain;
    private Image tipImage;
    private VisualElement stitches;
    private int completed, pulse;

    public void Stage(int stage)
    {
        completed = Mathf.Clamp(stage, 0, 3);
        stitches?.MarkDirtyRepaint();
    }

    private void DrawStitches(MeshGenerationContext context)
    {
        var pen = context.painter2D;
        float unit = stitches.contentRect.width / 30;
        pen.lineWidth = 2;
        for (int i = 0; i < 30; i++)
        {
            pen.strokeColor = i < completed * 10 || completed == 0 && (i + 30 - pulse) % 30 < 4
                ? SlavicMotifs.Palette.Gold : SlavicMotifs.Palette.BorderFrame;
            pen.BeginPath();
            pen.MoveTo(new Vector2(i * unit, 8));
            pen.LineTo(new Vector2((i + 0.68f) * unit, 3));
            pen.Stroke();
        }
    }
    private Label loadingText, tipText;
    [SerializeField, Min(0.01f)] private float fadeSeconds = 2f;
    [SerializeField, Min(0.5f)] private float tipCycleSeconds = 5f;
    [SerializeField] private Camera _camera;
    [SerializeField] private HintList hintList;

    private static FaderOnTransit _instance;
    private TweenHandle _currentMotionHandle;
    private IVisualElementScheduledItem tipCycle;
    private string lastTip;

    public static FaderOnTransit Instance
    {
        get
        {
            if (_instance == null)
            {
                var prefab = Resources.Load<FaderOnTransit>(Fader_path);
                _instance = Instantiate(prefab);
                DontDestroyOnLoad(_instance.gameObject);
            }
            return _instance;
        }
    }

    public bool IsFading { get; private set; }

    private void Awake()
    {
        layer = new UiLayer("Overlay", 1000, transform);
        curtain = UiKit.Box(layer.Root, "fade-screen");
        tipImage = UiKit.Add(curtain, new Image(), "fade-icon");
        tipText = UiStyle.Reading(UiKit.Text(curtain, "", "fade-tip"));
        stitches = UiKit.Emblem(curtain, "fade-progress", DrawStitches);
        stitches.schedule.Execute(() =>
        {
            if (completed != 0) return;
            pulse = (pulse + 1) % 30;
            stitches.MarkDirtyRepaint();
        }).Every(120);
        loadingText = UiKit.Text(curtain, "", "fade-log");
        UiKit.Show(curtain, false);
    }

    private void OnDestroy()
    {
        StopTipCycle();
        _currentMotionHandle.TryCancel();
        UiFocus.Set(this, false);
        layer?.Dispose();
    }

    public void FadeIn(Action fadedInCallBack) => Fade(true, fadedInCallBack);
    public void FadeOut(Action fadedOutCallBack) => Fade(false, fadedOutCallBack);

    private void Fade(bool entering, Action callback)
    {
        if (IsFading) _currentMotionHandle.TryCancel();
        IsFading = true;
        UiFocus.Set(this, true);
        if (entering)
        {
            Stage(0);
            SetRandomTip();
            StartTipCycle();
        }
        else
        {
            StopTipCycle();
            if (string.IsNullOrEmpty(lastTip)) SetRandomTip();
        }
        UiKit.Show(curtain, true);
        _currentMotionHandle = RavineTween.Create(entering ? 0f : 1f, entering ? 1f : 0f, fadeSeconds)
            .WithEase(TweenEase.Linear)
            .IgnoreTimeScale()
            .WithImmediateBind()
            .WithOnComplete(() =>
            {
                IsFading = false;
                callback?.Invoke();
                if (!entering) Destroy(gameObject);
            })
            .Bind(curtain, static (alpha, element) => element.style.opacity = alpha);
    }

    private void StartTipCycle()
    {
        StopTipCycle();
        long intervalMs = Math.Max(500L, (long)(tipCycleSeconds * 1000f));
        tipCycle = curtain.schedule.Execute(SetRandomTip).StartingIn(intervalMs).Every(intervalMs);
    }

    private void StopTipCycle()
    {
        tipCycle?.Pause();
        tipCycle = null;
    }

    public void SetLogs(string text)
    {
        if (loadingText != null)
            UiKit.Set(loadingText, text);
    }

    private void SetRandomTip()
    {
        if (hintList == null) return;
        HintList.HintResult par = default;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            par = hintList.GetRandom();
            if (string.IsNullOrEmpty(par.Text) || par.Text != lastTip) break;
        }
        lastTip = par.Text;
        SetTip(par.Text);
        SetTipImage(par.Icon);
    }

    public void SetTip(string text)
    {
        if (tipText != null)
            UiKit.Set(tipText, text);
    }

    public void SetTipImage(Sprite sprite)
    {
        if (sprite != null)
            tipImage.sprite = sprite;
    }

    public Camera GetFaderCamera() => _camera;
}
