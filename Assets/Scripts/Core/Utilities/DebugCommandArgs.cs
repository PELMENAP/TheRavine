using System.Globalization;

namespace TheRavine.Base
{
    public enum DebugArgError : byte
    {
        None = 0,
        Missing = 1,
        NotNumber = 2,
        OutOfRange = 3,
        TooMany = 4,
        BadId = 5
    }

    public static class DebugCommandArgs
    {
        public const int MaxSpawn = 64;
        public const int MaxIdLength = 64;
        public const int MaxGiveParse = 1000000;
        public const float MaxCoordinate = 1000000f;

        public static DebugArgError ParseBounded(string text, int min, int max, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return DebugArgError.Missing;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return DebugArgError.NotNumber;
            if (parsed < min || parsed > max) return DebugArgError.OutOfRange;
            value = parsed;
            return DebugArgError.None;
        }

        public static DebugArgError ParseSpawn(string[] args, out int count)
        {
            count = 0;
            if (args == null || args.Length < 2) return DebugArgError.Missing;
            if (args.Length > 2) return DebugArgError.TooMany;
            return ParseBounded(args[1], 1, MaxSpawn, out count);
        }

        public static DebugArgError ParseGive(string[] args, out string itemId, out int amount)
        {
            itemId = null;
            amount = 1;
            if (args == null || args.Length < 2) return DebugArgError.Missing;
            if (args.Length > 3) return DebugArgError.TooMany;
            if (!IsValidId(args[1])) return DebugArgError.BadId;

            if (args.Length == 3)
            {
                DebugArgError error = ParseBounded(args[2], 1, MaxGiveParse, out amount);
                if (error != DebugArgError.None)
                {
                    amount = 1;
                    return error;
                }
            }

            itemId = args[1];
            return DebugArgError.None;
        }

        public static DebugArgError ParseFloat(string text, float min, float max, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(text)) return DebugArgError.Missing;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) || !float.IsFinite(parsed))
                return DebugArgError.NotNumber;
            if (parsed < min || parsed > max) return DebugArgError.OutOfRange;
            value = parsed;
            return DebugArgError.None;
        }

        // "12.5" is absolute, "~" is the current value, "~-20" is an offset from it.
        public static DebugArgError ParseCoordinate(string text, float current, out float value)
        {
            value = current;
            if (string.IsNullOrEmpty(text)) return DebugArgError.Missing;
            bool relative = text[0] == '~';
            if (relative && text.Length == 1) return DebugArgError.None;

            DebugArgError error = ParseFloat(relative ? text.Substring(1) : text, -MaxCoordinate, MaxCoordinate, out float parsed);
            if (error != DebugArgError.None) return error;

            float result = relative ? current + parsed : parsed;
            if (result < -MaxCoordinate || result > MaxCoordinate) return DebugArgError.OutOfRange;
            value = result;
            return DebugArgError.None;
        }

        // "~tp x z", "~tp x y z"; the older "~tp i x z" is still read.
        public static DebugArgError ParseTeleport(string[] args, float currentX, float currentY, float currentZ,
            out float x, out float? y, out float z)
        {
            x = currentX;
            y = null;
            z = currentZ;
            if (args == null) return DebugArgError.Missing;

            int first = args.Length > 1 && args[1] == "i" ? 2 : 1;
            int count = args.Length - first;
            if (count < 2) return DebugArgError.Missing;
            if (count > 3) return DebugArgError.TooMany;

            DebugArgError error = ParseCoordinate(args[first], currentX, out x);
            if (error != DebugArgError.None) return error;

            if (count == 3)
            {
                error = ParseCoordinate(args[first + 1], currentY, out float height);
                if (error != DebugArgError.None) return error;
                y = height;
            }
            return ParseCoordinate(args[args.Length - 1], currentZ, out z);
        }

        public static DebugArgError CheckStack(int amount, int stackLimit) =>
            amount < 1 || amount > stackLimit ? DebugArgError.OutOfRange : DebugArgError.None;

        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength) return false;
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) return false;
            }
            return true;
        }
    }
}
