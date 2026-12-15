using System;
using System.Linq;
using TMPro;

namespace TheRavine.Base
{
    public static class UISetupHelpers
    {
        public static void SetupQualityOptions(this TMP_Dropdown dropdown)
        {
            dropdown.ClearOptions();
            dropdown.AddOptions(GraphicsOptions.Labels.ToList());
        }
    }

    public static class CollectionHelpers
    {
        public static int IndexOf<T>(this T[] array, T value)
        {
            return Array.IndexOf(array, value);
        }
    }
}
