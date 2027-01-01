using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public sealed class RiveEvent
    {
        public string Name { get; internal set; }
        public string Description { get; internal set; }
        internal Func<bool, bool> Holds;
        internal bool Holding;
    }

    public sealed class RiveHandler
    {
        public string EventName { get; internal set; }
        public string FileName { get; internal set; }
        public int[] Args { get; internal set; }
        public int Runs { get; internal set; }
        public int Skipped { get; internal set; }
        internal bool Running;
        internal long LastStart;
    }

    public partial class RiveRuntime
    {
        public const int MaxHandlers = 16;
        public const int MinHandlerGapMs = 1000;

        private readonly List<RiveEvent> _events = new();
        private readonly List<RiveHandler> _handlers = new();
        private bool _eventsPrimed;

        public IReadOnlyList<RiveEvent> Events => _events;
        public IReadOnlyList<RiveHandler> Handlers => _handlers;

        // "holds" gets the previous answer, so a state can have different thresholds for its beginning and its end.
        // An event without it is raised by RaiseEvent only.
        public void DefineEvent(string name, string description, Func<bool, bool> holds = null)
        {
            _events.Add(new RiveEvent { Name = name, Description = description, Holds = holds });
        }

        // The script is looked up by name when the event happens, so it may be loaded or saved later.
        public string AddHandler(string eventName, string fileName, int[] args)
        {
            if (_events.Find(e => e.Name == eventName) == null) return $"Event '{eventName}' not found";
            if (args.Length > RiveParser.MaxCallArguments) return $"More than {RiveParser.MaxCallArguments} arguments";

            var handler = _handlers.Find(h => h.EventName == eventName && h.FileName == fileName);
            if (handler == null)
            {
                if (_handlers.Count >= MaxHandlers) return $"Too many event handlers (max {MaxHandlers})";
                handler = new RiveHandler { EventName = eventName, FileName = fileName };
                _handlers.Add(handler);
            }
            handler.Args = args;
            return null;
        }

        // A null name matches every handler.
        public int RemoveHandlers(string eventName, string fileName)
        {
            return _handlers.RemoveAll(h => (eventName == null || h.EventName == eventName) && (fileName == null || h.FileName == fileName));
        }

        // Raises the events whose state began since the last call. The first call only remembers the states.
        public void PollEvents(Action<string, string> onFailed)
        {
            if (_disposed || _handlers.Count == 0)
            {
                _eventsPrimed = false;
                return;
            }

            bool primed = _eventsPrimed;
            _eventsPrimed = true;
            for (int i = 0; i < _events.Count; i++)
            {
                var e = _events[i];
                if (e.Holds == null) continue;

                bool before = e.Holding;
                e.Holding = e.Holds(primed && before);
                if (primed && e.Holding && !before) RaiseEvent(e.Name, onFailed);
            }
        }

        public void RaiseEvent(string eventName, Action<string, string> onFailed)
        {
            if (_disposed) return;

            // A script may add or remove handlers while it runs.
            foreach (var handler in _handlers.FindAll(h => h.EventName == eventName))
                RunHandlerAsync(handler, onFailed).Forget();
        }

        private async UniTaskVoid RunHandlerAsync(RiveHandler handler, Action<string, string> onFailed)
        {
            long now = Stopwatch.GetTimestamp();
            bool tooSoon = handler.LastStart != 0 && now - handler.LastStart < Stopwatch.Frequency * MinHandlerGapMs / 1000;
            if (handler.Running || tooSoon || _activeRuns >= MaxConcurrentRuns)
            {
                handler.Skipped++;
                return;
            }

            var token = _lifetime.Token;
            var values = new object[handler.Args.Length];
            for (int i = 0; i < values.Length; i++) values[i] = handler.Args[i];

            handler.LastStart = now;
            handler.Running = true;
            ScriptResult result;
            try
            {
                result = await RunScriptAsync(handler.FileName, null, values, token);
            }
            finally
            {
                handler.Running = false;
            }

            if (token.IsCancellationRequested) return;
            handler.Runs++;
            if (!result.Success) onFailed?.Invoke(handler.FileName, result.ErrorMessage);
        }
    }
}
