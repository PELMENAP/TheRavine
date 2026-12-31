using System;
using UnityEngine;

namespace TheRavine.UI.Hints
{
    // Only unused letter keys, so a change cannot also trigger a gameplay action.
    public static class LawsKey
    {
        private const string Preference = "ravine.key.Laws";
        public static readonly string[] Keys = { "O", "V", "X" };
        public static int Index => Mathf.Clamp(PlayerPrefs.GetInt(Preference, 0), 0, Keys.Length - 1);
        public static string Name => Keys[Index];
        public static event Action Changed;

        public static void Apply(int index)
        {
            if ((uint)index >= Keys.Length || Index == index) return;
            PlayerPrefs.SetInt(Preference, index);
            KeyHints.All[(int)HintAction.Laws] = new KeyHint(HintAction.Laws, HintGroup.Windows,
                Loc.Get("laws.title"), Name, null, nameof(ControlHintsLauncher));
            Changed?.Invoke();
        }
    }
}
