using System;
using System.Windows.Forms;

namespace Project127.Linux
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 0)
            {
                bool watching = args[0] == "--watch-social-club" && (args.Length == 3 || args.Length == 4);
                string watcherLog = watching && args.Length == 4 ? args[3] : null;
                try
                {
                    if (watching)
                    {
                        Launcher.WatchSocialClub(args[1], args[2], watcherLog);
                        return 0;
                    }
                    if (args.Length != 1)
                        throw new ArgumentException("Usage: Project127.Linux.exe [status|downgrade|verify|restore|restore-social-club|launch]");
                    var launcher = new Launcher(Settings.Load(), Console.WriteLine);
                    switch (args[0])
                    {
                        case "status": Console.WriteLine(launcher.Describe()); break;
                        case "downgrade": launcher.Downgrade(); break;
                        case "verify": launcher.Verify(); break;
                        case "restore": launcher.Restore(); break;
                        case "restore-social-club": launcher.RestoreSocialClub(); break;
                        case "launch": launcher.Launch(); break;
                        default: throw new ArgumentException("Unknown command: " + args[0]);
                    }
                    return 0;
                }
                catch (Exception error)
                {
                    if (watching)
                        LaunchLog.Write(watcherLog, "Social Club recovery failed: " + error.Message);
                    Console.Error.WriteLine(error.Message);
                    return 1;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
