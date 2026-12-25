using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Clawd Island Setup")]
[assembly: AssemblyProduct("Glass Island for Windows")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace ClawdIsland.Setup
{
    internal static class Installer
    {
        const string Name = "Clawd Island";
        const string Image = "ClawdIsland.exe";
        const string Product = "Glass Island for Windows";
#if SETUP_TEST
        // Only compiled into the isolated setup test. Never touch the live installation.
        static readonly string Home = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "setup-test");
        static readonly string Programs = Home;
#else
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
#endif
        static readonly string Folder = Path.Combine(Home, "ClawdStudio", "Island");
        static readonly string Target = Path.Combine(Folder, Image);
        static readonly string Shortcut = Path.Combine(Programs, Name + ".lnk");

        [STAThread]
        public static int Main(string[] args)
        {
            bool quiet = args.Contains("--quiet");
            bool remove = args.Contains("--uninstall");
            try
            {
                if (Home.Length == 0 || Programs.Length == 0)
                    throw new IOException("无法定位当前用户的应用目录或开始菜单。");
                if (args.Any(a => a != "--quiet" && a != "--uninstall" && a != "--no-start"))
                    throw new ArgumentException("可用选项为 --quiet、--no-start 和 --uninstall。");
                bool first;
                using (var guard = new Mutex(true, @"Local\ClawdStudio.GlassIsland.Installer", out first))
                {
                    if (!first) throw new IOException("已有一个安装程序在运行。");
                    bool present = File.Exists(Target);
                    if (!quiet)
                    {
                        Application.EnableVisualStyles();
                        if (present && !remove)
                        {
                            var choice = MessageBox.Show("已安装 Clawd Island。\n\n选「是」更新，选「否」进入卸载确认，选「取消」退出。", Name,
                                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                            if (choice == DialogResult.Cancel) return 0;
                            remove = choice == DialogResult.No;
                        }
                        if (remove && MessageBox.Show("卸载 Clawd Island 和开始菜单快捷方式？\n\n保留面板、会话、待办、日报和外观设置。", Name,
                            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return 0;
                        if (!remove && !present && MessageBox.Show("为当前用户安装 Clawd Island 并添加开始菜单快捷方式？\n\n" + Folder +
                            "\n\n会话和待办需要本机的 Clawd Studio Kit。", Name,
                            MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return 0;
                    }
                    if (present && FileVersionInfo.GetVersionInfo(Target).ProductName != Product)
                        throw new IOException("已有同名文件，已保留原文件。\n" + Target);
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                    bool linked = File.Exists(Shortcut);
                    dynamic link = shell.CreateShortcut(Shortcut);
                    if (linked && !String.Equals((string)link.TargetPath, Target, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("已有其他同名快捷方式，已保留原快捷方式。\n" + Shortcut);
                    if (remove)
                    {
                        if (present) { StopInstalled(); File.Delete(Target); }
                        if (linked) File.Delete(Shortcut);
                        if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any())
                            Directory.Delete(Folder);
                        if (!quiet) MessageBox.Show("已卸载 Clawd Island。", Name);
                    }
                    else
                    {
                        Directory.CreateDirectory(Folder);
                        Directory.CreateDirectory(Programs);
                        string temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
                        try
                        {
                            using (var body = Assembly.GetExecutingAssembly().GetManifestResourceStream(Image))
                            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                            {
                                if (body == null) throw new IOException("安装包缺少程序文件。");
                                body.CopyTo(file);
                            }
                            if (present) { StopInstalled(); File.Replace(temp, Target, null); }
                            else File.Move(temp, Target);
                        }
                        finally { if (File.Exists(temp)) File.Delete(temp); }
                        link.TargetPath = Target;
                        link.Arguments = "";
                        link.WorkingDirectory = Folder;
                        link.IconLocation = Target + ",0";
                        link.Description = "Clawd Studio 会话与待办";
                        link.Save();
                        if (!args.Contains("--no-start"))
                            using (Process.Start(new ProcessStartInfo(Target) { WorkingDirectory=Folder, UseShellExecute=false })) { }
                        else if (!quiet) MessageBox.Show("已安装。可从开始菜单打开 Clawd Island。", Name);
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(ex.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                else Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        // Never terminate unrelated windows or a portable copy at a different path.
        static void StopInstalled()
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Image)))
            using (process)
            {
                string path;
                try { path = process.MainModule.FileName; }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { continue; }
                if (!String.Equals(path, Target, StringComparison.OrdinalIgnoreCase)) continue;
                EventWaitHandle stop;
                if (EventWaitHandle.TryOpenExisting(@"Local\ClawdStudio.GlassIsland.Windows.v1.quit", out stop))
                    using (stop) stop.Set();
                if (!process.WaitForExit(5000)) throw new IOException("请先从托盘退出 Clawd Island，再重试。");
            }
        }
    }
}
