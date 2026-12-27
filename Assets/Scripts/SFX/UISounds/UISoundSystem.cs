using UnityEngine;
using TheRavine.SFX.Audio;

public class UISoundSystem : MonoBehaviour
{
    public static UISoundSystem Instance { get; private set; }

    [SerializeField] private UISoundLibrary library;
    [SerializeField] private UISoundType[] criticalTypes =
    {
        UISoundType.Confirm, UISoundType.Deny, UISoundType.Success, UISoundType.Error
    };

    private AudioService audioService;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        UiKit.Clicked += OnButton;
    }

    private void OnButton() => PlayClick();

    private void OnDestroy()
    {
        UiKit.Clicked -= OnButton;
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        audioService = AudioService.Instance;
        if (audioService == null)
            Debug.LogError("AudioService not found! UISoundSystem requires AudioService.");
    }

    public AudioHandle Play(UISoundType type, Vector3? position = null)
    {
        if (library == null || audioService == null) return default;

        var data = library.GetData(type);
        if (data == null || data.Clips == null || data.Clips.Length == 0) return default;

        var clip = data.Clips[UnityEngine.Random.Range(0, data.Clips.Length)];
        
        var config = AudioPlayConfig.Default(clip);
        config.Volume = data.Volume;
        config.Pitch = data.GetRandomPitch();
        config.Priority = data.Priority;
        config.Position = position ?? Vector3.zero;
        config.Is3D = false;
        config.Category = VoiceCategory.Ui;
        config.Protection = ProtectionOf(type);
        config.Score = VoiceBudget.ClampScore(ScoreOf(type) + 0.05f * data.Priority);

        return audioService.Play(AudioChannel.UI, config);
    }

    private VoiceProtection ProtectionOf(UISoundType type)
    {
        if (criticalTypes != null)
        {
            for (int i = 0; i < criticalTypes.Length; i++)
                if (criticalTypes[i] == type) return VoiceProtection.Critical;
        }
        return type is UISoundType.Reward ? VoiceProtection.Critical
            : type is UISoundType.Notification or UISoundType.Coin ? VoiceProtection.Protected
            : VoiceProtection.None;
    }

    private static float ScoreOf(UISoundType type)
    {
        switch (type)
        {
            case UISoundType.Hover: return 0.3f;
            case UISoundType.Click: return 0.6f;
            case UISoundType.Open:
            case UISoundType.Close:
            case UISoundType.Terminal: return 0.5f;
            case UISoundType.Notification: return 0.7f;
            case UISoundType.Coin: return 0.75f;
            default: return 0.95f;
        }
    }

    public AudioHandle PlayClick() => Play(UISoundType.Click);
    public AudioHandle PlayHover() => Play(UISoundType.Hover);
    public AudioHandle PlayDeny() => Play(UISoundType.Deny);
    public AudioHandle PlayConfirm() => Play(UISoundType.Confirm);
    public AudioHandle PlayOpen() => Play(UISoundType.Open);
    public AudioHandle PlayClose() => Play(UISoundType.Close);
    public AudioHandle PlaySuccess() => Play(UISoundType.Success);
    public AudioHandle PlayError() => Play(UISoundType.Error);
    public AudioHandle PlayNotification() => Play(UISoundType.Notification);
    public AudioHandle PlayTerminal() => Play(UISoundType.Terminal);
    public AudioHandle PlayCoin() => Play(UISoundType.Coin);
    public AudioHandle PlayReward() => Play(UISoundType.Reward);
}