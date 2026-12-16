using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    public enum LaunchKind { Host, Server, Client, Test }

    // What the game scene does with the network when it asks for it: run the menu's request, leave the network alone, or fall back
    // to a local host for a launch that did not come from the network menu (single player).
    public enum LaunchStep { Nothing, RunAttempt, HostFallback }

    // One menu request to start a network session. Cancellation belongs to the attempt and not to the manager that created it, so a
    // continuation that wakes up late (fade, scene activation, challenge retry) reads the flag of its own attempt and is never
    // revived by a newer one.
    public sealed class LaunchAttempt
    {
        private readonly Func<bool> _start;
        private readonly UniTaskCompletionSource<bool> completion = new();
        public UniTask<bool> Started => completion.Task;

        public LaunchAttempt(LaunchKind kind, Func<bool> start)
        {
            Kind = kind;
            _start = start ?? throw new ArgumentNullException(nameof(start));
        }

        public LaunchKind Kind { get; }
        public bool Cancelled { get; private set; }
        public bool? Result { get; private set; }
        public Exception Failure { get; private set; }

        public void Cancel()
        {
            Cancelled = true;
            completion.TrySetResult(false);
        }

        // Runs the start at most once; a cancelled or finished attempt starts nothing.
        public bool TryStart()
        {
            if (Cancelled || Result.HasValue) return false;
            Result = false; // A synchronous callback from the transport must not start this attempt twice.
            try { Result = _start(); }
            catch (Exception ex)
            {
                Result = false;
                Failure = ex;
            }
            completion.TrySetResult(!Cancelled && Result == true);
            return true;
        }
    }

    // The single slot for the attempt in flight. The slot stays occupied by a cancelled attempt until its owner ends it, so the
    // game scene that comes up meanwhile finds a cancelled request and not an empty slot, which would start the local host.
    public static class LaunchGate
    {
        private static LaunchAttempt _current;
        private static LaunchAttempt _sceneAttempt;

        public static LaunchAttempt Current => _current;
        public static LaunchAttempt Owner => _current ?? _sceneAttempt;
        public static bool Busy => Owner != null;

        // Replica status is decided with the attempt: only a client request makes the session a replica.
        public static bool TryBegin(LaunchKind kind, Func<bool> start, out LaunchAttempt attempt)
        {
            if (Busy)
            {
                attempt = null;
                return false;
            }
            attempt = new LaunchAttempt(kind, start);
            _current = attempt;
            WorldAuthority.SetReplicaSession(kind == LaunchKind.Client);
            return true;
        }

        public static bool Cancel(LaunchAttempt attempt)
        {
            if (attempt == null || !ReferenceEquals(Owner, attempt)) return false;
            attempt.Cancel();
            return true;
        }

        public static LaunchStep Resolve(bool networkExists, bool listening)
        {
            if (_current != null) return _current.Cancelled || _current.Result.HasValue ? LaunchStep.Nothing : LaunchStep.RunAttempt;
            return _sceneAttempt == null && networkExists && !listening ? LaunchStep.HostFallback : LaunchStep.Nothing;
        }

        // Only the owner of the slot frees it. The replica flag ends with the attempt unless the game scene is alive: there it
        // belongs to the scene and ends with its teardown.
        public static bool End(LaunchAttempt attempt, bool inGameScene)
        {
            if (attempt == null || !ReferenceEquals(_current, attempt)) return false;
            _current = null;
            if (inGameScene) _sceneAttempt = attempt;
            else WorldAuthority.SetReplicaSession(false);
            return true;
        }

        public static bool ReleaseScene(LaunchAttempt attempt)
        {
            if (attempt == null || !ReferenceEquals(Owner, attempt)) return false;
            _current = null;
            _sceneAttempt = null;
            WorldAuthority.SetReplicaSession(false);
            attempt.Cancel();
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            var owner = Owner;
            _current = null;
            _sceneAttempt = null;
            WorldAuthority.SetReplicaSession(false);
            owner?.Cancel();
        }
    }
}
