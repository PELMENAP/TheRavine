using System;
using System.Linq;
using UnityEngine.UIElements;

namespace TheRavine.Base
{
    public static class UISetupHelpers
    {
        public static void SetupQualityOptions(this DropdownField dropdown)
        {
            dropdown.choices = GraphicsOptions.Labels.ToList();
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
