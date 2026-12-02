using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Project127.Linux
{
    internal static class SteamLaunchProgress
    {
        private static readonly Regex TaskChange = new Regex(
            @"GameAction \[AppID " + Settings.SteamAppId + @", ActionID \d+\] : LaunchApp changed task to (\w+)");

        public static XElement Begin(string clientRoot)
        {
            string path = Path.Combine(clientRoot, "logs/console_log.txt");
            try
            {
                var log = new FileInfo(path);
                return new XElement("steamLaunch", new XAttribute("log", path),
                    new XAttribute("offset", log.Exists ? log.Length : 0),
                    new XAttribute("started", DateTime.UtcNow));
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static string PendingTask(XElement cursor)
        {
            if (cursor == null)
                return null;
            var started = (DateTime?)cursor.Attribute("started");
            if (started.HasValue && DateTime.UtcNow - started.Value > TimeSpan.FromMinutes(30))
                return null;
            string path = (string)cursor.Attribute("log");
            long offset = (long)cursor.Attribute("offset");
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    // Ignore activities from before this launch. Steam may rotate the console log.
                    if (stream.Length >= offset)
                        stream.Position = offset;
                    string task = null;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var match = TaskChange.Match(line);
                        if (match.Success)
                            task = match.Groups[1].Value;
                    }
                    switch (task)
                    {
                        case "Completed":
                        case "Failed":
                        case "Canceled":
                        case "Cancelled":
                            return null;
                        default:
                            return task;
                    }
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
