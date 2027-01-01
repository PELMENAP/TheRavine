using System;
using System.Collections.Generic;

namespace TheRavine.Base
{
    public sealed class CommandHistory
    {
        public const int Capacity = 64;

        private readonly List<string> _entries = new();
        private int _cursor;

        public void Add(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return;

            if (_entries.Count == 0 || _entries[_entries.Count - 1] != entry)
            {
                if (_entries.Count == Capacity) _entries.RemoveAt(0);
                _entries.Add(entry);
            }
            _cursor = _entries.Count;
        }

        public bool TryPrevious(out string entry)
        {
            entry = null;
            if (_entries.Count == 0) return false;
            if (_cursor > 0) _cursor--;
            entry = _entries[_cursor];
            return true;
        }

        // Past the newest entry the line is empty again.
        public bool TryNext(out string entry)
        {
            entry = null;
            if (_cursor >= _entries.Count) return false;
            _cursor++;
            entry = _cursor < _entries.Count ? _entries[_cursor] : string.Empty;
            return true;
        }

        // Fills matches with the names that start with the prefix and returns their longest common start.
        public static string Complete(IEnumerable<string> names, string prefix, List<string> matches)
        {
            matches.Clear();
            string common = null;
            foreach (string name in names)
            {
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                matches.Add(name);
                if (common == null)
                {
                    common = name;
                    continue;
                }

                int length = 0;
                int limit = Math.Min(common.Length, name.Length);
                while (length < limit && char.ToLowerInvariant(common[length]) == char.ToLowerInvariant(name[length])) length++;
                common = common.Substring(0, length);
            }
            return common ?? prefix;
        }
    }
}
