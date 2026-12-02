using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Project127.Linux
{
    internal sealed class SteamInstallation
    {
        public Settings Configuration { get; }
        public bool IsFlatpak { get; }
        public string ClientRoot { get; }

        public SteamInstallation(string game, string prefix, string clientRoot, bool isFlatpak)
        {
            Configuration = new Settings { Game = game, Prefix = prefix };
            ClientRoot = clientRoot;
            IsFlatpak = isFlatpak;
        }
    }

    internal sealed class Settings
    {
        public const string SteamAppId = "271590";
        public static readonly string[] Retailers = { "Steam", "Rockstar" };
        public static readonly string[] Versions = { "124", "127", "129" };
        public static readonly string[] Runners = { "steam", "umu-run", "wine" };
        private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private static readonly string Config = Path.Combine(Xdg("XDG_CONFIG_HOME", ".config"), "project-127", "settings.xml");
        public static readonly string Cache = Path.Combine(Xdg("XDG_CACHE_HOME", ".cache"), "project-127");
        public static readonly string State = Path.Combine(Xdg("XDG_STATE_HOME", ".local/state"), "project-127");

        public string Game { get; set; } = "";
        public string Prefix { get; set; } = "";
        public string Retailer { get; set; } = "Steam";
        public string Version { get; set; } = "127";
        public string Runner { get; set; } = "steam";

        private static string Xdg(string variable, string fallback)
        {
            string path = Environment.GetEnvironmentVariable(variable);
            return path != null && path.StartsWith("/", StringComparison.Ordinal) ? path : Path.Combine(Home, fallback);
        }

        public static Settings Load()
        {
            if (File.Exists(Config))
                return FromXml(XElement.Load(Config));
            return Discover() ?? new Settings();
        }

        public static Settings FromXml(XElement xml)
        {
            return new Settings
            {
                Game = (string)xml.Element("game") ?? "",
                Prefix = (string)xml.Element("prefix") ?? "",
                Retailer = (string)xml.Element("retailer") ?? "Steam",
                Version = (string)xml.Element("version") ?? "127",
                Runner = (string)xml.Element("runner") ?? "steam"
            };
        }

        public XElement ToXml()
        {
            return new XElement("settings", new XElement("game", Game), new XElement("prefix", Prefix),
                new XElement("retailer", Retailer), new XElement("version", Version), new XElement("runner", Runner));
        }

        public void Save()
        {
            FileSystem.WriteAtomic(Config, ToXml().ToString());
        }

        private static Dictionary<string, object> ReadVdf(string path)
        {
            var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<Dictionary<string, object>>();
            stack.Push(root);
            string key = null;
            foreach (Match token in Regex.Matches(File.ReadAllText(path), @"//[^\r\n]*|""((?:\\.|[^""\\])*)""|[{}]"))
            {
                if (token.Groups[1].Success)
                {
                    string value = token.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
                    if (key == null)
                        key = value;
                    else
                    {
                        stack.Peek()[key] = value;
                        key = null;
                    }
                }
                else if (token.Value == "{" && key != null)
                {
                    var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    stack.Peek()[key] = child;
                    stack.Push(child);
                    key = null;
                }
                else if (token.Value == "}" && stack.Count > 1)
                    stack.Pop();
            }
            return root;
        }

        private static IEnumerable<string> Libraries(string steam)
        {
            yield return steam;
            string file = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(file))
                yield break;
            object folders;
            if (!ReadVdf(file).TryGetValue("libraryfolders", out folders))
                yield break;
            var libraries = folders as Dictionary<string, object>;
            if (libraries == null)
                yield break;
            foreach (var library in libraries.Where(entry => int.TryParse(entry.Key, out _)))
            {
                var section = library.Value as Dictionary<string, object>;
                object location;
                string path = section == null ? library.Value as string :
                    section.TryGetValue("path", out location) ? location as string : null;
                if (path != null && path.StartsWith("/", StringComparison.Ordinal))
                    yield return path;
            }
        }

        public static Settings Discover()
        {
            return SteamInstallations().FirstOrDefault()?.Configuration;
        }

        public static IEnumerable<SteamInstallation> SteamInstallations()
        {
            return SteamLibrary(Xdg("XDG_DATA_HOME", ".local/share") + "/Steam", false)
                .Concat(SteamLibrary(Path.Combine(Home, ".steam/steam"), false))
                .Concat(SteamLibrary(Path.Combine(Home, ".var/app/com.valvesoftware.Steam/data/Steam"), true));
        }

        internal static IEnumerable<SteamInstallation> SteamLibrary(string root, bool isFlatpak)
        {
            foreach (string library in Libraries(root).Distinct())
            {
                string apps = Path.Combine(library, "steamapps");
                string manifest = Path.Combine(apps, "appmanifest_" + SteamAppId + ".acf");
                if (!File.Exists(manifest))
                    continue;
                object app;
                if (!ReadVdf(manifest).TryGetValue("AppState", out app))
                    continue;
                var section = app as Dictionary<string, object>;
                object installDir;
                if (section == null || !section.TryGetValue("installdir", out installDir))
                    continue;
                var installName = installDir as string;
                if (string.IsNullOrWhiteSpace(installName) || Path.GetFileName(installName) != installName ||
                    installName == "." || installName == "..")
                    continue;
                string game = Path.Combine(apps, "common", installName);
                if (!Directory.Exists(game))
                    continue;
                string prefix = Path.Combine(apps, "compatdata", SteamAppId, "pfx");
                if (!Directory.Exists(prefix))
                    prefix = Path.Combine(root, "steamapps", "compatdata", SteamAppId, "pfx");
                yield return new SteamInstallation(game, prefix, root, isFlatpak);
            }
        }

        internal static SteamInstallation MatchSteamInstallation(IEnumerable<SteamInstallation> installations,
            string game, string prefix)
        {
            return installations.FirstOrDefault(install =>
                Directory.Exists(install.Configuration.Prefix) &&
                FileSystem.CanonicalPath(install.Configuration.Game) == game &&
                FileSystem.CanonicalPath(install.Configuration.Prefix) == prefix);
        }
    }
}
