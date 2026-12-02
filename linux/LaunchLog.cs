using System;
using System.IO;

namespace Project127.Linux
{
    internal static class LaunchLog
    {
        public static string Create(Action<string> report)
        {
            string directory = Path.Combine(Settings.State, "launches");
            string path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N") + ".log");
            try
            {
                Directory.CreateDirectory(directory);
                using (new FileStream(path, FileMode.CreateNew)) { }
                FileSystem.RestrictToOwner(path);
                report("Launch log: " + path);
                return path;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                report("Could not create the launch log. " + error.Message);
                return null;
            }
        }

        public static void Write(string path, string message)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                FileSystem.AppendExisting(path, DateTime.UtcNow.ToString("O") + "  " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
