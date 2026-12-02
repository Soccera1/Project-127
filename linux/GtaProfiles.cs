using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Project127.Linux
{
    internal static class GtaProfiles
    {
        private static readonly Regex ProfileId = new Regex(@"^[0-9a-f]{6,10}$", RegexOptions.IgnoreCase);
        private static readonly TimeSpan OfflineSignInAge = TimeSpan.FromDays(5);

        private static IEnumerable<string> Directories(string parent, string name)
        {
            return Directory.EnumerateDirectories(parent).Where(path =>
                Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        public static string[] Discover(string prefix)
        {
            if (!Path.IsPathRooted(prefix) || !Directory.Exists(prefix))
                return new string[0];

            var profiles = Directories(prefix, "drive_c")
                .SelectMany(drive => Directories(drive, "users"))
                .SelectMany(users => Directory.EnumerateDirectories(users))
                .SelectMany(user => Directories(user, "Documents").Concat(Directories(user, "My Documents")))
                .SelectMany(documents => Directories(documents, "Rockstar Games"))
                .SelectMany(rockstar => Directories(rockstar, "GTA V"))
                .SelectMany(game => Directories(game, "Profiles"));

            return profiles.SelectMany(directory => Directory.EnumerateDirectories(directory))
                .Select(FileSystem.CanonicalPath).Distinct(StringComparer.Ordinal).ToArray();
        }

        public static string OfflineWarning(string prefix, DateTime utcNow)
        {
            var locations = Discover(prefix).Where(path => ProfileId.IsMatch(Path.GetFileName(path)));
            var lastWrite = locations.SelectMany(profile => Directory.EnumerateFiles(profile))
                .Where(path => Path.GetFileName(path).Equals("cfg.dat", StringComparison.OrdinalIgnoreCase))
                .Select(path => new FileInfo(path))
                .Where(file => file.Exists && file.Length != 0)
                .Select(file => file.LastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue).Max();

            const string refresh = "Restore the original GTA V files and start the game through your retailer to refresh the sign-in.";
            if (lastWrite == DateTime.MinValue)
                return "Project 1.27 could not find a Rockstar offline sign-in file in the Wine or Proton prefix. " + refresh;
            if (utcNow - lastWrite > OfflineSignInAge)
                return "The newest Rockstar offline sign-in file is more than five days old and may have expired. " + refresh;
            return null;
        }
    }
}
