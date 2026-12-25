using UnityEngine;
using TheRavine.SFX.Audio;

public class SFXSystem : MonoBehaviour
{
    public static SFXSystem Instance { get; private set; }

    [SerializeField] private SFXLibrary library;
    
    private AudioService audioService;

    public SFXLibrary Library => library;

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

    public AudioHandle PlayRandom(SFXType type, Vector3? position = null)
    {
        if (library == null || audioService == null) return default;

        var collection = library.GetCollection(type);
        if (collection == null || collection.Clips.Length == 0) return default;

        var clip = collection.Clips[UnityEngine.Random.Range(0, collection.Clips.Length)];
        
        var config = AudioPlayConfig.Default(clip);
        config.Volume = collection.GetRandomVolume();
        config.Pitch = collection.GetRandomPitch();
        config.Position = position ?? Vector3.zero;
        config.Is3D = collection.Is3D && position.HasValue;
        config.Priority = collection.Priority;
        config.Category = VoiceCategory.World;
        config.Protection = collection.Critical ? VoiceProtection.Critical : VoiceProtection.None;

        return audioService.Play(AudioChannel.SFX, config);
    }

    public AudioHandle PlayRealized(in SoundCuePlay play, in SoundRequest request, VoiceProtection protection, float score)
    {
        if (audioService == null || play.Clip == null) return default;

        var config = AudioPlayConfig.Default(play.Clip);
        config.Volume = play.Volume;
        config.Pitch = play.Pitch;
        config.Position = request.Position;
        config.Is3D = true;
        config.MinDistance = play.NearDistance;
        config.MaxDistance = play.Radius;
        config.LinearRolloff = play.NearDistance > 0f;
        config.Category = VoiceCategory.World;
        config.Protection = protection;
        config.Score = score;
        config.RawSalience = play.Raw;
        config.HearRadius = play.Radius;

        return audioService.Play(AudioChannel.SFX, config);
    }

    public AudioHandle PlayRandomAtPosition(SFXType type, Vector3 position) =>
        PlayRandom(type, position);
    
    public AudioHandle PlayFootstep(Vector3 position) => PlayRandomAtPosition(SFXType.Footstep, position);
    public AudioHandle PlayJump(Vector3 position) => PlayRandomAtPosition(SFXType.Jump, position);
    public AudioHandle PlayLand(Vector3 position) => PlayRandomAtPosition(SFXType.Land, position);
    public AudioHandle PlayExplosion(Vector3 position) => PlayRandomAtPosition(SFXType.Explosion, position);
    public AudioHandle PlayGunshot(Vector3 position) => PlayRandomAtPosition(SFXType.Gunshot, position);
}
