using UnityEngine;
using TheRavine.Extensions;

namespace TheRavine.SFX.Audio
{
    public sealed partial class WorldSoundDirector
    {
        private SoundDedupe dedupe;
        private SoundTopK criticalTop;
        private SoundTopK ordinaryTop;

        partial void OnAwakeParts()
        {
            dedupe = new SoundDedupe(dedupeCapacity);
            CreateClusters();
            criticalTop = new SoundTopK(rankedPerFrame);
            ordinaryTop = new SoundTopK(rankedPerFrame);
        }

        partial void OnTransientReset()
        {
            dedupe?.Clear();
            criticalTop?.Clear();
            ordinaryTop?.Clear();
            ResetClusters();
        }

        private void Drain()
        {
            AudioService service = AudioService.Instance;
            SFXSystem sfx = SFXSystem.Instance;
            SFXLibrary library = sfx != null ? sfx.Library : null;
            if (service == null || library == null)
            {
                queue.Clear();
                return;
            }

            double now = Time.unscaledTimeAsDouble;
            service.RefreshWorldScores(listener.Position);

            SoundRequest request;
            while (queue.TryDequeueCritical(out request)) Consider(in request, criticalTop, library, now);

            int left = ordinaryPerFrame;
            while (left-- > 0 && queue.TryDequeueOrdinary(out request)) Consider(in request, ordinaryTop, library, now);

            PlayRanked(criticalTop, VoiceProtection.Critical, library, sfx, now);
            PlayRanked(ordinaryTop, VoiceProtection.None, library, sfx, now);
        }

        private void Consider(in SoundRequest request, SoundTopK target, SFXLibrary library, double now)
        {
            SoundCueProfile profile = library.ProfileOf(request.Cue);

            Vector3 d = request.Position - listener.Position;
            float distanceSq = d.x * d.x + d.y * d.y + d.z * d.z;
            if (!(distanceSq <= profile.Radius * profile.Radius))
            {
                DivertToCluster(in request);
                return;
            }

            long cell = request.HasCell ? request.Cell : CellOf(request.Position);
            int family = (int)profile.FamilyOrSelf;
            int level = profile.IgnoreLevel ? 0 : request.Level;
            if (dedupe.IsCoolingDown(family, cell, level, now))
            {
                cooledDown++;
                return;
            }

            if (!library.TryChoose(in request, out SoundCueChoice choice))
            {
                unresolved++;
                return;
            }

            float distance = Mathf.Sqrt(distanceSq);
            float raw = SoundSalience.Raw(profile.Priority, request.Intensity, choice.Gain);
            float score = SoundSalience.Score(raw, distance, profile.Radius);
            if (!(score > 0f)) return;

            var candidate = new SoundCandidate
            {
                Request = request,
                Choice = choice,
                Score = score,
                Distance = distance,
                Cell = cell,
                Family = family,
                Level = level,
                Cooldown = profile.Cooldown
            };

            int twin = target.FindIdentity(family, cell, level);
            if (twin >= 0)
            {
                if (!(score > target.At(twin).Score)) return;
                target.RemoveAt(twin);
            }

            if (target.Offer(in candidate, out SoundCandidate loser))
            {
                outranked++;
                DivertToCluster(in loser.Request);
            }
        }

        private void PlayRanked(SoundTopK ranked, VoiceProtection protection, SFXLibrary library, SFXSystem sfx, double now)
        {
            for (int i = 0; i < ranked.Count; i++)
            {
                ref readonly SoundCandidate candidate = ref ranked.At(i);
                if (dedupe.IsCoolingDown(candidate.Family, candidate.Cell, candidate.Level, now))
                {
                    cooledDown++;
                    continue;
                }

                if (!library.TryRealize(in candidate.Request, in candidate.Choice, out SoundCuePlay play))
                {
                    unresolved++;
                    continue;
                }

                int source = candidate.Request.BreathSource;
                if (source != 0 && (!breaths.TryGetValue(source, out var previous) || previous.IsPlaying)) continue;
                AudioHandle handle = sfx.PlayRealized(in play, in candidate.Request, protection, candidate.Score);
                if (source != 0) breaths[source] = handle;
                if (!handle.IsValid)
                {
                    budgetRefused++;
                    DivertToCluster(in candidate.Request);
                    continue;
                }

                dedupe.Mark(candidate.Family, candidate.Cell, candidate.Level, now + candidate.Cooldown, now);
                played++;
            }
            ranked.Clear();
        }

        private long CellOf(Vector3 position)
            => Position2Int.Pack(Mathf.FloorToInt(position.x / cellSize), Mathf.FloorToInt(position.z / cellSize));
    }
}
