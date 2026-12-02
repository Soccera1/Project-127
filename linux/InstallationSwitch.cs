using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Project127.Linux
{
    internal enum InstallState
    {
        Original,
        Downgraded,
        Interrupted
    }

    internal sealed class InstallationSwitch
    {
        private readonly string root;
        private readonly string workspace;
        private string Journal => Path.Combine(workspace, "journal.xml");
        private string Ready => Path.Combine(workspace, "ready");
        private string SocialClubArchive => Path.Combine(workspace, "social-club.zip");

        public InstallationSwitch(string directory, string label)
        {
            root = Path.GetFullPath(directory).TrimEnd('/');
            workspace = Path.Combine(root, ".p127-linux-" + label);
        }

        public IDisposable Lock(bool wait = false)
        {
            return FileSystem.Lock(workspace + ".lock", wait);
        }

        public InstallState State()
        {
            if (FileSystem.IsLink(workspace) || File.Exists(workspace))
                throw new IOException("Unexpected entry: " + workspace);
            if (File.Exists(Ready))
                return InstallState.Downgraded;
            return Directory.Exists(workspace) ? InstallState.Interrupted : InstallState.Original;
        }

        public XElement Metadata()
        {
            return File.Exists(Journal) ? XElement.Load(Journal).Element("settings") : null;
        }

        private string Item(string directory, int index)
        {
            return Path.Combine(workspace, directory, index.ToString());
        }

        public void Apply(IDictionary<string, string> files, XElement metadata, Action<string> report,
            string socialClubArchive = null)
        {
            if (State() != InstallState.Original)
                throw new InvalidOperationException("Restore the original installation before switching versions.");

            var directories = new HashSet<string>();
            var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = files.Select(file =>
            {
                string destination = FileSystem.Find(root, file.Key);
                if (!destinations.Add(destination))
                    throw new IOException("Duplicate destination: " + destination);
                bool original = FileSystem.Exists(destination);
                if (original && Directory.Exists(destination) != Directory.Exists(file.Value))
                    throw new IOException("Unexpected file type: " + destination);
                string parent = Path.GetDirectoryName(destination);
                while (!Directory.Exists(parent))
                {
                    if (File.Exists(parent))
                        throw new IOException("Expected a directory: " + parent);
                    directories.Add(parent.Substring(root.Length + 1));
                    parent = Path.GetDirectoryName(parent);
                }
                return new
                {
                    Source = file.Value,
                    Destination = destination,
                    Relative = destination.Substring(root.Length + 1),
                    Original = original
                };
            }).ToArray();

            Directory.CreateDirectory(workspace);
            try
            {
                Directory.CreateDirectory(Path.Combine(workspace, "staged"));
                Directory.CreateDirectory(Path.Combine(workspace, "original"));
                Directory.CreateDirectory(Path.Combine(workspace, "replaced"));
                for (int index = 0; index < entries.Length; index++)
                {
                    report("Preparing " + entries[index].Relative);
                    FileSystem.CopyForSwitch(entries[index].Source, Item("staged", index));
                }
                if (socialClubArchive != null)
                {
                    report("Saving the verified Social Club component with this downgrade.");
                    FileSystem.CopyForSwitch(socialClubArchive, SocialClubArchive);
                    string checksum = Components.Md5(SocialClubArchive);
                    if (checksum != Path.GetFileName(socialClubArchive))
                        throw new InvalidDataException("The Social Club component changed during the switch.");
                    metadata.SetElementValue("socialClubHash", checksum);
                }
                // The staged payload and journal must reach disk before the active installation changes.
                FileSystem.SyncDirectory(Path.Combine(workspace, "staged"));
                var journal = new XElement("switch", new XAttribute("recovery", Guid.NewGuid().ToString("N")), metadata,
                    new XElement("files", entries.Select((entry, index) => new XElement("file",
                        new XAttribute("path", entry.Relative), new XAttribute("original", entry.Original),
                        Directory.Exists(Item("staged", index)) ? null :
                            new XAttribute("componentHash", Components.Md5(Item("staged", index)))))),
                    new XElement("directories", directories.Select(path => new XElement("directory", path))));
                FileSystem.WriteAtomic(Journal, journal.ToString());
                FileSystem.SyncDirectory(root);

                for (int index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    report("Switching " + entry.Relative);
                    FileSystem.CreateDirectoryDurably(Path.GetDirectoryName(entry.Destination));
                    if (entry.Original)
                        FileSystem.RenameDurably(entry.Destination, Item("original", index));
                    FileSystem.RenameDurably(Item("staged", index), entry.Destination);
                }
                FileSystem.WriteAtomic(Ready, "");
            }
            catch (Exception failure)
            {
                try
                {
                    Restore(report);
                }
                catch (Exception recovery)
                {
                    throw new IOException(failure.Message + Environment.NewLine +
                        "Automatic recovery failed. Use Restore original files. " + recovery.Message, recovery);
                }
                throw;
            }
        }

        public void VerifyFiles(Action<string> report)
        {
            if (State() != InstallState.Downgraded)
                throw new InvalidOperationException("Verification requires a complete Project 1.27 downgrade.");
            var entries = XElement.Load(Journal).Element("files")?.Elements("file").ToArray();
            if (entries == null || entries.Length == 0)
                throw new InvalidDataException("The downgrade journal has no installed game files.");
            foreach (var item in entries)
            {
                string relative = Components.RelativePath((string)item.Attribute("path"));
                string path = FileSystem.Find(root, relative);
                string expected = (string)item.Attribute("componentHash");
                report("Verifying " + relative);
                if (path != Path.Combine(root, relative) || !File.Exists(path) ||
                    !string.Equals(Components.Md5(path), expected, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("A downgraded file is missing or has changed: " + relative +
                        ". Restore original files and apply the downgrade again.");
            }
        }

        public string VerifiedSocialClubArchive(XElement metadata, Action<string> report)
        {
            string expected = (string)metadata?.Element("socialClubHash");
            if (expected == null)
                return null;
            report("Verifying the saved Social Club component.");
            if (FileSystem.IsLink(SocialClubArchive) || !File.Exists(SocialClubArchive) ||
                !string.Equals(Components.Md5(SocialClubArchive), expected, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The saved Social Club component is missing or has changed. " +
                    "Restore original files and apply the downgrade again.");
            return SocialClubArchive;
        }

        public void Restore(Action<string> report)
        {
            if (State() == InstallState.Original)
                return;
            File.Delete(Ready);
            FileSystem.SyncDirectory(workspace);
            if (File.Exists(Journal))
            {
                var journal = XElement.Load(Journal);
                var files = journal.Element("files").Elements("file").ToArray();
                for (int index = files.Length - 1; index >= 0; index--)
                {
                    string relative = Components.RelativePath((string)files[index].Attribute("path"));
                    string destination = Path.Combine(root, relative);
                    if (FileSystem.Find(root, relative) != destination)
                        throw new IOException("The capitalization of " + destination + " changed during the switch.");
                    string original = Item("original", index);
                    bool hasOriginal = FileSystem.Exists(original);
                    bool wasNew = !(bool)files[index].Attribute("original");
                    if (!hasOriginal && !(wasNew && !FileSystem.Exists(Item("staged", index))))
                        continue;
                    report("Restoring " + relative);
                    if (FileSystem.Exists(destination))
                    {
                        string replaced = Item("replaced", index);
                        if (FileSystem.Exists(replaced))
                            throw new IOException("File recreated during restore: " + destination);
                        FileSystem.RenameDurably(destination, replaced);
                    }
                    if (hasOriginal)
                        FileSystem.RenameDurably(original, destination);
                }
                PreserveChanges(journal, files, report);
                foreach (string relative in journal.Element("directories").Elements("directory")
                    .Select(item => Components.RelativePath(item.Value)).OrderByDescending(path => path.Length))
                {
                    string directory = FileSystem.Find(root, relative);
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                        FileSystem.SyncDirectory(Path.GetDirectoryName(directory));
                    }
                }
            }
            string retired = workspace + ".restored";
            if (Directory.Exists(retired))
                Directory.Delete(retired, true);
            FileSystem.RenameDurably(workspace, retired);
            Directory.Delete(retired, true);
            FileSystem.SyncDirectory(root);
        }

        private void PreserveChanges(XElement journal, XElement[] files, Action<string> report)
        {
            string identifier = (string)journal.Attribute("recovery");
            if (identifier == null)
                return;
            Guid recoveryId;
            if (!Guid.TryParseExact(identifier, "N", out recoveryId))
                throw new InvalidDataException("Invalid recovery directory identifier.");
            string recovery = workspace + ".recovery-" + recoveryId.ToString("N");
            for (int index = 0; index < files.Length; index++)
            {
                string expected = (string)files[index].Attribute("componentHash");
                string replaced = Item("replaced", index);
                if (expected == null || !FileSystem.Exists(replaced) ||
                    (File.Exists(replaced) && Components.Md5(replaced) == expected))
                    continue;
                string relative = Components.RelativePath((string)files[index].Attribute("path"));
                string destination = FileSystem.Find(recovery, relative);
                FileSystem.CreateDirectoryDurably(Path.GetDirectoryName(destination));
                FileSystem.RenameDurably(replaced, destination);
                report("Kept externally modified file at " + destination);
            }
        }
    }
}
