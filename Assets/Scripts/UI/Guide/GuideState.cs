using System;
using UnityEngine;

public interface IGuideStore
{
    int Load();
    void Save(int mask);
}

public sealed class PlayerPrefsGuideStore : IGuideStore
{
    private const string Key = "ravine.guide";

    public int Load() => PlayerPrefs.GetInt(Key, 0);

    public void Save(int mask)
    {
        PlayerPrefs.SetInt(Key, mask);
        PlayerPrefs.Save();
    }
}

// Learned topics of this install and the pace of the guide: a lesson nobody follows leaves for a while and lets the next one speak.
public sealed class GuideState
{
    public const int OffBit = 1 << 30;

    private readonly IGuideStore _store;
    private readonly float[] _shown = new float[(int)GuideTopic.Count];
    private readonly double[] _restUntil = new double[(int)GuideTopic.Count];
    private int _mask;
    private GuideLesson _lesson;
    private float _remaining = -1f;
    private double _last;
    private double _quietUntil;
    private bool _gap;

    public GuideState(IGuideStore store)
    {
        _store = store;
        _mask = store != null ? store.Load() & (GuideRule.AllMask | OffBit) : 0;
    }

    public event Action<GuideTopic> Learned;

    public bool Enabled => (_mask & OffBit) == 0;
    public bool Finished => (_mask & GuideRule.AllMask) == GuideRule.AllMask;

    public bool IsLearned(GuideTopic topic) => (_mask & GuideRule.Bit(topic)) != 0;

    public void Learn(GuideTopic topic)
    {
        if (topic >= GuideTopic.Count || IsLearned(topic)) return;
        if (_lesson != GuideLesson.None && GuideRule.TopicOf(_lesson) == topic) _gap = true;
        Write(_mask | GuideRule.Bit(topic));
        if (Enabled) Learned?.Invoke(topic);
    }

    public void SetEnabled(bool on) => Write(on ? _mask & ~OffBit : _mask | OffBit);

    public void Reset()
    {
        Array.Clear(_shown, 0, _shown.Length);
        Array.Clear(_restUntil, 0, _restUntil.Length);
        _lesson = GuideLesson.None;
        _remaining = -1f;
        _quietUntil = 0d;
        _gap = false;
        Write(0);
    }

    public GuideLesson Step(in GuideFacts facts, double now, in GuideSettings settings)
    {
        float dt = (float)Math.Min(Math.Max(now - _last, 0d), 1d);
        _last = now;
        if (facts.HasColony) Learn(GuideTopic.Colony);
        if (!Enabled || Finished) return Keep(GuideLesson.None, -1f);
        if (_gap)
        {
            _gap = false;
            _quietUntil = now + settings.GapSeconds;
        }
        if (now < _quietUntil) return Keep(GuideLesson.None, -1f);

        int learned = _mask & GuideRule.AllMask;
        int closed = learned | facts.HiddenTopics;
        for (int i = 0; i < _restUntil.Length; i++)
            if (now < _restUntil[i]) closed |= 1 << i;

        GuideLesson lesson = GuideRule.Select(in facts, closed, learned, settings.PickUpRange);
        if (lesson == GuideLesson.None) return Keep(lesson, -1f);

        int topic = (int)GuideRule.TopicOf(lesson);
        float remaining = GuideRule.Remaining(lesson, in facts);
        bool same = lesson == _lesson && remaining >= 0f && _remaining >= 0f;
        // A stay that began again without leaving the nest did not lead to a colony: there is no room in it now.
        bool failed = same && lesson == GuideLesson.JoinNest && remaining > _remaining + 1f;
        // The player is on the way: that time does not count against the lesson.
        if (!(same && remaining < _remaining)) _shown[topic] += dt;
        if (!failed && _shown[topic] < settings.ShowSeconds) return Keep(lesson, remaining);

        _shown[topic] = 0f;
        _restUntil[topic] = now + settings.RestSeconds;
        return Keep(GuideLesson.None, -1f);
    }

    private GuideLesson Keep(GuideLesson lesson, float remaining)
    {
        _lesson = lesson;
        _remaining = remaining;
        return lesson;
    }

    private void Write(int mask)
    {
        if (mask == _mask) return;
        _mask = mask;
        _store?.Save(mask);
    }
}
