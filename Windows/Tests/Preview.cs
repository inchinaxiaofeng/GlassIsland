// Offline preview tool. Compile with the other source files and /main:ClawdIsland.Island.
// The test window is never shown, so it does not poll the HUD or create a tray icon.
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string dir=args[0];
            Directory.CreateDirectory(dir);
            new Application();
            var view=new Island { loadedOnce=true,online=true };
            var data=view.state;
            double now=(DateTime.UtcNow-Epoch).TotalSeconds;
            data.Sessions.Add(new Session { Id="a", Source="codex", Status="RUNNING", Workspace=@"dev\Clawd Studio",
                Title="检查桌面面板的折叠与展开交互", StartedAt=now-87 });
            data.Sessions.Add(new Session { Id="b", Source="antigravity", Status="BG_WAIT", Workspace="Design",
                Title="同步今天的设计稿与联调进度", Preview="对照浅色和深色两套配色，整理评审意见。", StartedAt=now-234 });
            data.Sessions.Add(new Session { Id="c", Source="codex", Status="DONE", Unread=true, Workspace="Clawd Studio",
                Title="补齐会话说明和回归用例", UpdatedAt=now-1560 });
            data.Todos.Add(new Todo { Id=1, Title="确认 Windows 安装包", Priority="P0",Due="15:00",DueState="soon" });
            data.Todos.Add(new Todo { Id=2, Title="整理设计评审记录", Priority="P1",Due="16:30" });
            data.Todos.Add(new Todo { Id=3, Title="复盘今天的工作", Priority="P2",Daily=true });
            data.Todos.Add(new Todo { Id=4, Title="同步测试结果", Priority="P1", Done=true });
            foreach (var mode in new [] {"light","dark"})
            {
                view.palette=new Palette(mode=="dark");
                view.expanded=view.showTodos=view.editing=false;
                view.Capture(dir,mode+"-bar");
                view.expanded=true;
                view.Capture(dir,mode+"-sessions");
                view.showTodos=true;
                view.Capture(dir,mode+"-tasks");
                view.editing=true;
                view.Capture(dir,mode+"-editor");
            }
            view.expanded=view.showTodos=view.editing=false;
            view.online=false;
            view.Capture(dir,"offline");
            view.online=true;
            view.state=new Snapshot();
            view.Capture(dir,"empty-bar");
            view.expanded=true;
            view.Capture(dir,"empty");
            view.hud.Dispose();
        }

        void Capture(string dir,string name)
        {
            Render(false);
            var frame=new Border { Width=Width,Height=Height };
            Content=null;
            frame.Child=surface;
            frame.Measure(new Size(Width,Height));
            frame.Arrange(new Rect(0,0,Width,Height));
            frame.UpdateLayout();
            var image=new RenderTargetBitmap((int)Width*2,(int)Height*2,192,192,PixelFormats.Pbgra32);
            image.Render(frame);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var stream=File.Create(System.IO.Path.Combine(dir,name+".png"))) png.Save(stream);
        }
    }
}
