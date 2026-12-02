using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml.Linq;

namespace Project127.Linux.Tests
{
    internal static class Integration
    {
        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
        }

        private static void Write(string path, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, contents);
        }

        private static IDictionary<string, string> SwitchInputs(string payload)
        {
            return new Dictionary<string, string>
            {
                { "GTA5.exe", Path.Combine(payload, "GTA5.exe") },
                { "update/update.rpf", Path.Combine(payload, "update.rpf") },
                { "new/folder/component.dll", Path.Combine(payload, "component.dll") }
            };
        }

        private static void CheckManifests(string scratch)
        {
            var components = new Components(scratch);
            foreach (string retailer in Settings.Retailers)
            foreach (string version in Settings.Versions)
            {
                var manifest = components.GameManifest(retailer, version);
                Check(manifest.ContainsKey("GTA5.exe"), "Missing game executable");
                Check(manifest.ContainsKey("update/update.rpf"), "Missing nested linked RPF");
                Check(manifest.ContainsKey(retailer == "Steam" ? "PlayGTAV.exe" : "GTAVLauncher.exe"),
                    "Missing retailer launcher");
                Check(manifest.Values.All(entry => ((string)entry.Element("hash")).Length == 32 &&
                    entry.Element("mirror") != null), "Unresolved manifest entry");
            }
        }

        private static void CheckSteamDiscovery(string scratch)
        {
            string data = Path.Combine(scratch, "data");
            string library = Path.Combine(scratch, "Steam Library");
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", data);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(scratch, "config"));
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(scratch, "xdg-cache"));
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", Path.Combine(scratch, "xdg-state"));
            string game = Path.Combine(library, "steamapps/common/Grand Theft Auto V");
            string prefix = Path.Combine(library, "steamapps/compatdata/271590/pfx");
            Directory.CreateDirectory(game);
            Directory.CreateDirectory(prefix);
            Write(Path.Combine(data, "Steam/steamapps/libraryfolders.vdf"),
                "\"libraryfolders\" { \"1\" { \"path\" \"" + library + "\" \"apps\" { \"271590\" \"1\" } } }");
            Write(Path.Combine(library, "steamapps/appmanifest_271590.acf"),
                "\"AppState\" { \"installdir\" \"Grand Theft Auto V\" }");
            var settings = Settings.Discover();
            Check(settings.Game == game && settings.Prefix == prefix, "Steam library detection failed");
            string flatpak = Path.Combine(scratch, "flatpak", "Steam");
            string flatpakGame = Path.Combine(flatpak, "steamapps/common/Grand Theft Auto V");
            string flatpakPrefix = Path.Combine(flatpak, "steamapps/compatdata/271590/pfx");
            Directory.CreateDirectory(flatpakGame);
            Directory.CreateDirectory(flatpakPrefix);
            Write(Path.Combine(flatpak, "steamapps/appmanifest_271590.acf"),
                "\"AppState\" { \"installdir\" \"Grand Theft Auto V\" }");
            var installations = Settings.SteamLibrary(Path.Combine(data, "Steam"), false)
                .Concat(Settings.SteamLibrary(flatpak, true)).ToArray();
            var flatpakInstallation = Settings.MatchSteamInstallation(installations, flatpakGame, flatpakPrefix);
            Check(installations.Length == 2 && flatpakInstallation != null && flatpakInstallation.IsFlatpak,
                "Flatpak library was masked by the native Steam installation");
            Check(Settings.MatchSteamInstallation(installations, flatpakGame, prefix) == null,
                "Accepted a game and prefix from different Steam installations");
            settings.Version = "129";
            settings.Save();
            Check(Settings.Load().Version == "129" && Settings.Load().Game == game, "Settings round trip failed");
        }

        private static void CheckGameSwitch(string scratch)
        {
            string game = Path.Combine(scratch, "GTA V");
            string payload = Path.Combine(scratch, "payload");
            string executable = Path.Combine(game, "gta5.EXE");
            string update = Path.Combine(game, "Update/UPDATE.rpf");
            Write(executable, "original executable");
            Write(update, "original RPF");
            Write(Path.Combine(game, "unmanaged.rpf"), "unmanaged");
            Write(Path.Combine(payload, "GTA5.exe"), "downgraded executable");
            Write(Path.Combine(payload, "update.rpf"), "downgraded RPF");
            Write(Path.Combine(payload, "component.dll"), "added component");
            var install = new InstallationSwitch(game, "game");
            using (install.Lock())
            {
                bool blocked = false;
                try { using (install.Lock()) { } }
                catch (IOException) { blocked = true; }
                Check(blocked, "Concurrent switch lock was acquired");
                install.Apply(SwitchInputs(payload), new XElement("settings"), _ => { });
                install.VerifyFiles(_ => { });
                Check(install.State() == InstallState.Downgraded, "Missing completion marker");
                Check(File.ReadAllText(executable) == "downgraded executable", "Executable case was not preserved");
                Check(File.ReadAllText(update) == "downgraded RPF", "Nested filename case was not preserved");
                Write(update, "external Steam update");
                bool changed = false;
                try { install.VerifyFiles(_ => { }); }
                catch (IOException error) { changed = error.Message.Contains("Update/UPDATE.rpf"); }
                Check(changed, "Verification did not report the externally changed game file");
                install.Restore(_ => { });
                Check(File.ReadAllText(executable) == "original executable", "Original executable was lost");
                Check(File.ReadAllText(update) == "original RPF", "Original RPF was lost");
                Check(File.ReadAllText(Path.Combine(game, "unmanaged.rpf")) == "unmanaged", "Unmanaged file changed");
                Check(!Directory.Exists(Path.Combine(game, "new")), "A downgrade-only directory was left behind");
                string recovery = Directory.GetDirectories(game, ".p127-linux-game.recovery-*").Single();
                Check(File.ReadAllText(Path.Combine(recovery, "Update/UPDATE.rpf")) == "external Steam update",
                    "An external update was discarded");
            }

            string self = Assembly.GetExecutingAssembly().Location;
            using (var child = Process.Start(new ProcessStartInfo("mono",
                "\"" + self + "\" interrupt \"" + game + "\" \"" + payload + "\"") { UseShellExecute = false }))
            {
                child.WaitForExit();
                Check(child.ExitCode == 23, "Child failed before the intended interruption");
            }
            using (install.Lock())
            {
                Check(install.State() == InstallState.Interrupted, "Interrupted switch was treated as complete");
                Check(File.ReadAllText(executable) == "downgraded executable", "Exit occurred before any file changed");
                install.Restore(_ => { });
                install.Restore(_ => { });
                Check(install.State() == InstallState.Original && File.ReadAllText(executable) == "original executable",
                    "Interrupted switch did not recover");
                Check(File.ReadAllText(update) == "original RPF", "Interrupted switch altered an unapplied file");
                install.Apply(SwitchInputs(payload), new XElement("settings"), _ => { });
            }

            using (var child = Process.Start(new ProcessStartInfo("mono",
                "\"" + self + "\" interrupt-restore \"" + game + "\"") { UseShellExecute = false }))
            {
                child.WaitForExit();
                Check(child.ExitCode == 24, "Child failed before the intended restore interruption");
            }
            using (install.Lock())
            {
                Check(install.State() == InstallState.Interrupted, "Partial restore left a complete downgrade marker");
                Check(File.ReadAllText(update) == "original RPF" &&
                    File.ReadAllText(executable) == "downgraded executable",
                    "The fixture did not observe a partially restored installation");
                install.Restore(_ => { });
                Check(install.State() == InstallState.Original &&
                    File.ReadAllText(executable) == "original executable" &&
                    File.ReadAllText(update) == "original RPF" && !Directory.Exists(Path.Combine(game, "new")),
                    "Re-running restore did not recover the partially restored installation");
            }
        }

        private static void CheckSteamLaunchProgress(string scratch)
        {
            string client = Path.Combine(scratch, "steam log client");
            string log = Path.Combine(client, "logs/console_log.txt");
            const string prefix = "GameAction [AppID 271590, ActionID 2] : LaunchApp changed task to ";
            Write(log, prefix + "ProcessingShaderCache with \"\"\n");
            var cursor = SteamLaunchProgress.Begin(client);
            Check(SteamLaunchProgress.PendingTask(cursor) == null, "A previous Steam launch was mistaken for the current launch");
            File.AppendAllText(log, prefix + "ProcessingShaderCache with \"\"\n" +
                "GameAction [AppID 42, ActionID 3] : LaunchApp changed task to Completed with \"\"\n");
            Check(SteamLaunchProgress.PendingTask(cursor) == "ProcessingShaderCache",
                "Steam shader replay was not recognized as a pending launch");
            File.AppendAllText(log, prefix + "Completed with \"\"\n");
            Check(SteamLaunchProgress.PendingTask(cursor) == null, "A completed Steam request appeared pending");
        }

        private static void CheckSocialClubSwitch(string scratch)
        {
            string programs = Path.Combine(scratch, "drive_c/Program Files/Rockstar Games");
            string current = Path.Combine(programs, "Social Club");
            string asset = Path.Combine(scratch, "social asset");
            Write(Path.Combine(current, "socialclub.dll"), "original dll");
            Write(Path.Combine(current, "newer-only.dll"), "original dependency");
            Write(Path.Combine(asset, "socialclub.dll"), "old dll");
            var social = new InstallationSwitch(programs, "social-club");
            using (social.Lock())
            {
                social.Apply(new Dictionary<string, string> { { "Social Club", asset } },
                    new XElement("settings"), _ => { });
                Check(File.ReadAllText(Path.Combine(current, "socialclub.dll")) == "old dll", "Social Club was not switched");
                Check(!File.Exists(Path.Combine(current, "newer-only.dll")), "Two Social Club versions were mixed");
                social.Restore(_ => { });
                Check(File.ReadAllText(Path.Combine(current, "socialclub.dll")) == "original dll", "Social Club was not restored");
                Check(File.Exists(Path.Combine(current, "newer-only.dll")), "Original Social Club dependency was lost");
            }

            string missingGame = Path.Combine(scratch, "unmounted GTA folder");
            string transaction = Path.Combine(programs, ".p127-linux-social-club");
            using (social.Lock())
            {
                social.Apply(new Dictionary<string, string> { { "Social Club", asset } },
                    new XElement("settings", new XElement("game", missingGame)), _ => { });
                File.Delete(Path.Combine(transaction, "ready"));
                Directory.Move(current, Path.Combine(transaction, "staged/0"));
            }

            var launcher = new Launcher(new Settings { Game = missingGame, Prefix = scratch }, _ => { });
            launcher.RestoreSocialClub();
            launcher.RestoreSocialClub();
            Check(social.State() == InstallState.Original && !Directory.Exists(missingGame) &&
                File.ReadAllText(Path.Combine(current, "socialclub.dll")) == "original dll",
                "Prefix-only recovery did not restore Social Club after the game directory became unavailable");
        }

        private static string Cache(string cache, string source)
        {
            string hash = Components.Md5(source);
            File.Move(source, Path.Combine(cache, hash));
            return hash;
        }

        private static void CheckPracticeSaves(string scratch)
        {
            string pack = Path.Combine(scratch, "practice.zip");
            const string title = "Classic/First Mission";
            using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            {
                zip.CreateEntry("readme.txt");
                zip.CreateEntry("Project_127_Files/SupportFiles/SaveFiles/Classic/");
                using (var output = new StreamWriter(zip.CreateEntry(
                    "Project_127_Files/SupportFiles/SaveFiles/" + title).Open()))
                    output.Write("practice data");
            }
            var saves = new PracticeSaves(pack);
            Check(saves.Titles().SequenceEqual(new[] { title }), "Practice archive title was not found");
            string slot = Path.Combine(scratch, "SGTA50000");
            saves.Extract(title, slot);
            Check(File.ReadAllText(slot) == "practice data", "Practice save was not extracted to the selected slot");
        }

        private static void CheckNoteFiles()
        {
            var shared = NotesForm.Parse("Introduction\r\n$:First chapter$\r\nDo the first mission.\r\n" +
                "$:Second chapter$,$@missions=2$\r\nDo the second mission.\r\n");
            Check(shared.frame().Contains("Introduction"), "The first note page was lost");
            shared.nextChapter();
            Check(shared.getChapterName() == "First chapter" && shared.frame().Contains("Do the first mission."),
                "The shared parser did not handle Windows line endings");
            shared.nextChapter();
            Check(shared.getChapterName() == "Second chapter" && shared.frame().Contains("Do the second mission."),
                "The shared parser did not handle a chapter with an autoswitch tag");
            shared.prevChapter();
            Check(shared.getChapterName() == "First chapter", "Previous chapter did not select the expected note");
            var clock = NotesForm.Parse("Clock: $ctime");
            string before = DateTime.Now.ToLongTimeString();
            string reading = clock.frame();
            Check(reading == "Clock: " + before || reading == "Clock: " + DateTime.Now.ToLongTimeString(),
                "The note clock did not use the local time");

            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExampleNote.txt"))
            using (var reader = new StreamReader(source))
            {
                var example = NotesForm.Parse(reader.ReadToEnd());
                Check(example.getChapterByName("Prologue") && example.frame().Contains("Do Prologue"),
                    "The bundled Epsilon% example was not usable");
            }
        }

        private static void CheckProfiles(string scratch)
        {
            string prefix = Path.Combine(scratch, "profile prefix");
            string user = Path.Combine(prefix, "drive_c/Users/steamuser");
            string documents = Path.Combine(scratch, "Redirected Wine Documents");
            string profiles = Path.Combine(documents, "Rockstar Games/Gta V/profiles");
            string stale = Path.Combine(profiles, "A1234567", "CFG.DAT");
            string fresh = Path.Combine(profiles, "b7654321", "cfg.dat");
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            Directory.CreateDirectory(user);
            Directory.CreateDirectory(profiles);
            using (var link = Process.Start("ln", "-s \"" + documents + "\" \"" + Path.Combine(user, "My Documents") + "\""))
            {
                link.WaitForExit();
                Check(link.ExitCode == 0, "Could not create redirected Documents test fixture");
            }
            Check(GtaProfiles.OfflineWarning(prefix, now).Contains("could not find"),
                "Missing offline sign-in received no warning");

            Write(stale, "fixture");
            File.SetLastWriteTimeUtc(stale, now.AddDays(-6));
            Write(fresh, "");
            File.SetLastWriteTimeUtc(fresh, now.AddDays(-1));
            Check(GtaProfiles.OfflineWarning(prefix, now).Contains("more than five days"),
                "An empty cfg.dat masked the stale sign-in");

            Write(fresh, "updated fixture");
            File.SetLastWriteTimeUtc(fresh, now.AddDays(-5));
            Check(GtaProfiles.Discover(prefix).Contains(Path.GetDirectoryName(fresh)),
                "Wine Documents redirect or profile capitalization was missed");
            Check(GtaProfiles.OfflineWarning(prefix, now) == null,
                "The newest offline sign-in file did not clear the warning");
        }

        private static void CheckLaunchWorkflow(string scratch)
        {
            string transaction = Path.Combine(scratch, "launch workflow");
            string cache = Path.Combine(transaction, "cache");
            string commands = Path.Combine(transaction, "commands");
            string game = Path.Combine(transaction, "Game With Spaces");
            string prefix = Path.Combine(transaction, "Prefix With Spaces");
            string social = Path.Combine(prefix, "drive_c/Program Files/Rockstar Games/Social Club/socialclub.dll");
            Directory.CreateDirectory(cache);
            Write(social, "original Social Club");
            Write(Path.Combine(prefix, "system.reg"), "fixture");
            Write(Path.Combine(game, "GTA5.exe"), "original game");
            Write(Path.Combine(game, "update/update.rpf"), "original RPF");

            var assembly = new XElement("subassembly", new XAttribute("name", "AM_127_ROCKSTAR"));
            foreach (string filename in new[] { "GTA5.exe", "GTAVLauncher.exe" })
            {
                string source = Path.Combine(transaction, filename);
                Write(source, "fixture " + filename);
                assembly.Add(new XElement("file", new XAttribute("name", filename), new XElement("hash", Cache(cache, source))));
            }
            string archive = Path.Combine(transaction, "social.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var stream = new StreamWriter(zip.CreateEntry("socialclub.dll").Open()))
                stream.Write("downgraded Social Club");
            var manifest = new XDocument(new XElement("targets", assembly,
                new XElement("subassembly", new XAttribute("name", "SOCIALCLUB_1178"),
                    new XElement("hash", Cache(cache, archive)))));

            string runner = Path.Combine(commands, "wine");
            string output = Path.Combine(transaction, "invocation");
            string gameProcess = Path.Combine(transaction, "GTA5.exe");
            string otherGame = Path.Combine(transaction, "Other Game");
            string otherCompatData = Path.Combine(transaction, "Other Proton Data");
            string otherPrefix = Path.Combine(otherCompatData, "pfx");
            string otherProcess = Path.Combine(otherGame, "GTA5.exe");
            Directory.CreateDirectory(otherGame);
            Directory.CreateDirectory(otherPrefix);
            File.Copy("/bin/sleep", gameProcess);
            File.Copy("/bin/sleep", otherProcess);
            Write(runner, "#!/bin/sh\nprintf '%s\\n' \"$WINEPREFIX\" \"$PWD\" \"$@\" > \"$P127_TEST_INVOCATION\"\n" +
                "printf 'fixture runner stdout\\n'\nprintf 'fixture runner stderr\\n' >&2\nexit 17\n");
            using (var chmod = Process.Start("chmod",
                "755 \"" + runner + "\" \"" + gameProcess + "\" \"" + otherProcess + "\""))
            {
                chmod.WaitForExit();
                Check(chmod.ExitCode == 0, "Could not prepare the fixture game runner");
            }
            string path = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", commands + ":" + path);
            Environment.SetEnvironmentVariable("P127_TEST_INVOCATION", output);
            Environment.SetEnvironmentVariable("P127_TEST_GAME", gameProcess);
            Process unrelated = null;
            try
            {
                var otherInfo = new ProcessStartInfo(otherProcess, "30") { UseShellExecute = false };
                otherInfo.EnvironmentVariables.Remove("WINEPREFIX");
                otherInfo.EnvironmentVariables["STEAM_COMPAT_DATA_PATH"] = otherCompatData;
                unrelated = Process.Start(otherInfo);
                Check(SpinWait.SpinUntil(() => GameProcesses.IsRunning(otherGame, otherPrefix, gameOnly: true),
                    TimeSpan.FromSeconds(2)), "The other fixture game did not appear");
                // The process name can appear before Linux exposes its executable mapping and environment.
                Check(SpinWait.SpinUntil(() => !GameProcesses.IsRunning(game, prefix), TimeSpan.FromSeconds(2)),
                    "An unrelated game blocked the selected installation");
                Check(GameProcesses.IsRunning(otherGame, prefix), "A different prefix hid a shared game directory");
                Check(GameProcesses.IsRunning(game, otherPrefix), "A different game directory hid a shared prefix");

                var settings = new Settings { Game = game, Prefix = prefix, Retailer = "Rockstar", Runner = "wine" };
                var launcher = new Launcher(settings, _ => { }, new Components(cache, manifest));
                launcher.Downgrade();
                launcher.Verify();
                Check(launcher.Describe().Contains("1.27"), "Launcher did not report the downgrade");
                bool warningShown = false;
                launcher.Launch(warning =>
                {
                    warningShown = warning.Contains("offline sign-in");
                    return false;
                });
                Check(warningShown && !File.Exists(output) && File.ReadAllText(social) == "original Social Club",
                    "Canceling the warning still changed Social Club or ran the game");

                bool runnerFailure = false;
                try { launcher.Launch(); }
                catch (IOException error) { runnerFailure = error.Message.Contains("code 17"); }
                Check(runnerFailure, "The game runner failure was not reported");
                Check(File.ReadAllLines(output).SequenceEqual(new[]
                    { prefix, game, Path.Combine(game, "GTAVLauncher.exe"), "-scOfflineOnly" }),
                    "The runner did not receive the expected executable, prefix and offline option");
                Check(File.ReadAllText(social) == "original Social Club",
                    "A failed launch left Social Club downgraded");
                string logs = Path.Combine(Settings.State, "launches");
                string failedLog = Directory.GetFiles(logs, "*.log").Single();
                string logText = File.ReadAllText(failedLog);
                Check(logText.Contains("fixture runner stdout") && logText.Contains("fixture runner stderr") &&
                    logText.Contains("exited with code 17"), "The launch log is missing runner output or failure details");

                string configuration = Path.Combine(transaction, "fixture-settings.xml");
                string manifestFile = Path.Combine(transaction, "fixture-manifest.xml");
                settings.ToXml().Save(configuration);
                new XDocument(new XElement("targets")).Save(manifestFile);
                Directory.Delete(cache, true);
                string savedArchive = Path.Combine(game, ".p127-linux-game/social-club.zip");
                string movedArchive = savedArchive + ".fixture";
                File.Move(savedArchive, movedArchive);
                bool archiveMissing = false;
                try { launcher.Verify(); }
                catch (IOException error) { archiveMissing = error.Message.Contains("Social Club component"); }
                Check(archiveMissing, "Verification did not report the missing saved Social Club component");
                File.Move(movedArchive, savedArchive);
                Write(runner, "#!/bin/sh\nexec \"$P127_TEST_GAME\" 3\n");
                string executable = Assembly.GetExecutingAssembly().Location;
                using (var parent = Process.Start(new ProcessStartInfo("mono",
                    "\"" + executable + "\" launch-fixture \"" + configuration + "\" \"" + cache +
                    "\" \"" + manifestFile + "\"") { UseShellExecute = false }))
                {
                    parent.WaitForExit();
                    Check(parent.ExitCode == 0, "The installed downgrade did not launch after the manifest and cache changed");
                }
                Check(File.ReadAllText(social) == "downgraded Social Club",
                    "Social Club was restored while the game process was running");
                bool recoveryBlocked = false;
                try { new Launcher(new Settings { Prefix = prefix }, _ => { }).RestoreSocialClub(); }
                catch (InvalidOperationException error) { recoveryBlocked = error.Message.Contains("Close GTA V"); }
                Check(recoveryBlocked, "Prefix-only recovery bypassed the active-game check");
                Check(SpinWait.SpinUntil(() =>
                {
                    try { return File.ReadAllText(social) == "original Social Club"; }
                    catch (IOException) { return false; }
                }, TimeSpan.FromSeconds(15)), "The watcher did not restore Social Club after the launcher and game exited");
                string successfulLog = Directory.GetFiles(logs, "*.log").Single(pathname => pathname != failedLog);
                Check(SpinWait.SpinUntil(() =>
                {
                    string record = File.ReadAllText(successfulLog);
                    return record.Contains("GTA V game process detected.") && record.Contains("Original Social Club restored.");
                }, TimeSpan.FromSeconds(3)), "The detached watcher did not record the game and recovery outcome");
                Check(!unrelated.HasExited, "The fixture game must stay active throughout the other session");
                Check(launcher.Describe().Contains("1.27"), "The watcher also restored the game files");
                launcher.Restore();
                Check(File.ReadAllText(Path.Combine(game, "GTA5.exe")) == "original game",
                    "Launcher restore did not restore the original game");
            }
            finally
            {
                if (unrelated != null)
                {
                    using (unrelated)
                    {
                        if (!unrelated.HasExited)
                            unrelated.Kill();
                        unrelated.WaitForExit();
                    }
                }
                Environment.SetEnvironmentVariable("PATH", path);
                Environment.SetEnvironmentVariable("P127_TEST_INVOCATION", null);
                Environment.SetEnvironmentVariable("P127_TEST_GAME", null);
            }
        }

        public static int Main(string[] args)
        {
            if (args.Length != 0 && args[0] == "--watch-social-club")
                return Program.Main(args);
            if (args.Length == 4 && args[0] == "launch-fixture")
            {
                var fixture = new Launcher(Settings.FromXml(XElement.Load(args[1])), _ => { },
                    new Components(args[2], XDocument.Load(args[3])));
                fixture.Launch();
                return 0;
            }
            if (args.Length == 3 && args[0] == "interrupt")
            {
                var install = new InstallationSwitch(args[1], "game");
                using (install.Lock())
                    install.Apply(SwitchInputs(args[2]), new XElement("settings"), progress =>
                    {
                        if (progress.StartsWith("Switching Update", StringComparison.Ordinal))
                            Environment.Exit(23);
                    });
                return 1;
            }
            if (args.Length == 2 && args[0] == "interrupt-restore")
            {
                var install = new InstallationSwitch(args[1], "game");
                using (install.Lock())
                    install.Restore(progress =>
                    {
                        if (progress == "Restoring gta5.EXE")
                            Environment.Exit(24);
                    });
                return 1;
            }

            string scratch = Path.Combine(Path.GetTempPath(), "p127-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                CheckSteamDiscovery(scratch);
                CheckSteamLaunchProgress(scratch);
                CheckManifests(scratch);
                CheckGameSwitch(scratch);
                CheckSocialClubSwitch(scratch);
                CheckPracticeSaves(scratch);
                CheckNoteFiles();
                CheckProfiles(scratch);
                CheckLaunchWorkflow(scratch);
                Console.WriteLine("Linux integration tests passed.");
                return 0;
            }
            finally
            {
                Directory.Delete(scratch, true);
            }
        }
    }
}
