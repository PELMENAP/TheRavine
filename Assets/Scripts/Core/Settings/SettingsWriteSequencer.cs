using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TheRavine.Base
{
    public sealed class SettingsWriteSequencer
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly List<TaskCompletionSource<bool>> _waiters = new();
        private readonly object _lock = new();
        private long _next, _stored;
        private int _pending;

        public int Pending { get { lock (_lock) return _pending; } }

        public long StoredTicket
        {
            get { lock (_lock) return _stored; }
        }

        public long Stamp()
        {
            lock (_lock) return ++_next;
        }

        public Task<bool> WriteStampedAsync(long ticket, Func<Task<bool>> write)
        {
            lock (_lock) _pending++;
            return WriteAsync(ticket, write);
        }

        // Main thread only, at the moment the edit is accepted.
        public long Accept()
        {
            lock (_lock)
            {
                _pending++;
                return ++_next;
            }
        }

        public async Task<bool> WriteAsync(long ticket, Func<Task<bool>> write)
        {
            try
            {
                await _gate.WaitAsync().ConfigureAwait(true);
                try
                {
                    if (ticket <= _stored) return true;
                    if (!await write().ConfigureAwait(true)) return false;
                    lock (_lock) _stored = ticket;
                    return true;
                }
                finally
                {
                    _gate.Release();
                }
            }
            finally
            {
                Complete();
            }
        }

        public async Task WhenIdleAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            TaskCompletionSource<bool> waiter;
            lock (_lock)
            {
                if (_pending == 0) return;
                waiter = new TaskCompletionSource<bool>();
                _waiters.Add(waiter);
            }
            using (ct.Register(() =>
            {
                lock (_lock) _waiters.Remove(waiter);
                waiter.TrySetCanceled(ct);
            }))
                await waiter.Task.ConfigureAwait(true);
        }

        private void Complete()
        {
            TaskCompletionSource<bool>[] release = null;
            lock (_lock)
            {
                if (--_pending > 0 || _waiters.Count == 0) return;
                release = _waiters.ToArray();
                _waiters.Clear();
            }
            foreach (var waiter in release) waiter.TrySetResult(true);
        }
    }
}
