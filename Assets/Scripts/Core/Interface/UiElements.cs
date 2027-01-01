using System;
using UnityEngine;

namespace TheRavine.Base
{
    // Every window, indicator and kind of music the player can switch on its own. The names are the keys of the store: rename none, add at the end.
    public enum UiElement : byte
    {
        BodyWindow,
        SkillsWindow,
        ColonyWindow,
        ExchangeWindow,
        ChronicleWindow,
        EventsWindow,
        StrikeRecovery,
        BlockRecovery,
        DodgeRecovery,
        DamageNumbers,
        FightLines,
        HealthLine,
        EnergyLine,
        ColdLine,
        BodyCue,
        ColonyNeeds,
        MiningBar,
        CraftReadout,
        StrikeCharge,
        MusicSound,
        RadioSound,
        BraamSound,
        SlotWindow,
        JumpCharge,
        SprintStamina,
        LawsWindow,
        WeatherIndicator,
        Count,
    }

    // Where a sign of the fight shows: above the hotbar, at the body, or both.
    [Flags]
    public enum UiPlace : byte
    {
        Screen = 1,
        Body = 2,
        Both = Screen | Body,
    }

    // The choice of the player for one element.
    public readonly struct UiLook : IEquatable<UiLook>
    {
        private static readonly float[] Scales = { 0.85f, 1f, 1.25f };
        private static readonly float[] Opacities = { 1f, 0.75f, 0.5f };

        public readonly bool Shown;
        public readonly byte Size;
        public readonly byte Fade;
        public readonly UiPlace Place;

        public UiLook(bool shown, int size, int fade, UiPlace place)
        {
            Shown = shown;
            Size = (byte)Math.Clamp(size, 0, Scales.Length - 1);
            Fade = (byte)Math.Clamp(fade, 0, Opacities.Length - 1);
            Place = place is UiPlace.Screen or UiPlace.Body ? place : UiPlace.Both;
        }

        public float Scale => Scales[Size];
        public float Opacity => Opacities[Fade];

        public UiLook Toggled() => new(!Shown, Size, Fade, Place);
        public UiLook NextSize() => new(Shown, (Size + 1) % Scales.Length, Fade, Place);
        public UiLook NextFade() => new(Shown, Size, (Fade + 1) % Opacities.Length, Place);
        public UiLook NextPlace() => new(Shown, Size, Fade, Place == UiPlace.Both ? UiPlace.Screen : Place + 1);

        public int Pack() => (Shown ? 1 : 0) | Size << 1 | Fade << 3 | (int)Place << 5;
        public static UiLook Unpack(int packed) => new((packed & 1) != 0, packed >> 1 & 3, packed >> 3 & 3, (UiPlace)(packed >> 5 & 3));

        public bool Equals(UiLook other) => Pack() == other.Pack();
        public override bool Equals(object other) => other is UiLook look && Equals(look);
        public override int GetHashCode() => Pack();
    }

    public interface IIntStore
    {
        int Load(string key, int fallback);
        void Save(string key, int value);
    }

    public sealed class PlayerPrefsIntStore : IIntStore
    {
        public static readonly PlayerPrefsIntStore Instance = new();
        private PlayerPrefsIntStore() { }

        public int Load(string key, int fallback) => PlayerPrefs.GetInt(key, fallback);

        public void Save(string key, int value)
        {
            PlayerPrefs.SetInt(key, value);
            PlayerPrefs.Save();
        }
    }

    // What the player chose to see and what is available at all. An element is on when both agree;
    // the choice is kept while an element is not available.
    public sealed class UiElementState
    {
        public const string PrefPrefix = "ravine.ui.";
        public const int Count = (int)UiElement.Count;

        private readonly IIntStore _store;
        private readonly UiLook[] _looks = new UiLook[Count];
        private int _withheld;

        // Grows with every change, so a view compares one number.
        public int Revision { get; private set; }

        public UiElementState(IIntStore store)
        {
            _store = store;
            for (int i = 0; i < Count; i++)
            {
                int packed = store != null ? store.Load(Key((UiElement)i), -1) : -1;
                _looks[i] = packed >= 0 ? UiLook.Unpack(packed) : Default((UiElement)i);
            }
        }

        public static UiLook Default(UiElement element)
            => new(true, 1, 0, element switch
            {
                UiElement.BlockRecovery or UiElement.DodgeRecovery => UiPlace.Screen,
                _ => UiPlace.Both,
            });

        public static string Key(UiElement element) => PrefPrefix + element;

        public UiLook Look(UiElement element) => _looks[(int)element];

        public bool IsAvailable(UiElement element) => (_withheld & 1 << (int)element) == 0;

        public bool IsOn(UiElement element) => IsAvailable(element) && _looks[(int)element].Shown;

        public bool IsOn(UiElement element, UiPlace place) => IsOn(element) && (_looks[(int)element].Place & place) != 0;

        public void Choose(UiElement element, UiLook look)
        {
            if (_looks[(int)element].Equals(look)) return;
            _looks[(int)element] = look;
            _store?.Save(Key(element), look.Pack());
            Revision++;
        }

        // The entrance for whatever grants an element, such as a carried thing. Everything is available until it is withheld.
        public void SetAvailable(UiElement element, bool available)
        {
            if (IsAvailable(element) == available) return;
            _withheld ^= 1 << (int)element;
            Revision++;
        }

        public void Reset()
        {
            for (int i = 0; i < Count; i++) Choose((UiElement)i, Default((UiElement)i));
        }
    }

    public static class UiElements
    {
        private static UiElementState state;

        public static UiElementState State => state ??= new UiElementState(PlayerPrefsIntStore.Instance);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Clear() => state = null;
    }
}
