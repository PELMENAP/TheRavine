using UnityEngine;

namespace TheRavine.SFX.Audio
{
    [DefaultExecutionOrder(100)]
    public sealed partial class WorldSoundDirector : MonoBehaviour
    {
        public static WorldSoundDirector Instance { get; private set; }

        [Header("Listener")]
        [SerializeField, Min(1f)] private float maxHearingRadius = 120f;
        [SerializeField, Min(1f)] private float teleportDistance = 24f;

        [Header("Intake")]
        [SerializeField, Min(8)] private int ordinaryCapacity = 192;
        [SerializeField, Min(4)] private int criticalCapacity = 48;
        [SerializeField, Min(1)] private int ordinaryPerFrame = 96;
        [SerializeField, Min(0.5f)] private float cellSize = 2f;
        [SerializeField, Min(1)] private int rankedPerFrame = 8;
        [SerializeField, Min(16)] private int dedupeCapacity = 512;
        [SerializeField] private SoundCue[] criticalCues =
        {
            SoundCue.BodyImpact, SoundCue.Gather, SoundCue.PlaceBlock,
            SoundCue.Damage, SoundCue.Burn, SoundCue.WindHit, SoundCue.LightningHit,
            SoundCue.Break, SoundCue.Build
        };

        [Header("Diagnostics")]
        [SerializeField] private int accepted;
        [SerializeField] private int rejectedRange;
        [SerializeField] private int rejectedNoListener;
        [SerializeField] private int rejectedFull;
        [SerializeField] private int played;
        [SerializeField] private int cooledDown;
        [SerializeField] private int unresolved;
        [SerializeField] private int outranked;
        [SerializeField] private int budgetRefused;
        [SerializeField] private int clustered;

        private SoundRequestQueue queue;
        private WorldAudioListener listener;
        private bool[] criticalByCue;
        private float maxHearingSq;
        private int relocationEpoch;

        public bool HasListener => listener != null && listener.IsBound;
        public Vector3 ListenerPosition => listener.Position;
        public bool HasListenerHeadOffset => listener != null && listener.HasHeadOffset;
        public float ListenerHeadOffset => listener != null ? listener.HeadOffset : 0f;
        public float MaxHearingRadius => maxHearingRadius;
        public int RelocationEpoch => relocationEpoch;
        public int Accepted => accepted;
        public int RejectedRange => rejectedRange;
        public int RejectedNoListener => rejectedNoListener;
        public int RejectedFull => rejectedFull;
        public int Pending => queue == null ? 0 : queue.OrdinaryCount + queue.CriticalCount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            queue = new SoundRequestQueue(ordinaryCapacity, criticalCapacity);
            listener = new WorldAudioListener(transform);
            maxHearingSq = maxHearingRadius * maxHearingRadius;

            criticalByCue = new bool[SoundCues.CueCount];
            if (criticalCues != null)
                for (int i = 0; i < criticalCues.Length; i++)
                    if (SoundCues.IsValid(criticalCues[i])) criticalByCue[(int)criticalCues[i]] = true;

            OnAwakeParts();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            listener?.Dispose();
            Instance = null;
        }

        public SubmitResult Submit(in SoundRequest request)
        {
            if (queue == null || !SoundCues.IsValid(request.Cue)) return SubmitResult.InvalidCue;
            if (!listener.IsBound)
            {
                rejectedNoListener++;
                return SubmitResult.NoListener;
            }

            Vector3 d = request.Position - listener.Position;
            if (!(d.x * d.x + d.y * d.y + d.z * d.z <= maxHearingSq))
            {
                rejectedRange++;
                return SubmitResult.OutOfRange;
            }

            SubmitResult result = request.IsProtected || criticalByCue[(int)request.Cue]
                ? queue.SubmitCritical(in request)
                : queue.SubmitOrdinary(in request);

            if (result == SubmitResult.Accepted) accepted++;
            else
            {
                rejectedFull++;
                DivertToCluster(in request);
            }
            return result;
        }

        public void BindBody(Transform body, float headOffset = -1f)
        {
            if (body == null || listener == null) return;
            if (listener.IsBound && listener.Body == body)
            {
                listener.SetHeadOffset(headOffset);
                return;
            }
            ResetTransient();
            listener.Bind(body, headOffset);
        }

        public void UnbindBody(Transform body)
        {
            if (listener == null || !listener.IsBound || listener.Body != body) return;
            ReleaseWorld();
        }

        public void NotifyRelocated()
        {
            listener?.SnapToBody();
            ResetTransient();
        }

        private readonly System.Collections.Generic.Dictionary<int, AudioHandle> breaths = new(16);

        public void StopBreath(int source)
        {
            if (breaths.Remove(source, out var voice) && voice.IsValid && AudioService.Instance != null)
                AudioService.Instance.Stop(voice);
        }

        public void Breathe(int source, Vector3 position, float gain, bool gasp)
        {
            if (gasp) StopBreath(source);
            if (breaths.TryGetValue(source, out var voice) && voice.IsPlaying) return;
            var request = SoundRequest.Create(SoundCue.Breath, position);
            request.BreathSource = source;
            request.BreathGain = Mathf.Clamp01(gain);
            if (Submit(in request) == SubmitResult.Accepted) breaths[source] = default;
        }

        public void ReleaseWorld()
        {
            breaths.Clear();
            listener?.Unbind();
            ResetTransient();
            AudioService service = AudioService.Instance;
            if (service == null) return;
            service.StopCategory(VoiceCategory.World);
            service.StopCategory(VoiceCategory.Cluster);
        }

        private void ResetTransient()
        {
            relocationEpoch++;
            queue?.Clear();
            OnTransientReset();
        }

        private void LateUpdate()
        {
            if (listener == null || !listener.IsBound) return;
            if (!listener.BodyAlive)
            {
                ReleaseWorld();
                return;
            }

            float moved = listener.Tick(Time.unscaledTimeAsDouble);
            if (moved > teleportDistance) NotifyRelocated();
            Drain();
            UpdateClusters(Time.unscaledDeltaTime, SFXSystem.Instance != null ? SFXSystem.Instance.Library : null);
        }

        partial void OnAwakeParts();
        partial void OnTransientReset();
    }
}
