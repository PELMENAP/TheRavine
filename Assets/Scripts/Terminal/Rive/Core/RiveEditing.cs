using System;

namespace TheRavine.Base
{
    public static class RiveEditing
    {
        public static string Indentation(string prefix)
        {
            string trimmed = prefix.TrimStart();
            string word = trimmed.Split(' ', '\t', '(')[0];
            string indent = prefix.Substring(0, prefix.Length - trimmed.Length);
            if (word is "if" or "elif" or "else" or "for" or "while") return indent + "    ";
            if (word == "end" && indent.EndsWith("    ", StringComparison.Ordinal)) return indent[..^4];
            return indent;
        }
    }
}
