using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public sealed class RiveSchedule
    {
        public string FileName { get; internal set; }
        public int IntervalMs { get; internal set; }
        public int Runs { get; internal set; }
        public int Skipped { get; internal set; }
        internal object[] Args;
        internal CancellationTokenSource Source;
    }

    public partial class RiveRuntime
    {
        public const int MaxSchedules = 8;
        public const int MinScheduleIntervalMs = 250;
        public const int MaxScheduleIntervalMs = 3600000;

        private readonly List<RiveSchedule> _schedules = new();

        public IReadOnlyList<RiveSchedule> Schedules => _schedules;
        public int ActiveRuns => _activeRuns;

        // Every run gets its own budget; the program is looked up by name, so a saved edit takes effect on the next run.
        public string StartSchedule(string fileName, int intervalMs, int[] args, Action<string, string> onFailed)
        {
            if (_disposed) return "Script runtime is disposed";
            if (intervalMs < MinScheduleIntervalMs || intervalMs > MaxScheduleIntervalMs)
                return $"Interval must be {MinScheduleIntervalMs}..{MaxScheduleIntervalMs} ms";
            if (!IsFileLoaded(fileName)) return $"File {fileName} not found";

            StopSchedule(fileName);
            if (_schedules.Count >= MaxSchedules) return $"Too many schedules (max {MaxSchedules})";

            var values = new object[args.Length];
            for (int i = 0; i < args.Length; i++) values[i] = args[i];

            var schedule = new RiveSchedule
            {
                FileName = fileName,
                IntervalMs = intervalMs,
                Args = values,
                Source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token)
            };
            _schedules.Add(schedule);
            RunScheduleAsync(schedule, onFailed).Forget();
            return null;
        }

        public bool StopSchedule(string fileName)
        {
            for (int i = 0; i < _schedules.Count; i++)
            {
                var schedule = _schedules[i];
                if (schedule.FileName != fileName) continue;

                _schedules.RemoveAt(i);
                Cancel(schedule.Source);
                return true;
            }
            return false;
        }

        private async UniTaskVoid RunScheduleAsync(RiveSchedule schedule, Action<string, string> onFailed)
        {
            var token = schedule.Source.Token;
            string error = null;

            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (_activeRuns < MaxConcurrentRuns)
                    {
                        var result = await RunScriptAsync(schedule.FileName, null, schedule.Args, token);
                        if (token.IsCancellationRequested) break;

                        if (!result.Success)
                        {
                            error = result.ErrorMessage;
                            break;
                        }
                        schedule.Runs++;
                    }
                    else schedule.Skipped++;

                    await UniTask.Delay(schedule.IntervalMs, cancellationToken: token, cancelImmediately: true);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _schedules.Remove(schedule);
                if (!token.IsCancellationRequested) schedule.Source.Dispose();
            }

            if (error != null) onFailed?.Invoke(schedule.FileName, error);
        }
    }
}
