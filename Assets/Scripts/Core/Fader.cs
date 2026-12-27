using System;
using LitMotion;
using UnityEngine;
using UnityEngine.UIElements;

public class FaderOnTransit : MonoBehaviour
{
    private const string Fader_path = "Objects/Fader";

    private UiLayer layer;
    private VisualElement curtain;
    private Image tipImage;
    private Label loadingText, tipText;
    [SerializeField, Min(0.01f)] private float fadeSeconds = 2f;
    [SerializeField] private Camera _camera;
    [SerializeField] private HintList hintList;

    private static FaderOnTransit _instance;
    private MotionHandle _currentMotionHandle;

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
        foreach (var canvas in GetComponentsInChildren<Canvas>(true)) UiKit.Retire(canvas);
        layer = new UiLayer("Overlay", 1000, transform);
        curtain = UiKit.Box(layer.Root, "fade-screen");
        tipImage = UiKit.Add(curtain, new Image(), "fade-icon");
        tipText = UiStyle.Reading(UiKit.Text(curtain, "", "fade-tip"));
        loadingText = UiKit.Text(curtain, "", "fade-log");
        UiKit.Show(curtain, false);
    }

    private void OnDestroy()
    {
        _currentMotionHandle.TryCancel();
        layer?.Dispose();
    }

    public void FadeIn(Action fadedInCallBack) => Fade(true, fadedInCallBack);
    public void FadeOut(Action fadedOutCallBack) => Fade(false, fadedOutCallBack);

    private void Fade(bool entering, Action callback)
    {
        if (IsFading) return;
        IsFading = true;
        SetRandomTip();
        UiKit.Show(curtain, true);
        _currentMotionHandle = LMotion.Create(entering ? 0f : 1f, entering ? 1f : 0f, fadeSeconds)
            .WithEase(Ease.Linear)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .WithImmediateBind()
            .WithOnComplete(() =>
            {
                IsFading = false;
                callback?.Invoke();
                if (!entering) Destroy(gameObject);
            })
            .Bind(curtain, static (alpha, element) => element.style.opacity = alpha);
    }

    public void SetLogs(string text)
    {
        if (loadingText != null)
            UiKit.Set(loadingText, text);
    }

    private void SetRandomTip()
    {
        var par = hintList.GetRandom();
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
