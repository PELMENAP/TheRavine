using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TheRavine.Base
{
    // Orders the writes of one stored value across owners that replace each other (the global settings controller is recreated
    // when the scene services are rebuilt). An accepted edit gets a ticket in acceptance order. Writes run one at a time; a
    // write whose ticket is older than one already stored is not run, so a delayed write of an old owner can never replace a
    // newer selection. A loader waits until every accepted write has finished before it reads the stored value.
    public sealed class SettingsWriteSequencer
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly List<TaskCompletionSource<bool>> _waiters = new();
        private readonly object _lock = new();
        private long _next, _stored;
        private int _pending;

        public int Pending => _pending;

        // The newest ticket whose value is stored.
        public long StoredTicket
        {
            get { lock (_lock) return _stored; }
        }

        // Orders an edit without queueing a write: the write of an edit that is saved later (a slider released after a
        // debounce) keeps the place the edit was accepted in, and an edit that is never saved holds nobody up.
        public long Stamp()
        {
            lock (_lock) return ++_next;
        }

        // Queues the write of a stamped edit.
        public Task<bool> WriteStampedAsync(long ticket, Func<Task<bool>> write)
        {
            lock (_lock) _pending++;
            return WriteAsync(ticket, write);
        }

        // Main thread, at the moment the edit is accepted.
        public long Accept()
        {
            lock (_lock)
            {
                _pending++;
                return ++_next;
            }
        }

        // write returns true when it stored the value and false when it chose not to (a newer edit of the same owner follows).
        // The result is true when this ticket's value, or a newer one, is stored.
        public async Task<bool> WriteAsync(long ticket, Func<Task<bool>> write)
        {
            try
            {
                await _gate.WaitAsync().ConfigureAwait(true);
                try
                {
                    if (ticket <= _stored) return true;
                    if (!await write().ConfigureAwait(true)) return false;
                    _stored = ticket;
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
