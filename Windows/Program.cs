using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyTitle("Clawd Island")]
[assembly: System.Reflection.AssemblyProduct("Glass Island for Windows")]
[assembly: System.Reflection.AssemblyVersion("1.9.0.0")]

namespace ClawdIsland
{
    internal static class Program
    {
        const string Key = @"Local\ClawdStudio.GlassIsland.Windows.v1";
        [STAThread]
        public static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            // A tiny layered window should not keep a discrete GPU awake.
            System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            bool quit = args.Contains("--quit");
            bool first;
            using (var instance = new Mutex(true, Key, out first))
            using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, Key+".quit"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Key+".show"))
            {
                if (!first)
                {
                    (quit ? stop : show).Set();
                    return 0;
                }
                if (quit) return 0;
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var window = new Island();
                var listener = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
                listener.Tick += delegate {
                    if (stop.WaitOne(0)) window.Close();
                    else if (show.WaitOne(0)) window.Expand(false);
                };
                listener.Start();
                int result = app.Run(window);
                listener.Stop();
                return result;
            }
        }
    }

    internal sealed partial class Island : Window
    {
        Forms.NotifyIcon tray;
        Drawing.Icon icon;
        bool requestedStart;
        string theme = "system";
        static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly string Settings = Path.Combine(Profile,".config","clawd-studio","island-theme.txt");

        void OpenPage(bool reports)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("http://127.0.0.1:23338/" + (reports ? "reports/" : "")) {
                    UseShellExecute=true })) { }
                Collapse();
            }
            catch (Exception) { Notice("无法打开默认浏览器"); }
        }

        // Ask the installed kit to start the loopback HUD, once per application
        // launch. A deliberate agy-stop will not be undone by a background poll.
        void StartHud()
        {
            requestedStart = true;
            var script = Path.Combine(Profile,".local","share","clawd-studio","bin","agy-start.cmd");
            if (!File.Exists(script)) { Notice("请先安装 Windows 版 Clawd Studio Kit"); return; }
            try
            {
                using (Process.Start(new ProcessStartInfo {
                    FileName=Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                    Arguments="/d /s /c \"\"" + script + "\" --no-open\"",
                    CreateNoWindow=true, UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(script)
                })) { }
            }
            catch (Exception) { Notice("启动失败，请检查 agy-start 命令"); }
        }

        void ReadTheme()
        {
            try
            {
                string choice = File.ReadAllText(Settings).Trim();
                if (choice=="light" || choice=="dark") theme=choice;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            palette=new Palette(theme=="system" ? Art.SystemDark() : theme=="dark");
        }

        void Theme(string choice)
        {
            theme=choice;
            palette=new Palette(theme=="system" ? Art.SystemDark() : theme=="dark");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Settings));
                File.WriteAllText(Settings,theme);
            }
            catch (Exception) { Notice("无法保存外观偏好"); }
            Render(false);
        }

        void CreateTray()
        {
            icon = Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            tray = new Forms.NotifyIcon {
                Icon=icon ?? Drawing.SystemIcons.Application, Text="Clawd Island", Visible=true
            };
            var menu = new Forms.ContextMenuStrip { ShowImageMargin=false };
            menu.Items.Add("展开会话",null,delegate { Expand(false); });
            menu.Items.Add("查看待办",null,delegate { Expand(true); });
            if (mailEnabled)
            {
                menu.Items.Add("查看 Agent Mail",null,delegate { ExpandMail(); });
                menu.Items.Add("打开邮件工作台",null,delegate { OpenMailWeb(true); });
                menu.Items.Add("启动本机邮箱服务",null,delegate { StartMailWeb(); });
            }
            menu.Items.Add("回到屏幕顶部",null,delegate { desktop.Reset(); Collapse(); });
            var style = new Forms.ToolStripMenuItem("外观");
            foreach (string item in new [] {"system","light","dark"})
            {
                var choice=item;
                var entry=new Forms.ToolStripMenuItem(choice=="system" ? "跟随系统" : choice=="dark" ? "深色" : "浅色");
                entry.Click += delegate { Theme(choice); };
                style.DropDownOpening += delegate { entry.Checked = theme==choice; };
                style.DropDownItems.Add(entry);
            }
            menu.Items.Add(style);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("打开网页面板",null,delegate { OpenPage(false); });
            menu.Items.Add("日报中心",null,delegate { OpenPage(true); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出灵动岛",null,delegate { Close(); });
            tray.ContextMenuStrip=menu;
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) {
                if (e.Button==Forms.MouseButtons.Left) Expand(false);
            };
        }

        void DisposeTray()
        {
            if (tray!=null)
            {
                tray.Visible=false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
            }
            if (icon!=null) icon.Dispose();
        }
    }
}
