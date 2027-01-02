using System.Runtime.InteropServices;
using UnityEngine;

namespace TheRavine.EntitySystem.AI.Colony
{
    // One byte in a snapshot. Zero leaves a wild or unaffiliated body unmarked.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public readonly struct ColonyPattern
    {
        public enum Motif : byte { Ring, Chevron, Stripes, Dots, Cross, Diamond }
        private const int Hues = 42;
        private const int Shapes = 6;
        public const int MaxCode = Hues * Shapes;

        public readonly Color32 Field;
        public readonly Color32 Ink;
        public readonly Motif Shape;

        public ColonyPattern(byte code)
        {
            if (code == 0 || code > MaxCode) { this = default; return; }
            int index = code - 1;
            float hue = (index / Shapes) / (float)Hues;
            Field = Color.HSVToRGB(hue, 0.81f, 0.39f);
            Ink = Color.HSVToRGB((hue + 0.5f) % 1f, 0.38f, 1f);
            Shape = (Motif)(index % Shapes);
        }

        // A permutation over the palette, so adjacent founding ids never collide.
        public static byte Founder(int id) => id <= 0 ? (byte)0 : (byte)(1 + (id - 1L) * 97 % MaxCode);

        public static byte Daughter(byte parent, int id)
        {
            if (parent == 0 || parent > MaxCode) return Founder(id);
            uint hash = unchecked((uint)id * 2654435761u);
            int step = (hash >> 31) == 0 ? 1 : -1;
            int hue = ((parent - 1) / Shapes + step * (1 + (int)((hash >> 29) & 1)) + Hues) % Hues;
            int shape = (parent - 1) % Shapes;
            if (((hash >> 26) & 3) == 0) shape = (shape + step + Shapes) % Shapes;
            return (byte)(1 + hue * Shapes + shape);
        }
    }
}
