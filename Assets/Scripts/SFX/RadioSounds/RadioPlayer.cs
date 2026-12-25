using System;
using UnityEngine;

using TheRavine.Base;
using TheRavine.SFX.AmbientSounds;
using TheRavine.SFX.Audio;

// The radio nearest to the ear: static, then the song the station is at, static again between the songs and when its mood turns.
public sealed class RadioPlayer
{
    private enum Phase : byte { Off, Static, Song }

    private const float ScanSeconds = 0.5f;
    private const float FadeSeconds = 0.8f;
    private const float RetrySeconds = 1f;
    // Closer to its end than this a song is not worth tuning in to.
    private const float MinRemaining = 2f;
    private const float Spread = 40f;

    private readonly float[][] lengths = new float[Enum.GetValues(typeof(RadioMood)).Length][];
    private RadioLibrary bound;
    private AudioHandle voice;
    private Phase phase;
    private RadioMood mood;
    private Vector3 position;
    private bool inRange;
    private float scan;
    private float left;
    private float moodAge = float.PositiveInfinity;
    private float level;
    private float volume;
    private int song = -1;

    public bool IsHeard => phase != Phase.Off;

    public void Update(float dt, bool on, float gain, RadioLibrary library, IAmbientEnvironment environment, AudioService service)
    {
        if (library == null) return;
        if (bound != library)
        {
            bound = library;
            Array.Clear(lengths, 0, lengths.Length);
        }

        scan -= dt;
        moodAge += dt;
        bool looked = scan <= 0f;
        if (looked)
        {
            scan = ScanSeconds;
            Scan(on, library, environment);
        }

        bool sounds = inRange && on;
        level = Mathf.MoveTowards(level, sounds ? 1f : 0f, dt / FadeSeconds);
        if (phase == Phase.Off)
        {
            if (sounds && HasSongs(library)) Tune(library, service);
            return;
        }
        if (!sounds && level <= 0f)
        {
            service.Stop(voice);
            voice = default;
            phase = Phase.Off;
            song = -1;
            return;
        }

        left -= dt;
        if (phase == Phase.Static)
        {
            if (left <= 0f) PlaySong(library, environment, service);
        }
        else if (!voice.IsValid)
        {
            // A song that ended gives way to the next one; one that lost its voice to another sound is found again by the clock.
            song = left <= MinRemaining ? RadioProgramme.Next(lengths[(int)mood], song) : -1;
            Tune(library, service);
        }
        else if (looked && moodAge >= library.MoodChangeCooldown && MoodNow(library, environment) != mood)
        {
            song = -1;
            Tune(library, service);
        }

        if (!voice.IsValid) return;
        voice.Source.volume = level * volume * gain;
        voice.Source.transform.position = position;
    }

    private void Scan(bool on, RadioLibrary library, IAmbientEnvironment environment)
    {
        var director = WorldSoundDirector.Instance;
        inRange = false;
        if (!on || environment == null || director == null || !director.HasListener ||
            !environment.TryFindRadio(director.ListenerPosition, library.MaxDistance, out Vector3 found)) return;
        inRange = true;
        position = found;
    }

    private void Tune(RadioLibrary library, AudioService service)
    {
        phase = Phase.Static;
        left = library.GetRandomStaticDuration();
        Play(library.GetRandomStatic(), library.StaticVolume, true, 0f, library, service);
    }

    private void PlaySong(RadioLibrary library, IAmbientEnvironment environment, AudioService service)
    {
        RadioMood now = MoodNow(library, environment);
        if (now != mood && moodAge >= library.MoodChangeCooldown)
        {
            mood = now;
            moodAge = 0f;
            song = -1;
        }

        float[] durations = LengthsOf(library, mood);
        float offset = 0f;
        if (song < 0)
        {
            if (!RadioProgramme.TryLocate(durations, SimulationClock.TimeD, out song, out offset))
            {
                left = RetrySeconds;
                return;
            }
            if (durations[song] - offset < MinRemaining)
            {
                song = RadioProgramme.Next(durations, song);
                offset = 0f;
            }
        }

        RadioMoodClips clips = library.GetMoodClips(mood);
        left = RetrySeconds;
        if (!Play(clips.Songs[song], clips.Volume, false, offset, library, service))
        {
            song = -1;
            return;
        }
        phase = Phase.Song;
        left = durations[song] - offset;
    }

    private bool Play(AudioClip clip, float loudness, bool loop, float offset, RadioLibrary library, AudioService service)
    {
        service.Stop(voice);
        voice = default;
        volume = loudness;
        if (clip == null) return false;

        var config = AudioPlayConfig.Default(clip);
        config.Volume = 0f;
        config.Loop = loop;
        config.Is3D = true;
        config.Position = position;
        config.MinDistance = library.MinDistance;
        config.MaxDistance = library.MaxDistance;
        config.LinearRolloff = true;
        config.Spread = Spread;
        config.Protection = VoiceProtection.Protected;
        voice = service.Play(AudioChannel.Music, config);
        if (voice.IsValid && offset > 0f) voice.Source.time = offset;
        return voice.IsValid;
    }

    // A mood without songs leaves the station as it is.
    private RadioMood MoodNow(RadioLibrary library, IAmbientEnvironment environment)
    {
        bool day = WorldDayPhase.Sun == null || DayConstants.IsDay(WorldDayPhase.Value);
        RadioMood wanted = library.MoodOf(environment != null ? environment.ReadRain(position) : 0f, day);
        if (HasSongs(library, wanted) || HasSongs(library, mood)) return HasSongs(library, wanted) ? wanted : mood;
        for (int i = 0; i < lengths.Length; i++)
            if (HasSongs(library, (RadioMood)i)) return (RadioMood)i;
        return mood;
    }

    private bool HasSongs(RadioLibrary library)
    {
        for (int i = 0; i < lengths.Length; i++)
            if (HasSongs(library, (RadioMood)i)) return true;
        return false;
    }

    private bool HasSongs(RadioLibrary library, RadioMood of)
    {
        float[] durations = LengthsOf(library, of);
        for (int i = 0; i < durations.Length; i++)
            if (durations[i] > 0f) return true;
        return false;
    }

    private float[] LengthsOf(RadioLibrary library, RadioMood of)
    {
        ref float[] durations = ref lengths[(int)of];
        if (durations != null) return durations;
        AudioClip[] songs = library.GetMoodClips(of)?.Songs ?? Array.Empty<AudioClip>();
        durations = new float[songs.Length];
        for (int i = 0; i < songs.Length; i++) durations[i] = songs[i] != null ? songs[i].length : 0f;
        return durations;
    }
}
