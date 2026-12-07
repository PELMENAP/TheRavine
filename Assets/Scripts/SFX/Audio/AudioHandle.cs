using UnityEngine;

public readonly struct AudioHandle
{
    public readonly PooledAudio Voice;
    public readonly int LeaseId;

    public AudioHandle(PooledAudio voice, int leaseId)
    {
        Voice = voice;
        LeaseId = leaseId;
    }

    public bool IsValid => Voice != null && Voice.Leased && Voice.LeaseId == LeaseId;

    public AudioSource Source => IsValid ? Voice.Source : null;

    public bool IsPlaying => IsValid && Voice.Source != null && Voice.Source.isPlaying;
}
