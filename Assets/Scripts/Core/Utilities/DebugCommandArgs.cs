#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
#endif
