using System;
using UnityEngine;

using TheRavine.EntityControl;
using TheRavine.Events;

namespace TheRavine.Base
{
    [Serializable]
    public sealed class RiveEventSettings
    {
        [Min(0.05f)] public float pollSeconds = 0.25f;
        [Range(0f, 1f)] public float stormFrom = 0.5f;
        [Range(0f, 1f)] public float stormUntil = 0.25f;
        [Range(0f, 1f)] public float rainFrom = 0.2f;
        [Range(0f, 1f)] public float rainUntil = 0.05f;
        [Range(0f, 1f)] public float weakFrom = 0.3f;
        [Range(0f, 1f)] public float weakUntil = 0.4f;
    }

    // Events a script can answer: what begins at the player's own place or in the player's own body.
    // On entering a world the states that already hold count as beginning.
    public sealed class RiveWorldEvents : IDisposable
    {
        private readonly RiveRuntime _runtime;
        private readonly RiveEventSettings _settings;
        private readonly Action<string, string> _onFailed;
        private PlayerEntity _player;
        private bool _entered;
        private EventBus _bus;
        private bool _wounded;
        private bool _died;
        private float _nextPoll;

        public RiveWorldEvents(RiveRuntime runtime, RiveEventSettings settings, Action<string, string> onFailed)
        {
            _runtime = runtime;
            _settings = settings;
            _onFailed = onFailed;

            Define("start", "вход в мир", _ => true);
            Define("day", "наступил день", _ => !IsNight());
            Define("night", "наступила ночь", _ => IsNight());
            Define("winter", "началась зима", _ => SeasonClock.IsWinter((float)SimulationClock.TimeD));
            Define("rain", "над игроком пошёл дождь", on => RiveWorldSensors.WeatherHere((w, p) => w.RainAt(p)) >= (on ? _settings.rainUntil : _settings.rainFrom));
            Define("storm", "над игроком собралась гроза", on => RiveWorldSensors.WeatherHere((w, p) => w.ChargeAt(p)) >= (on ? _settings.stormUntil : _settings.stormFrom));
            Define("fire", "рядом появился огонь", _ => RiveWorldSensors.FireDistance() >= 0);
            Define("hungry", "тело голодает", _ => (RiveBodySensors.Cues() & AmbientCues.Hungry) != 0);
            Define("cold", "тело мёрзнет", _ => (RiveBodySensors.Cues() & AmbientCues.Cold) != 0);
            Define("sick", "тело заболело", _ => RiveBodySensors.IsSick());
            Define("weak", "здоровья осталось мало", on => RiveBodySensors.TryVitals(out float health, out _) && health < (on ? _settings.weakUntil : _settings.weakFrom));
            runtime.DefineEvent("wound", "тело получило удар или ожог");
            runtime.DefineEvent("death", "тело умерло, игрок в новом теле");

            ServiceLocator.Players.PlayerRegistered += Bind;
            ServiceLocator.Players.PlayerUnregistered += Unbind;
            foreach (var player in ServiceLocator.Players.GetAllPlayers()) Bind(player);
        }

        public void Tick()
        {
            // The bus calls in the middle of the body's own update, so the scripts wait for this point.
            if (_wounded)
            {
                _wounded = false;
                _runtime.RaiseEvent("wound", _onFailed);
            }
            if (_died)
            {
                _died = false;
                _runtime.RaiseEvent("death", _onFailed);
            }

            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + _settings.pollSeconds;
            _runtime.PollEvents(_onFailed);
        }

        private void Define(string name, string description, Func<bool, bool> holds)
        {
            _runtime.DefineEvent(name, description, on => InWorld() && holds(on));
        }

        // A menu suspends the control of a body that is already in the world, so only its first activation counts.
        private bool InWorld()
        {
            if (_player == null || _player.IsDisposed) return false;
            return _entered |= _player.ControlMode != PlayerControlMode.Suspended;
        }

        private static bool IsNight() => CreatureCore.IsNightPhase(WorldDayPhase.Value, in SimulationRules.Frame);

        private void Bind(AEntity player)
        {
            if (!WorldAuthority.TryGetLocalClientId(out ulong id) || player.GetEntityComponent<MainComponent>()?.GetClientID() != id) return;
            Release();
            _player = player as PlayerEntity;
            _bus = player.GetEntityComponent<EventBusComponent>().EventBus;
            _bus.Subscribe<OwnerDamagedEvent>(OnDamaged);
            _bus.Subscribe<BodyChangedEvent>(OnBodyChanged);
        }

        private void Unbind(AEntity player)
        {
            if (_player == player) Release();
        }

        private void Release()
        {
            _bus?.Unsubscribe<OwnerDamagedEvent>(OnDamaged);
            _bus?.Unsubscribe<BodyChangedEvent>(OnBodyChanged);
            _bus = null;
            _player = null;
            _entered = false;
            _wounded = false;
            _died = false;
        }

        private void OnDamaged(AEntity entity, OwnerDamagedEvent e) => _wounded = true;

        private void OnBodyChanged(AEntity entity, BodyChangedEvent e) => _died = true;

        public void Dispose()
        {
            ServiceLocator.Players.PlayerRegistered -= Bind;
            ServiceLocator.Players.PlayerUnregistered -= Unbind;
            Release();
        }
    }
}
