using System;
using System.IO;
using System.Linq;

namespace Project127.Linux
{
    internal static class GameProcesses
    {
        private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

        private static string ReadProcessFile(string process, string filename)
        {
            try { return File.ReadAllText(Path.Combine(process, filename)); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static string ProcessPrefix(string process)
        {
            var environment = ReadProcessFile(process, "environ")?.Split('\0');
            if (environment == null)
                return null;

            const string wine = "WINEPREFIX=";
            const string proton = "STEAM_COMPAT_DATA_PATH=";
            string prefix = environment.FirstOrDefault(value => value.StartsWith(wine, StringComparison.Ordinal))
                ?.Substring(wine.Length);
            if (!string.IsNullOrEmpty(prefix) && Path.IsPathRooted(prefix))
                return TryCanonicalPath(prefix);
            string compatData = environment.FirstOrDefault(value => value.StartsWith(proton, StringComparison.Ordinal))
                ?.Substring(proton.Length);
            return !string.IsNullOrEmpty(compatData) && Path.IsPathRooted(compatData)
                ? TryCanonicalPath(Path.Combine(compatData, "pfx")) : null;
        }

        private static string TryCanonicalPath(string path)
        {
            try { return FileSystem.CanonicalPath(path); }
            catch (IOException) { return null; }
        }

        private static bool IsGame(string name)
        {
            return name.Equals("GTA5.exe", IgnoreCase) || name.StartsWith("GTA5_Enhanced", IgnoreCase);
        }

        private static bool IsGameLauncher(string name)
        {
            return name.StartsWith("GTAVLauncher.", IgnoreCase) || name.Equals("PlayGTAV.exe", IgnoreCase);
        }

        private static string MappedExecutable(string process, Func<string, bool> match)
        {
            string mappings = ReadProcessFile(process, "maps");
            if (mappings == null)
                return null;
            foreach (string record in mappings.Split('\n'))
            {
                int start = record.IndexOf('/');
                if (start < 0)
                    continue;
                string path = record.Substring(start);
                const string deleted = " (deleted)";
                if (path.EndsWith(deleted, StringComparison.Ordinal))
                    path = path.Substring(0, path.Length - deleted.Length);
                if (match(path))
                    return path;
            }
            return null;
        }

        private static bool IsAssociated(string process, string game, string prefix, bool usesGameDirectory)
        {
            if (game == null && prefix == null)
                return true;

            string actualPrefix = ProcessPrefix(process);
            if (prefix != null && actualPrefix == prefix)
                return true;
            if (!usesGameDirectory || game == null)
                return prefix == null || actualPrefix == null;

            // A different prefix can still run this copy of GTA. Wine maps the original PE path.
            string executable = MappedExecutable(process, path =>
                IsGame(Path.GetFileName(path)) || IsGameLauncher(Path.GetFileName(path)));
            string executableDirectory = executable == null ? null : TryCanonicalPath(Path.GetDirectoryName(executable));
            if (executableDirectory == game)
                return true;

            // Missing metadata leaves the process ambiguous, so a file switch must wait.
            return executableDirectory == null || (prefix != null && actualPrefix == null);
        }

        public static bool IsRunning(string game = null, string prefix = null, bool gameOnly = false)
        {
            foreach (string process in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(process), out _))
                    continue;
                string name = ReadProcessFile(process, "comm")?.Trim();
                if (string.IsNullOrEmpty(name))
                    continue;

                bool isGame = IsGame(name);
                if (gameOnly && !isGame)
                    continue;
                bool usesGameDirectory = isGame || IsGameLauncher(name);
                bool isRockstarLauncher = name.Equals("Launcher.exe", IgnoreCase);
                bool isSocialClub = name.StartsWith("SocialClubHelpe", IgnoreCase);
                if (!usesGameDirectory && !isRockstarLauncher && !isSocialClub)
                    continue;

                // Linux keeps the command name of a zombie until its parent reaps it.
                string stat = ReadProcessFile(process, "stat");
                int state = stat == null ? -1 : stat.LastIndexOf(')') + 2;
                if (state < 0 || state >= stat.Length || stat[state] == 'Z' || stat[state] == 'X')
                    continue;
                if (isRockstarLauncher && MappedExecutable(process, path =>
                    path.EndsWith("/Rockstar Games/Launcher/Launcher.exe", IgnoreCase)) == null)
                    continue;
                if (IsAssociated(process, game, prefix, usesGameDirectory))
                    return true;
            }
            return false;
        }
    }
}
