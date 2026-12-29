using System;
using System.Collections.Generic;
using Unity.Mathematics;

// What the lesson book reads of the living: where an account stands and what it can do.
public interface ILessonWorld
{
    int SkillCount { get; }
    // False when no living body answers for the account.
    bool TryPosition(int account, out float2 position);
    float Level(int account, int skill);
    bool CanLearn(int account, int skill);
    // Creatures around that could teach; returns how many were written.
    int Nearby(float2 position, float radius, int[] accounts);
}

public struct LessonOffer
{
    public int Teacher;
    public int Skill;
    public long Price;
}

public struct Lesson
{
    public int Id;
    public int Teacher;
    public int Student;
    public int Skill;
    // The level the extra experience stops at.
    public float Cap;
    public long Price;
    // What is still in escrow for the student.
    public long Held;
    public float Together;
    public double Expires;
    public bool Present;
}

// Paid lessons. A lesson gives no level: while the teacher is near, the student's own finished actions give extra experience in one
// skill, below the teacher's level. The price is released with the time spent together; the rest returns to the student.
// Offers hold no money, lessons are not saved; a creature's record of finished lessons is.
public sealed class LessonBook : IDealBook
{
    private const int Neighbors = 8;

    private readonly MoneyAccounts _accounts;
    private readonly SimulationRules _rules;
    private readonly LessonOffer[] _offers;
    private readonly Lesson[] _lessons;
    private readonly Dictionary<int, int> _records = new();
    private readonly int[] _near = new int[Neighbors];
    private int _offerCount;
    private int _count;
    private int _nextId;
    private int _cursor;
    private double _lastStep = double.NaN;

    public LessonBook(MoneyAccounts accounts, SimulationRules rules)
    {
        _accounts = accounts;
        _rules = rules;
        _offers = new LessonOffer[rules.LessonOfferCapacity];
        _lessons = new Lesson[rules.LessonCapacity];
    }

    public ILessonWorld World { get; set; }
    public int Count => _count;
    public ref readonly Lesson At(int i) => ref _lessons[i];
    public int OfferCount => _offerCount;
    public ref readonly LessonOffer OfferAt(int i) => ref _offers[i];
    // Lessons taught to the end since the world was loaded.
    public long Completed { get; private set; }

    public int RecordOf(int teacher) => _records.TryGetValue(teacher, out int done) ? done : 0;
    public float CapFor(float teacherLevel) => math.floor(teacherLevel) - _rules.LessonCapGap;

    // A creature asks the rule price, raised by its record; a player asks what it set; 0 when the teacher gives no such lesson.
    public long PriceOf(int teacher, int skill)
    {
        if (CodexAuthor.IsEntity(teacher))
            return (long)math.ceil(_rules.LessonPrice * (1d + _rules.LessonRecordBonus * math.min(RecordOf(teacher), _rules.LessonRecordCap)));

        int at = OfferIndex(teacher, skill);
        return at >= 0 ? _offers[at].Price : 0L;
    }

    public DealResult Offer(int teacher, int skill, long price)
    {
        if (!_rules.KnowledgeTradeEnabled) return DealResult.Closed;
        if (World == null) return DealResult.NotReady;
        if ((uint)skill >= (uint)World.SkillCount || price < 1 || price > _rules.LessonMaxPrice) return DealResult.BadRequest;
        if (!(CapFor(World.Level(teacher, skill)) >= 1f)) return DealResult.NotEligible;

        int at = OfferIndex(teacher, skill);
        if (at < 0)
        {
            if (_offerCount == _offers.Length) return DealResult.Full;
            at = _offerCount++;
        }
        _offers[at] = new LessonOffer { Teacher = teacher, Skill = skill, Price = price };
        return DealResult.Ok;
    }

    public DealResult Withdraw(int teacher, int skill)
    {
        int at = OfferIndex(teacher, skill);
        if (at < 0) return DealResult.NotFound;
        _offers[at] = _offers[--_offerCount];
        return DealResult.Ok;
    }

    public DealResult Buy(int student, int teacher, int skill, double now, out int id, out long price)
    {
        id = 0;
        price = 0;
        if (!_rules.KnowledgeTradeEnabled) return DealResult.Closed;
        if (World == null) return DealResult.NotReady;
        if ((uint)skill >= (uint)World.SkillCount) return DealResult.BadRequest;
        if (student == teacher) return DealResult.OwnDeal;
        if (LessonOf(student) >= 0 || _count == _lessons.Length) return DealResult.Full;
        price = PriceOf(teacher, skill);
        if (price <= 0 || !World.TryPosition(teacher, out float2 there)) return DealResult.NotFound;
        if (!World.TryPosition(student, out float2 here)) return DealResult.NotReady;
        if (math.distance(here, there) > _rules.LessonRadius) return DealResult.TooFar;

        float cap = CapFor(World.Level(teacher, skill));
        if (!(World.Level(student, skill) < cap) || !World.CanLearn(student, skill)) return DealResult.NotEligible;
        if (_accounts.TryTransfer(student, MoneyAccounts.Escrow, price, MoneyReason.Escrow) != MoneyResult.Ok) return DealResult.NoMoney;

        id = ++_nextId;
        _lessons[_count++] = new Lesson
        {
            Id = id, Teacher = teacher, Student = student, Skill = skill, Cap = cap, Price = price, Held = price,
            Expires = now + _rules.LessonExpirySeconds, Present = true,
        };
        return DealResult.Ok;
    }

    // The skill the student's actions are taught in right now.
    public bool TryBonus(int student, out int skill, out float cap)
    {
        int at = LessonOf(student);
        skill = at >= 0 ? _lessons[at].Skill : 0;
        cap = at >= 0 ? _lessons[at].Cap : 0f;
        return at >= 0 && _lessons[at].Present;
    }

    public void Step(double now)
    {
        float dt = double.IsNaN(_lastStep) ? 0f : (float)math.max(now - _lastStep, 0d);
        _lastStep = now;
        if (World == null) return;

        float duration = _rules.LessonSeconds;
        for (int i = _count - 1; i >= 0; i--)
        {
            ref var lesson = ref _lessons[i];
            bool near = World.TryPosition(lesson.Teacher, out float2 there) && World.TryPosition(lesson.Student, out float2 here) &&
                math.distance(here, there) <= _rules.LessonRadius;
            // Time counts only between two steps that both found them together.
            if (near && lesson.Present) lesson.Together += dt;
            lesson.Present = near;

            long due = lesson.Together >= duration ? lesson.Price : (long)(lesson.Price * (double)(lesson.Together / duration));
            long pay = math.min(due - (lesson.Price - lesson.Held), lesson.Held);
            if (pay > 0 && _accounts.TryTransfer(MoneyAccounts.Escrow, lesson.Teacher, pay, MoneyReason.Lesson) == MoneyResult.Ok)
                lesson.Held -= pay;

            if (lesson.Together >= duration)
            {
                if (CodexAuthor.IsEntity(lesson.Teacher)) _records[lesson.Teacher] = RecordOf(lesson.Teacher) + 1;
                Completed++;
                End(i);
            }
            else if (now >= lesson.Expires) End(i);
        }
    }

    // A creature with money buys the lesson with the largest gap it can afford and learn; a few creatures look each step.
    public void Seek(double now)
    {
        if (!_rules.KnowledgeTradeEnabled || World == null || _count == _lessons.Length) return;
        int rows = _accounts.Count, searched = 0;
        for (int step = 0; step < math.min(rows, _rules.LessonScanPerStep) && searched < _rules.LessonSearchesPerStep; step++)
        {
            _cursor = _cursor + 1 < rows ? _cursor + 1 : 0;
            int student = _accounts.IdAt(_cursor);
            long money = _accounts.BalanceAt(_cursor);
            if (!CodexAuthor.IsEntity(student) || money < _rules.LessonPrice || LessonOf(student) >= 0) continue;
            searched++;
            BuyBest(student, money, now);
            if (_count == _lessons.Length) return;
        }
    }

    public bool BuyBest(int student, long money, double now)
    {
        if (!World.TryPosition(student, out float2 here)) return false;
        int teacher = 0, skill = -1;
        float best = 0f;

        int found = World.Nearby(here, _rules.LessonRadius, _near);
        for (int i = 0; i < found; i++)
            for (int k = 0; k < World.SkillCount; k++)
                Weigh(student, _near[i], k, money, ref best, ref teacher, ref skill);
        for (int i = 0; i < _offerCount; i++)
            if (World.TryPosition(_offers[i].Teacher, out float2 there) && math.distance(here, there) <= _rules.LessonRadius)
                Weigh(student, _offers[i].Teacher, _offers[i].Skill, money, ref best, ref teacher, ref skill);

        return skill >= 0 && Buy(student, teacher, skill, now, out _, out _) == DealResult.Ok;
    }

    public long Refundable(int account)
    {
        long sum = 0;
        for (int i = 0; i < _count; i++)
            if (_lessons[i].Student == account) sum += _lessons[i].Held;
        return sum;
    }

    public void Close(int account)
    {
        for (int i = _count - 1; i >= 0; i--)
            if (_lessons[i].Student == account || _lessons[i].Teacher == account) End(i);
        for (int i = _offerCount - 1; i >= 0; i--)
            if (_offers[i].Teacher == account) _offers[i] = _offers[--_offerCount];
    }

    // The record of a creature that no longer lives.
    public void Forget(int account) => _records.Remove(account);

    public void CaptureRecords(out int[] teachers, out int[] counts)
    {
        teachers = new int[_records.Count];
        counts = new int[_records.Count];
        int i = 0;
        foreach (var record in _records)
        {
            teachers[i] = record.Key;
            counts[i++] = record.Value;
        }
    }

    public bool RestoreRecords(int[] teachers, int[] counts)
    {
        _records.Clear();
        if (teachers == null && counts == null) return true;
        if (teachers == null || counts == null || teachers.Length != counts.Length) return false;
        for (int i = 0; i < teachers.Length; i++)
            if (!CodexAuthor.IsEntity(teachers[i]) || counts[i] < 0 || !_records.TryAdd(teachers[i], counts[i]))
            {
                _records.Clear();
                return false;
            }
        return true;
    }

    private void Weigh(int student, int teacher, int skill, long money, ref float best, ref int bestTeacher, ref int bestSkill)
    {
        if (teacher == student) return;
        long price = PriceOf(teacher, skill);
        if (price <= 0 || price > money) return;
        float gap = CapFor(World.Level(teacher, skill)) - World.Level(student, skill);
        if (!(gap > best) || !World.CanLearn(student, skill)) return;
        best = gap;
        bestTeacher = teacher;
        bestSkill = skill;
    }

    private int LessonOf(int student)
    {
        for (int i = 0; i < _count; i++)
            if (_lessons[i].Student == student) return i;
        return -1;
    }

    private int OfferIndex(int teacher, int skill)
    {
        for (int i = 0; i < _offerCount; i++)
            if (_offers[i].Teacher == teacher && _offers[i].Skill == skill) return i;
        return -1;
    }

    private void End(int i)
    {
        _accounts.TryTransfer(MoneyAccounts.Escrow, _lessons[i].Student, _lessons[i].Held, MoneyReason.Refund);
        _lessons[i] = _lessons[--_count];
        _lessons[_count] = default;
    }
}

// The extra experience a lesson adds to a finished action of its student, for agents and players by one formula.
public static class LessonXp
{
    public static void Apply(LessonBook book, int student, SkillGraphStore store, int index, int action, float now,
        SkillGraphTopology topology, SkillAtlas atlas, in SimulationRules.RulesFrame rules)
    {
        if (book == null || book.Count == 0 || !book.TryBonus(student, out int skill, out float cap) ||
            !atlas.TryGetXpRange(action, out int start, out int length)) return;

        for (int i = 0; i < length; i++)
        {
            ref readonly var source = ref atlas.XpSourceAt(start + i);
            if (source.Skill != skill || !store.CanLearn(index, skill, topology) || store.Level(index, skill) >= cap) continue;
            float gain = SkillGraphXp.Aptitude(store, index, topology, atlas);
            store.AddXp(index, skill, source.Xp * rules.LessonXpBonus * gain, now, topology, atlas, in rules, cap);
            SkillGraphXp.Award(store, index, (int)SkillEvent.Lesson, now, topology, atlas, in rules);
        }
    }
}
