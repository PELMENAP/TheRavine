using System;

public enum SlotPhase : byte
{
    Rest,
    // The last grid stands and its lines show one after another.
    Lines,
    // The reels turn and the server has not answered yet.
    Waiting,
    Settling,
    // A grid stands for a moment before the next free game.
    Standing,
}

// What a step changed, so the window draws only that.
[Flags]
public enum SlotEvent : byte
{
    None = 0,
    Reel = 1,
    Grid = 2,
    Line = 4,
    // The last grid stands: the outcome may be told.
    Stood = 8,
    NoAnswer = 16,
}

// The order of a spin on the screen, in seconds of the caller. It settles only on grids the server sent and holds no element.
public sealed class SlotSpin
{
    public const float AnswerSeconds = 5f;
    public const float ReelSeconds = 0.16f;
    public const float IconSeconds = 0.08f;
    public const float LineSeconds = 0.4f;
    // One free game: its reels and the rest of the time on which it stands.
    public const float FreeSeconds = 0.5f;
    public const float FreeReelSeconds = 0.06f;
    private const float FreeStandSeconds = FreeSeconds - FreeReelSeconds * SlotLaw.Reels;

    private readonly SlotSet _set;
    // The grid the reels rest on.
    private readonly byte[] _rest = new byte[SlotLaw.Cells];
    private readonly int[] _won = new int[SlotLaw.MaxLines];
    private readonly int[] _runs = new int[SlotLaw.MaxLines];
    private byte[] _grids = Array.Empty<byte>();
    private int _wonCount;
    private int _longest;
    private int _shown;
    private int _lines = 1;
    private double _since;
    private double _next;

    public SlotSpin(in SlotSet set)
    {
        _set = set;
        for (int cell = 0; cell < SlotLaw.Cells; cell++) _rest[cell] = Strip(cell / SlotLaw.Reels, cell % SlotLaw.Reels, 0);
    }

    public SlotPhase Phase { get; private set; }
    // 0 for the grid that was paid for, then the free games.
    public int Game { get; private set; }
    public int Games { get; private set; }
    // Reels of the grid that stand.
    public int Settled { get; private set; } = SlotLaw.Reels;
    // The winning line drawn now, below zero for none, and its cells from the left.
    public int Line { get; private set; } = -1;
    public int Run => Line >= 0 ? _runs[Line] : 0;

    public bool IsTurning => Phase >= SlotPhase.Waiting;

    public bool Begin(double now, int lines)
    {
        if (IsTurning) return false;
        _lines = Math.Clamp(lines, 1, SlotLaw.MaxLines);
        _since = now;
        Phase = SlotPhase.Waiting;
        Game = 0;
        Settled = 0;
        Line = -1;
        return true;
    }

    // An answer that comes after the reels gave up is shown at once: its money has moved.
    public SlotEvent Answer(double now, byte[] grids)
    {
        if (grids == null || grids.Length < SlotLaw.Cells) return Stop();
        bool late = Phase != SlotPhase.Waiting;
        _grids = grids;
        Games = grids.Length / SlotLaw.Cells;
        Game = 0;
        Settled = 0;
        Line = -1;
        Phase = SlotPhase.Settling;
        _next = now + ReelSeconds;
        return late ? SlotEvent.Grid | Skip() : SlotEvent.None;
    }

    // Back to the grid the reels rested on: a refusal, or the window closes.
    public SlotEvent Stop()
    {
        if (!IsTurning) return SlotEvent.None;
        Phase = SlotPhase.Rest;
        Settled = SlotLaw.Reels;
        Line = -1;
        return SlotEvent.Grid | SlotEvent.Line;
    }

    // Shows the end at once. Without an answer there is no end to show.
    public SlotEvent Skip()
    {
        if (Phase is SlotPhase.Rest or SlotPhase.Waiting) return SlotEvent.None;
        SlotEvent changed = SlotEvent.Line;
        if (Phase != SlotPhase.Lines)
        {
            Game = Games - 1;
            Settled = SlotLaw.Reels;
            changed |= SlotEvent.Grid | StandLast();
        }
        Phase = SlotPhase.Rest;
        Line = _longest;
        return changed;
    }

    public SlotEvent Step(double now)
    {
        if (Phase == SlotPhase.Rest) return SlotEvent.None;
        if (Phase == SlotPhase.Waiting) return now - _since >= AnswerSeconds ? Stop() | SlotEvent.NoAnswer : SlotEvent.None;
        SlotEvent changed = SlotEvent.None;
        while (Phase != SlotPhase.Rest && now >= _next) changed |= Advance();
        return changed;
    }

    // The symbol to draw in a cell; the icons of a reel that turns change every IconSeconds.
    public int SymbolAt(int cell, double now)
    {
        int row = cell / SlotLaw.Reels, reel = cell % SlotLaw.Reels;
        if (!IsTurning) return _rest[cell];
        return reel < Settled ? _grids[Game * SlotLaw.Cells + cell] : Strip(row, reel, (long)((now - _since) / IconSeconds));
    }

    private SlotEvent Advance()
    {
        switch (Phase)
        {
            case SlotPhase.Settling:
                if (++Settled < SlotLaw.Reels)
                {
                    _next += Game == 0 ? ReelSeconds : FreeReelSeconds;
                    return SlotEvent.Reel;
                }
                if (Game + 1 == Games) return SlotEvent.Reel | SlotEvent.Line | StandLast();
                Mark(Game);
                Line = _longest;
                Phase = SlotPhase.Standing;
                _next += Game == 0 ? FreeSeconds : FreeStandSeconds;
                return SlotEvent.Reel | SlotEvent.Line;
            case SlotPhase.Standing:
                Game++;
                Settled = 0;
                Line = -1;
                Phase = SlotPhase.Settling;
                _next += FreeReelSeconds;
                return SlotEvent.Grid | SlotEvent.Line;
            default:
                if (++_shown < _wonCount)
                {
                    Line = _won[_shown];
                    _next += LineSeconds;
                    return SlotEvent.Line;
                }
                Phase = SlotPhase.Rest;
                Line = _longest;
                return SlotEvent.Line;
        }
    }

    private SlotEvent StandLast()
    {
        Mark(Game);
        Array.Copy(_grids, Game * SlotLaw.Cells, _rest, 0, SlotLaw.Cells);
        // A single line has nothing to take turns with.
        Phase = _wonCount > 1 ? SlotPhase.Lines : SlotPhase.Rest;
        Line = _wonCount > 1 ? _won[0] : _longest;
        _shown = 0;
        _next += LineSeconds;
        return SlotEvent.Stood;
    }

    // The lines of a grid that pay, by the law the server pays by. The longest one pays the most among equals.
    private void Mark(int game)
    {
        ReadOnlySpan<byte> grid = _grids.AsSpan(game * SlotLaw.Cells, SlotLaw.Cells);
        _wonCount = 0;
        _longest = -1;
        int best = 0;
        for (int line = 0; line < _lines; line++)
        {
            int pay = SlotLaw.LinePay(grid, line, _set.Symbols, out int run);
            _runs[line] = run;
            if (pay <= 0) continue;
            _won[_wonCount++] = line;
            if (_longest >= 0 && (run < _runs[_longest] || run == _runs[_longest] && pay <= best)) continue;
            _longest = line;
            best = pay;
        }
    }

    // The drawn reel: every symbol once, falling by one row a turn. It says nothing about the outcome.
    private static byte Strip(int row, int reel, long turn)
        => (byte)((((row - turn) * 3 + reel * 5) % SlotLaw.Symbols + SlotLaw.Symbols) % SlotLaw.Symbols);
}
