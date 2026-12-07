using UnityEngine;

namespace TheRavine.SFX.Audio
{
    public sealed partial class WorldSoundDirector
    {
        [Header("Clusters")]
        [SerializeField] private bool clusterEnabled = true;
        [SerializeField, Range(2, 16)] private int clusterSectors = 8;
        [SerializeField, Range(1, 2)] private int clusterRings = 2;
        [SerializeField, Min(0.05f)] private float clusterWindow = 0.25f;
        [SerializeField, Min(0f)] private float clusterGain = 0.22f;
        [SerializeField, Range(0f, 1f)] private float clusterCeiling = 0.7f;
        [SerializeField, Min(0.01f)] private float clusterAttack = 0.12f;
        [SerializeField, Min(0.01f)] private float clusterRelease = 0.9f;
        [SerializeField, Min(1)] private int clusterMaxHits = 64;
        [SerializeField, Range(1, 6)] private int clusterVoices = 3;
        [SerializeField, Range(0f, 0.2f)] private float clusterMinLevel = 0.03f;

        private FootstepClusterField clusters;
        private AudioHandle[] clusterHandle;
        private float[] clusterVolume;
        private Vector3[] clusterPosition;
        private bool[] clusterChosen;

        private void CreateClusters()
        {
            clusters = new FootstepClusterField(clusterSectors, clusterRings, maxHearingRadius, clusterWindow, clusterGain,
                clusterCeiling, clusterAttack, clusterRelease, clusterMaxHits);
            int n = clusters.BucketCount;
            clusterHandle = new AudioHandle[n];
            clusterVolume = new float[n];
            clusterPosition = new Vector3[n];
            clusterChosen = new bool[n];
        }

        private void ResetClusters()
        {
            if (clusters == null) return;
            AudioService service = AudioService.Instance;
            if (service != null)
                for (int i = 0; i < clusterHandle.Length; i++)
                    service.Stop(clusterHandle[i]);
            clusters.Clear();
            System.Array.Clear(clusterVolume, 0, clusterVolume.Length);
            System.Array.Clear(clusterHandle, 0, clusterHandle.Length);
        }

        private void DivertToCluster(in SoundRequest request)
        {
            if (!clusterEnabled || clusters == null || request.Cue != SoundCue.Footstep) return;
            if (clusters.Add(listener.Position, request.Position, request.Intensity)) clustered++;
        }

        private void UpdateClusters(float dt, SFXLibrary library)
        {
            if (!clusterEnabled || clusters == null) return;

            clusters.Advance(dt);
            int n = clusters.BucketCount;
            System.Array.Clear(clusterChosen, 0, n);
            for (int rank = 0; rank < clusterVoices; rank++)
            {
                int best = -1;
                float bestLevel = clusterMinLevel;
                for (int b = 0; b < n; b++)
                {
                    if (clusterChosen[b]) continue;
                    float level = clusters.LevelOf(b);
                    if (level > bestLevel)
                    {
                        bestLevel = level;
                        best = b;
                    }
                }
                if (best < 0) break;
                clusterChosen[best] = true;
            }

            AudioService service = AudioService.Instance;
            AudioClip loop = library != null ? library.ClusterLoop : null;
            for (int b = 0; b < n; b++)
            {
                float desired = clusterChosen[b] ? clusters.LevelOf(b) : 0f;
                float tau = desired > clusterVolume[b] ? clusterAttack : clusterRelease;
                clusterVolume[b] += (desired - clusterVolume[b]) * (1f - Mathf.Exp(-dt / Mathf.Max(0.01f, tau)));
                if (desired <= 0f && clusterVolume[b] < 0.005f) clusterVolume[b] = 0f;

                AudioHandle handle = clusterHandle[b];
                if (!handle.IsValid)
                {
                    if (desired <= 0f || loop == null || service == null) continue;
                    clusterPosition[b] = clusters.CentroidOf(b);
                    var config = AudioPlayConfig.Default(loop);
                    config.Volume = 0f;
                    config.Loop = true;
                    config.Is3D = true;
                    config.Position = clusterPosition[b];
                    config.MaxDistance = maxHearingRadius;
                    config.Category = VoiceCategory.Cluster;
                    clusterHandle[b] = service.Play(AudioChannel.SFX, config);
                    continue;
                }

                if (clusterVolume[b] <= 0f && desired <= 0f)
                {
                    service?.Stop(handle);
                    clusterHandle[b] = default;
                    continue;
                }

                if (desired > 0f)
                    clusterPosition[b] = Vector3.Lerp(clusterPosition[b], clusters.CentroidOf(b), 1f - Mathf.Exp(-dt * 4f));
                AudioSource source = handle.Source;
                source.volume = clusterVolume[b] * (library != null ? library.ClusterVolume : 1f);
                source.transform.position = clusterPosition[b];
            }
        }
    }
}
