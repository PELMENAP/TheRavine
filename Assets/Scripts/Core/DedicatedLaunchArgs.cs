using System;

namespace TheRavine.Base
{
    public enum DedicatedLaunchRequest { None, World, Invalid }

    // The command-line selection of a dedicated server: "-ravineServer <world>" names an existing world explicitly. A missing or
    // malformed name is reported and nothing is started; a world is never chosen, created or substituted on the way.
    public static class DedicatedLaunchArgs
    {
        public const string Flag = "-ravineServer";

        public static bool Requested => FindFlag(Environment.GetCommandLineArgs(), 0) >= 0;

        private static int FindFlag(string[] args, int start) =>
            Array.FindIndex(args, start, a => string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase));

        public static DedicatedLaunchRequest Read(string[] args, out string world, out string error)
        {
            world = null;
            error = null;
            if (args == null) return DedicatedLaunchRequest.None;
            int at = FindFlag(args, 0);
            if (at < 0) return DedicatedLaunchRequest.None;
            if (at + 1 >= args.Length || string.IsNullOrWhiteSpace(args[at + 1]) || args[at + 1].StartsWith("-"))
            {
                error = $"{Flag} needs the name of an existing world. Nothing was started.";
                return DedicatedLaunchRequest.Invalid;
            }
            if (FindFlag(args, at + 1) >= 0)
            {
                error = $"Specify {Flag} only once.";
                return DedicatedLaunchRequest.Invalid;
            }
            string name = args[at + 1].Trim();
            if (!WorldRegistry.IsValidWorldName(name) || Array.Exists(name.ToCharArray(), char.IsControl))
            {
                error = $"{Flag} requires a valid world name.";
                return DedicatedLaunchRequest.Invalid;
            }
            world = name;
            return DedicatedLaunchRequest.World;
        }
    }
}
