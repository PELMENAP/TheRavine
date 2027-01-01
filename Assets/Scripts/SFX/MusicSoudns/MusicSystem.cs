using UnityEngine;

using TheRavine.Base;
using TheRavine.SFX.AmbientSounds;
using TheRavine.SFX.Audio;

// All music, through the Music group of the mixer: a track while the body is well, a braam for a deed, the radio that stands near.
// Only one of the first and the last is heard at a time, and both step back under a braam.
public class MusicSystem : MonoBehaviour
{
    public static MusicSystem Instance { get; private set; }

    [SerializeField] private MusicLibrary library;
    [SerializeField] private RadioLibrary radioLibrary;
    [Header("Silence between the tracks of wellbeing, seconds")]
    [SerializeField, Min(0f)] private float minSilence = 90f;
    [SerializeField, Min(0f)] private float maxSilence = 240f;
    [SerializeField, Min(0f)] private float brokenSilence = 30f;
    [Header("Under a braam")]
    [SerializeField, Range(0f, 1f)] private float duckVolume = 0.25f;
    [SerializeField, Min(0.01f)] private float duckSeconds = 0.6f;

    private readonly RadioPlayer radio = new();
    private AudioService audioService;
    private IAmbientEnvironment environment;
    private MusicVoice calm;
    private MusicVoice braam;
    private float silence;
    private float duck = 1f;
    private bool well;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        audioService = AudioService.Instance;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void SetEnvironment(IAmbientEnvironment value) => environment = value;

    // Whether the local body has food and health enough; the track fades when it no longer has.
    public void SetWellbeing(bool value) => well = value;

    // A second deed while a braam still sounds adds nothing, unless it is a great one after a small one.
    public void PlayDeed(bool great)
    {
        if (library == null || audioService == null || !UiElements.State.IsOn(UiElement.BraamSound)) return;
        if (braam.IsActive && (!great || braam.Track.Type == MusicTrackType.GreatDeed)) return;
        MusicTrackType type = great ? MusicTrackType.GreatDeed : MusicTrackType.Deed;
        if (library.TryPick(type, braam.Track, out MusicTrack track)) braam.Start(audioService, track);
    }

    private void Update()
    {
        if (audioService == null || AudioListener.pause) return;

        float dt = Time.unscaledDeltaTime;
        UiElementState state = UiElements.State;
        braam.Advance(dt, state.IsOn(UiElement.BraamSound), state.Look(UiElement.BraamSound).Opacity, audioService);
        duck = Mathf.MoveTowards(duck, braam.IsActive ? duckVolume : 1f, dt / duckSeconds);

        radio.Update(dt, state.IsOn(UiElement.RadioSound), duck * state.Look(UiElement.RadioSound).Opacity, radioLibrary, environment, audioService);
        UpdateCalm(dt, well && !radio.IsHeard && state.IsOn(UiElement.MusicSound), duck * state.Look(UiElement.MusicSound).Opacity);
    }

    private void UpdateCalm(float dt, bool wanted, float gain)
    {
        if (calm.IsActive)
        {
            calm.Advance(dt, wanted, gain, audioService);
            if (!calm.IsActive) silence = brokenSilence;
            return;
        }

        silence -= dt;
        if (!wanted || silence > 0f || library == null) return;
        // Runs only once the track is over.
        silence = RavineRandom.RangeFloat(minSilence, Mathf.Max(minSilence, maxSilence));
        if (library.TryPick(MusicTrackType.Wellbeing, calm.Track, out MusicTrack track)) calm.Start(audioService, track);
    }
}
