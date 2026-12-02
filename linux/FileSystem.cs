using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Project127.Linux
{
    internal static class FileSystem
    {
        [DllImport("libc", EntryPoint = "rename", SetLastError = true)]
        private static extern int RenameNative(string source, string destination);

        [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
        private static extern int Flock(int descriptor, int operation);

        [DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
        private static extern IntPtr RealPath(string path, IntPtr buffer);

        [DllImport("libc", EntryPoint = "free")]
        private static extern void Free(IntPtr buffer);

        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int Chmod(string path, uint mode);

        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        private static extern int Open(string path, int flags);

        [DllImport("libc", EntryPoint = "write", SetLastError = true)]
        private static extern IntPtr Write(int descriptor, byte[] bytes, UIntPtr count);

        [DllImport("libc", EntryPoint = "close")]
        private static extern int Close(int descriptor);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        private static extern int Fsync(int descriptor);

        public static void RestrictToOwner(string path)
        {
            const uint ownerReadWrite = 0x180;
            if (Chmod(path, ownerReadWrite) != 0)
                throw new IOException("Could not restrict the launch log to its owner. " +
                    new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        public static void AppendExisting(string path, string message)
        {
            const int writeOnly = 1;
            const int append = 0x400;
            const int closeOnExec = 0x80000;
            int file = Open(path, writeOnly | append | closeOnExec);
            if (file < 0)
                throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message);
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(message);
                if (Write(file, data, new UIntPtr((uint)data.Length)).ToInt64() != data.Length)
                    throw new IOException("Could not append the complete launch log record.");
            }
            finally
            {
                Close(file);
            }
        }

        public static string CanonicalPath(string path)
        {
            IntPtr resolved = RealPath(path, IntPtr.Zero);
            if (resolved == IntPtr.Zero)
                throw new IOException("Could not resolve " + path + ". " +
                    new Win32Exception(Marshal.GetLastWin32Error()).Message);
            try
            {
                return Marshal.PtrToStringAnsi(resolved);
            }
            finally
            {
                Free(resolved);
            }
        }

        public static void Rename(string source, string destination)
        {
            if (RenameNative(source, destination) != 0)
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException("Could not move " + source + " to " + destination + ". " +
                    new Win32Exception(error).Message);
            }
        }

        public static void SyncDirectory(string path)
        {
            const int closeOnExec = 0x80000;
            int descriptor = Open(path, closeOnExec);
            if (descriptor < 0)
                throw new IOException("Could not open directory " + path + ". " +
                    new Win32Exception(Marshal.GetLastWin32Error()).Message);
            try
            {
                if (Fsync(descriptor) == 0)
                    return;
                int error = Marshal.GetLastWin32Error();
                // Some mounted filesystems do not implement fsync on directory handles.
                const int invalidArgument = 22;
                const int operationNotSupported = 95;
                if (error != invalidArgument && error != operationNotSupported)
                    throw new IOException("Could not flush directory " + path + ". " +
                        new Win32Exception(error).Message);
            }
            finally
            {
                Close(descriptor);
            }
        }

        public static void RenameDurably(string source, string destination)
        {
            Rename(source, destination);
            string destinationDirectory = Path.GetDirectoryName(destination);
            string sourceDirectory = Path.GetDirectoryName(source);
            SyncDirectory(destinationDirectory);
            if (sourceDirectory != destinationDirectory)
                SyncDirectory(sourceDirectory);
        }

        public static void CreateDirectoryDurably(string path)
        {
            if (Directory.Exists(path))
                return;
            string parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent))
                throw new IOException("Could not resolve the parent directory of " + path);
            CreateDirectoryDurably(parent);
            Directory.CreateDirectory(path);
            SyncDirectory(parent);
        }

        public static bool IsLink(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        public static FileStream Lock(string path, bool wait = false)
        {
            if (IsLink(path))
                throw new IOException("Unexpected symbolic link: " + path);
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            if (Flock(stream.SafeFileHandle.DangerousGetHandle().ToInt32(), wait ? 2 : 2 | 4) == 0)
                return stream;
            int error = Marshal.GetLastWin32Error();
            stream.Dispose();
            throw new IOException("Could not lock " + path + ". " + new Win32Exception(error).Message);
        }

        public static string Find(string root, string relative)
        {
            string path = root;
            foreach (string part in Components.RelativePath(relative).Split(Path.DirectorySeparatorChar))
            {
                var matches = Directory.Exists(path)
                    ? Directory.EnumerateFileSystemEntries(path)
                        .Where(entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase))
                        .Take(2).ToArray()
                    : new string[0];
                if (matches.Length > 1)
                    throw new IOException("Multiple case variants of " + Path.Combine(path, part));
                path = matches.Length == 1 ? matches[0] : Path.Combine(path, part);
                if (IsLink(path))
                    throw new IOException("Cannot modify a symbolic link: " + path);
            }
            return path;
        }

        public static void WriteAtomic(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                {
                    byte[] data = Encoding.UTF8.GetBytes(content);
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                RenameDurably(temporary, path);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        public static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        public static void CopyForSwitch(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(destination, FileMode.CreateNew))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                return;
            }
            Directory.CreateDirectory(destination);
            foreach (string entry in Directory.EnumerateFileSystemEntries(source))
                CopyForSwitch(entry, Path.Combine(destination, Path.GetFileName(entry)));
            SyncDirectory(destination);
        }
    }
}
