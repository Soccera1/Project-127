using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace Project127.Linux
{
    internal sealed class Launcher
    {
        private readonly Settings settings;
        private readonly Action<string> report;
        private readonly Components components;

        public Launcher(Settings configuration, Action<string> reportProgress)
            : this(configuration, reportProgress, new Components(Path.Combine(Settings.Cache, "components")))
        {
        }

        internal Launcher(Settings configuration, Action<string> reportProgress, Components componentSource)
        {
            settings = configuration;
            report = reportProgress;
            components = componentSource;
        }

        private static string DirectoryPath(string directory, string label)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory) || !Directory.Exists(directory))
                throw new IOException("Choose an existing " + label + " directory.");
            string path = FileSystem.CanonicalPath(directory);
            if (path == "/")
                throw new IOException("Choose the " + label + " folder inside your filesystem.");
            return path;
        }

        private string GamePath()
        {
            return DirectoryPath(settings.Game, "GTA V Legacy");
        }

        private static string PrefixPath(Settings configuration)
        {
            string prefix = DirectoryPath(configuration.Prefix, "Wine or Proton prefix");
            if (!Directory.Exists(Path.Combine(prefix, "drive_c")) || !File.Exists(Path.Combine(prefix, "system.reg")))
                throw new IOException("Choose an initialized Wine prefix, such as Steam's compatdata/271590/pfx.");
            return prefix;
        }

        private static void RequireFile(string root, string path)
        {
            if (!File.Exists(FileSystem.Find(root, path)))
                throw new IOException("Missing " + path + " in " + root);
        }

        internal static void RequireIdle(string game = null, string prefix = null)
        {
            if (GameProcesses.IsRunning(game, prefix))
                throw new InvalidOperationException("Close GTA V and the Rockstar Games Launcher before switching or starting the game.");
        }

        public string Describe()
        {
            string game = GamePath();
            var install = new InstallationSwitch(game, "game");
            switch (install.State())
            {
                case InstallState.Downgraded:
                    var applied = Settings.FromXml(install.Metadata());
                    return "Downgraded to " + applied.Version.Insert(1, ".") + " · " + applied.Retailer;
                case InstallState.Interrupted:
                    return "Switch interrupted. Restore original files to recover.";
                default:
                    RequireFile(game, "GTA5.exe");
                    RequireFile(game, "update/update.rpf");
                    return "GTA V Legacy detected";
            }
        }

        private static IEnumerable<string> SocialClubRoots(string prefix)
        {
            string drive = FileSystem.Find(prefix, "drive_c");
            foreach (string programs in new[] { "Program Files", "Program Files (x86)" })
                yield return FileSystem.Find(drive, programs + "/Rockstar Games");
        }

        private static string SocialClubRoot(string prefix)
        {
            foreach (string root in SocialClubRoots(prefix))
                if (Directory.Exists(FileSystem.Find(root, "Social Club")))
                    return root;
            throw new IOException("Social Club was not found in the prefix. Launch GTA V Legacy through your retailer first.");
        }

        private static InstallationSwitch SocialClubSwitch(string root)
        {
            return new InstallationSwitch(root, "social-club");
        }

        private static void RequireIdleSocialClub(InstallationSwitch social, string game, string prefix)
        {
            RequireIdle(game, prefix);
            string pending = SteamLaunchProgress.PendingTask(social.Metadata()?.Element("steamLaunch"));
            if (pending != null)
                throw new InvalidOperationException("Steam is still starting GTA V. Cancel the Steam launch or wait for GTA V to exit.");
        }

        public void Downgrade()
        {
            string game = GamePath();
            var install = new InstallationSwitch(game, "game");
            using (install.Lock())
            {
                if (install.State() != InstallState.Original)
                    throw new InvalidOperationException("Restore the original files before switching versions.");
                RequireFile(game, "update/update.rpf");
                string executable = FileSystem.Find(game, "GTA5.exe");
                RequireFile(game, "GTA5.exe");
                if (components.IsKnownDowngrade(executable))
                    throw new InvalidOperationException("This installation already contains an older Project 1.27 build. Restore it using the tool that downgraded it first.");
                string prefix = PrefixPath(settings);
                ValidateRunner(settings, game, prefix);
                RequireIdle(game, prefix);
                string socialRoot = SocialClubRoot(prefix);
                using (SocialClubSwitch(socialRoot).Lock())
                {
                    if (SocialClubSwitch(socialRoot).State() != InstallState.Original)
                        throw new InvalidOperationException("Restore Social Club from the other Project 1.27 installation using this prefix.");
                    var files = components.PrepareGame(settings.Retailer, settings.Version, report);
                    string archive = components.FetchSocialClub(report);
                    RequireIdle(game, prefix);
                    var metadata = settings.ToXml();
                    metadata.SetElementValue("prefix", prefix);
                    metadata.Add(new XElement("socialRoot", socialRoot));
                    install.Apply(files, metadata, report, archive);
                }
            }
        }

        public void Verify()
        {
            var install = new InstallationSwitch(GamePath(), "game");
            using (install.Lock())
            {
                install.VerifyFiles(report);
                install.VerifiedSocialClubArchive(install.Metadata(), report);
                report("Installed downgrade files verified.");
            }
        }

        public void Restore()
        {
            string game = GamePath();
            var install = new InstallationSwitch(game, "game");
            using (install.Lock())
            {
                var metadata = install.Metadata();
                string selectedPrefix = (string)metadata?.Element("prefix") ?? settings.Prefix;
                string prefix = Path.IsPathRooted(selectedPrefix) && Directory.Exists(selectedPrefix)
                    ? FileSystem.CanonicalPath(selectedPrefix) : null;
                RequireIdle(game, prefix);
                string socialRoot = (string)metadata?.Element("socialRoot");
                if (socialRoot != null)
                {
                    if (!Directory.Exists(socialRoot))
                        throw new IOException("Reconnect the prefix so Project 1.27 can restore Social Club at " + socialRoot);
                    var social = SocialClubSwitch(socialRoot);
                    using (social.Lock())
                    {
                        RequireIdleSocialClub(social, game, prefix);
                        var owner = (string)social.Metadata()?.Element("game");
                        if (owner == null || owner == game)
                            social.Restore(report);
                    }
                }
                install.Restore(report);
            }
        }

        public void RestoreSocialClub()
        {
            string prefix = DirectoryPath(settings.Prefix, "Wine or Proton prefix");
            if (!Directory.Exists(FileSystem.Find(prefix, "drive_c")))
                throw new IOException("The selected prefix does not contain a drive_c directory.");
            bool restored = false;
            foreach (string root in SocialClubRoots(prefix).Where(Directory.Exists))
            {
                var social = SocialClubSwitch(root);
                if (social.State() == InstallState.Original)
                    continue;
                using (social.Lock())
                {
                    if (social.State() == InstallState.Original)
                        continue;
                    string ownerGame = (string)social.Metadata()?.Element("game");
                    RequireIdleSocialClub(social, ownerGame, prefix);
                    social.Restore(report);
                    restored = true;
                }
            }
            report(restored ? "Original Social Club restored." : "This prefix has no Social Club switch to restore.");
        }

        private static bool HasCommand(string name)
        {
            return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
                .Any(folder => Path.IsPathRooted(folder) && File.Exists(Path.Combine(folder, name)));
        }

        private static string ValidateRunner(Settings configuration, string game, string prefix)
        {
            if (!Settings.Retailers.Contains(configuration.Retailer) || !Settings.Versions.Contains(configuration.Version) ||
                !Settings.Runners.Contains(configuration.Runner))
                throw new InvalidOperationException("Select a supported retailer, version and game runner.");
            string command = configuration.Runner;
            if (configuration.Runner == "steam")
            {
                var installation = Settings.MatchSteamInstallation(Settings.SteamInstallations(), game, prefix);
                if (configuration.Retailer != "Steam" || installation == null)
                    throw new InvalidOperationException("Choose a game and prefix from the same Steam library.");
                if (installation.IsFlatpak)
                    command = "flatpak";
            }
            if (!HasCommand(command))
                throw new IOException("Game runner not found on PATH: " + command);
            return command;
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private void LaunchProcess(Settings configuration, string game, string prefix, string command, bool offline, string log)
        {
            string flags = offline ? " -scOfflineOnly" : "";
            var process = new ProcessStartInfo { FileName = command, UseShellExecute = false, WorkingDirectory = game };
            if (configuration.Runner == "steam")
            {
                process.Arguments = (command == "flatpak" ? "run com.valvesoftware.Steam " : "") + "-applaunch " +
                    Settings.SteamAppId + flags;
            }
            else
            {
                string executable = configuration.Retailer == "Steam" ? "PlayGTAV.exe" : "GTAVLauncher.exe";
                RequireFile(game, executable);
                process.Arguments = Quote(FileSystem.Find(game, executable)) + flags;
                process.EnvironmentVariables["WINEPREFIX"] = prefix;
                if (configuration.Runner == "umu-run" && Environment.GetEnvironmentVariable("STORE") == null)
                    process.EnvironmentVariables["STORE"] = configuration.Retailer.ToLowerInvariant();
            }
            if (log != null)
            {
                process.FileName = "/bin/sh";
                // The shell opens the log and execs the runner using the same argument boundaries.
                process.Arguments = "-c 'log=$1; shift; exec \"$@\" </dev/null >>\"$log\" 2>&1' project127 " +
                    Quote(log) + " " + Quote(command) + " " + process.Arguments;
            }
            string starting = "Starting GTA V with " + command + (offline ? " in offline mode." : ".");
            report(starting);
            LaunchLog.Write(log, starting);
            try
            {
                using (var child = Process.Start(process))
                {
                    var startup = Stopwatch.StartNew();
                    while (startup.Elapsed < TimeSpan.FromSeconds(12))
                    {
                        if (child.HasExited && child.ExitCode != 0)
                            throw new IOException("The game runner exited with code " + child.ExitCode + ".");
                        if (GameProcesses.IsRunning(game, prefix))
                        {
                            LaunchLog.Write(log, "A GTA V or Rockstar launch process was detected.");
                            return;
                        }
                        Thread.Sleep(300);
                    }
                    const string pending = "Launch request sent. No GTA V or Rockstar launch process has appeared yet.";
                    report(pending);
                    LaunchLog.Write(log, pending);
                }
            }
            catch (Exception error)
            {
                LaunchLog.Write(log, error.Message);
                throw;
            }
        }

        private static void StartSocialClubWatcher(string root, string session, string log)
        {
            var info = new ProcessStartInfo
            {
                FileName = "/bin/sh",
                // The fixed shell command detaches the watcher from the GUI or caller's output pipe.
                Arguments = "-c 'exec mono \"$@\" </dev/null >/dev/null 2>&1' project127 " +
                    Quote(typeof(Launcher).Assembly.Location) + " --watch-social-club " + Quote(root) + " " + session +
                    (log == null ? "" : " " + Quote(log)),
                UseShellExecute = false
            };
            using (Process.Start(info)) { }
        }

        internal static void WatchSocialClub(string root, string session, string log)
        {
            if (!Guid.TryParseExact(session, "N", out _) || !Path.IsPathRooted(root))
                throw new ArgumentException("Invalid Social Club session.");

            var social = SocialClubSwitch(root);
            var quiet = Stopwatch.StartNew();
            bool sawGame = false;
            string lastSteamTask = null;
            while (Directory.Exists(root))
            {
                XElement metadata;
                try
                {
                    metadata = social.Metadata();
                    if ((string)metadata?.Element("session") != session)
                        return;
                }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }

                string game = (string)metadata.Element("game");
                string prefix = (string)metadata.Element("prefix");
                if (!sawGame && GameProcesses.IsRunning(game, prefix, gameOnly: true))
                {
                    sawGame = true;
                    LaunchLog.Write(log, "GTA V game process detected.");
                }
                if (GameProcesses.IsRunning(game, prefix))
                {
                    quiet.Restart();
                }
                // A Steam launch can spend minutes replaying downloaded shaders before Wine starts GTA.
                var steamLaunch = metadata.Element("steamLaunch");
                if (!sawGame)
                {
                    string task = SteamLaunchProgress.PendingTask(steamLaunch);
                    if (task != null)
                    {
                        quiet.Restart();
                        if (task != lastSteamTask)
                            LaunchLog.Write(log, "Steam launch pending: " + task);
                    }
                    lastSteamTask = task;
                }
                var interval = sawGame ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(90);
                if (quiet.Elapsed >= interval)
                {
                    using (social.Lock(wait: true))
                    {
                        if ((string)social.Metadata()?.Element("session") != session)
                            return;
                        if (!GameProcesses.IsRunning(game, prefix))
                        {
                            LaunchLog.Write(log, sawGame ? "GTA V exited." :
                                "The GTA V game process did not appear during the startup window.");
                            social.Restore(message => LaunchLog.Write(log, message));
                            LaunchLog.Write(log, "Original Social Club restored.");
                            return;
                        }
                    }
                }
                Thread.Sleep(1000);
            }
        }

        private void WithSocialClubArchive(string archive, Action<string> action)
        {
            string folder = Path.Combine(Settings.Cache, "social-club-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                action(Components.ExtractSocialClub(archive, folder));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        public void Launch(Func<string, bool> confirmOfflineWarning = null)
        {
            string game = GamePath();
            var install = new InstallationSwitch(game, "game");
            using (install.Lock())
            {
                var state = install.State();
                if (state == InstallState.Interrupted)
                    throw new InvalidOperationException("Restore original files before launching.");
                RequireFile(game, "GTA5.exe");
                RequireFile(game, "update/update.rpf");
                if (state == InstallState.Original)
                {
                    string originalPrefix = PrefixPath(settings);
                    string runner = ValidateRunner(settings, game, originalPrefix);
                    RequireIdle(game, originalPrefix);
                    if (components.IsKnownDowngrade(FileSystem.Find(game, "GTA5.exe")))
                        throw new InvalidOperationException("Restore the upgraded installation with the tool that downgraded it.");
                    LaunchProcess(settings, game, originalPrefix, runner, false, LaunchLog.Create(report));
                    return;
                }

                var metadata = install.Metadata();
                var applied = Settings.FromXml(metadata);
                string prefix = PrefixPath(applied);
                string offlineRunner = ValidateRunner(applied, game, prefix);
                RequireIdle(game, prefix);
                string warning;
                try
                {
                    warning = GtaProfiles.OfflineWarning(prefix, DateTime.UtcNow);
                }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException)
                {
                    warning = "Project 1.27 could not check the Rockstar offline sign-in file. " + failure.Message;
                }
                if (warning != null)
                {
                    report(warning);
                    if (confirmOfflineWarning != null && !confirmOfflineWarning(warning))
                    {
                        report("Launch canceled.");
                        return;
                    }
                }
                install.VerifyFiles(report);
                string archive = install.VerifiedSocialClubArchive(metadata, report) ?? components.FetchSocialClub(report);

                string socialRoot = (string)metadata.Element("socialRoot");
                var social = SocialClubSwitch(socialRoot);
                using (social.Lock())
                {
                    var previous = social.Metadata();
                    if (previous != null && (string)previous.Element("game") != game)
                        throw new InvalidOperationException("Another Project 1.27 installation is using Social Club in this prefix.");
                    RequireIdleSocialClub(social, game, prefix);
                    if (social.State() != InstallState.Original)
                        social.Restore(report);
                    string session = Guid.NewGuid().ToString("N");
                    string log = LaunchLog.Create(report);
                    if (warning != null)
                        LaunchLog.Write(log, warning);
                    WithSocialClubArchive(archive, source =>
                    {
                        RequireIdle(game, prefix);
                        var steam = applied.Runner == "steam"
                            ? Settings.MatchSteamInstallation(Settings.SteamInstallations(), game, prefix) : null;
                        social.Apply(new Dictionary<string, string> { { "Social Club", source } },
                            new XElement("settings", new XElement("game", game), new XElement("prefix", prefix),
                                new XElement("session", session),
                                steam == null ? null : SteamLaunchProgress.Begin(steam.ClientRoot)), report);
                    });
                    try
                    {
                        StartSocialClubWatcher(socialRoot, session, log);
                        LaunchProcess(applied, game, prefix, offlineRunner, true, log);
                    }
                    catch
                    {
                        if (!GameProcesses.IsRunning(game, prefix))
                            social.Restore(report);
                        throw;
                    }
                }
            }
        }
    }
}
