using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace Project127.Linux
{
    internal sealed class Components
    {
        private readonly string cache;
        private readonly Dictionary<string, XElement> assemblies;
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false
        }) { Timeout = TimeSpan.FromMinutes(30) };

        public Components(string cacheDirectory)
            : this(cacheDirectory, PackagedManifest())
        {
        }

        internal Components(string cacheDirectory, XDocument manifest)
        {
            cache = cacheDirectory;
            assemblies = manifest.Root.Elements("subassembly").ToDictionary(item => (string)item.Attribute("name"));
        }

        private static XDocument PackagedManifest()
        {
            using (var manifest = typeof(Components).Assembly.GetManifestResourceStream("DownloadManager.xml"))
                return XDocument.Load(manifest);
        }

        internal static string RelativePath(string name)
        {
            var parts = name.Replace('\\', '/').Split('/');
            if (parts.Any(part => part.Length == 0 || part == "." || part == ".." || part.Contains(":")))
                throw new InvalidDataException("Invalid component path: " + name);
            return Path.Combine(parts);
        }

        internal static string Md5(string path)
        {
            using (var hash = MD5.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static IEnumerable<KeyValuePair<string, XElement>> Files(XElement assembly, string prefix = "")
        {
            foreach (var item in assembly.Elements())
            {
                if (item.Name != "file" && item.Name != "folder")
                    continue;
                var path = Path.Combine(prefix, RelativePath((string)item.Attribute("name")));
                if (item.Name == "file")
                    yield return new KeyValuePair<string, XElement>(path, item);
                else
                    foreach (var child in Files(item, path))
                        yield return child;
            }
        }

        private XElement Resolve(XElement item)
        {
            var visited = new HashSet<string>();
            while (string.Equals((string)item.Attribute("linked"), "true", StringComparison.OrdinalIgnoreCase))
            {
                string name = (string)item.Attribute("subassembly");
                string filename = (string)item.Attribute("name");
                if (!visited.Add(name))
                    throw new InvalidDataException("Circular component link for " + filename);
                item = Files(assemblies[name]).Single(file =>
                    string.Equals(Path.GetFileName(file.Key), filename, StringComparison.OrdinalIgnoreCase)).Value;
            }
            return item;
        }

        internal Dictionary<string, XElement> GameManifest(string retailer, string version)
        {
            return Files(assemblies["AM_" + version + "_" + retailer.ToUpperInvariant()])
                .ToDictionary(file => file.Key, file => Resolve(file.Value), StringComparer.OrdinalIgnoreCase);
        }

        public bool IsKnownDowngrade(string executable)
        {
            string actual = Md5(executable);
            return assemblies.Values.Where(item => ((string)item.Attribute("name")).StartsWith("AM_") ||
                    ((string)item.Attribute("name")).EndsWith("_DR490N") ||
                    (string)item.Attribute("name") == "STANDARD_BASE")
                .SelectMany(item => Files(item))
                .Where(file => file.Key.Equals("GTA5.exe", StringComparison.OrdinalIgnoreCase))
                .Any(file => string.Equals((string)Resolve(file.Value).Element("hash"), actual,
                    StringComparison.OrdinalIgnoreCase));
        }

        private string Fetch(XElement entry, Action<string> report)
        {
            string hash = ((string)entry.Element("hash")).ToLowerInvariant();
            if (hash.Length != 32 || hash.Any(character => !Uri.IsHexDigit(character)))
                throw new InvalidDataException("Invalid checksum in the download manifest.");
            string cached = Path.Combine(cache, hash);
            if (File.Exists(cached) && Md5(cached) == hash)
                return cached;

            Directory.CreateDirectory(cache);
            var failures = new List<string>();
            foreach (var mirror in entry.Elements("mirror"))
            {
                var url = new Uri(mirror.Value.Trim());
                if (url.Scheme != "http" && url.Scheme != "https")
                    continue;
                var secureUrl = new UriBuilder(url) { Scheme = "https", Port = -1 }.Uri;
                string temporary = cached + "." + Guid.NewGuid().ToString("N");
                try
                {
                    report("Downloading " + Path.GetFileName(url.LocalPath));
                    using (var response = Http.GetAsync(secureUrl, HttpCompletionOption.ResponseHeadersRead)
                        .GetAwaiter().GetResult())
                    {
                        response.EnsureSuccessStatusCode();
                        using (var input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                        using (var output = new FileStream(temporary, FileMode.CreateNew))
                            input.CopyTo(output);
                    }
                    if (Md5(temporary) != hash)
                        throw new InvalidDataException("Download checksum differs from the manifest.");
                    FileSystem.Rename(temporary, cached);
                    return cached;
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException || error is HttpRequestException ||
                    error is System.Threading.Tasks.TaskCanceledException)
                {
                    failures.Add(error.Message);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            throw new IOException("Could not download component " + hash + Environment.NewLine +
                string.Join(Environment.NewLine, failures));
        }

        public Dictionary<string, string> PrepareGame(string retailer, string version, Action<string> report)
        {
            return GameManifest(retailer, version).ToDictionary(file => file.Key, file =>
            {
                report("Checking " + file.Key);
                return Fetch(file.Value, report);
            });
        }

        public string PreparePracticeSaves(Action<string> report)
        {
            return Fetch(assemblies["ADDITIONAL_SAVEFILES"], report);
        }

        public string FetchSocialClub(Action<string> report)
        {
            return Fetch(assemblies["SOCIALCLUB_1178"], report);
        }

        public static string ExtractSocialClub(string archive, string directory)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dlls = new List<string>();
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    string relative = RelativePath(entry.FullName.TrimEnd('/', '\\'));
                    if (entry.Name.Length == 0)
                        continue;
                    if (!names.Add(relative))
                        throw new InvalidDataException("Duplicate archive file: " + relative);
                    string destination = Path.Combine(directory, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    entry.ExtractToFile(destination);
                    if (entry.Name.Equals("socialclub.dll", StringComparison.OrdinalIgnoreCase))
                        dlls.Add(Path.GetDirectoryName(destination));
                }
            }
            if (dlls.Count != 1)
                throw new InvalidDataException("The Social Club archive must contain one socialclub.dll.");
            return dlls[0];
        }
    }
}
