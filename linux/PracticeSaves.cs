using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Project127.Linux
{
    internal sealed class PracticeSaves
    {
        private const string Root = "Project_127_Files/SupportFiles/SaveFiles/";
        private readonly string archive;
        private readonly Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.Ordinal);

        public PracticeSaves(string path)
        {
            archive = path;
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.EndsWith("/") || !name.StartsWith(Root, StringComparison.Ordinal))
                        continue;
                    string title = name.Substring(Root.Length);
                    Components.RelativePath(title);
                    entries.Add(title, entry.FullName);
                }
            }
            if (entries.Count == 0)
                throw new InvalidDataException("The practice save pack contains no saves.");
        }

        public string[] Titles()
        {
            return entries.Keys.OrderBy(title => title, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public void Extract(string title, string destination)
        {
            using (var zip = ZipFile.OpenRead(archive))
                zip.GetEntry(entries[title]).ExtractToFile(destination);
        }
    }
}
