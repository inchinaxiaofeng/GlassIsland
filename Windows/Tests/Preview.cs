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
            data.Sessions[1]=new Session { Id="claude:00000000-0000-0000-0000-00000000000b",
                Source="claude", IsCli=true, Status="WAITING_FOR_APPROVAL", Workspace="Design",
                Title="根据评审意见调整桌面端样式", Preview="等待确认后继续运行界面测试。", UpdatedAt=now-60 };
            data.Inbox.Add(new InboxItem { Source="demo", Version="1", Title="确认新版灵动岛的验收清单",
                Url="https://applink.feishu.cn/client/chat/open?openChatId=oc_example&position=1",
                Level="P1", Project="Clawd Studio", Note="对照评审记录核对交互细节", Due="2026-12-25 14:30" });
            data.Todos.RemoveRange(2,2);
            foreach (var mode in new [] {"light","dark"})
            {
                view.palette=new Palette(mode=="dark");
                view.expanded=view.showTodos=view.editing=false;
                view.Capture(dir,mode+"-inbox-bar");
                view.expanded=true;
                var sessions=view.PreviewFrame();
                Capture(dir,mode+"-claude",sessions);
                view.showTodos=true;
                view.VerifyInboxTargets(data.Inbox[0]);
                var tasks=view.PreviewFrame();
                Capture(dir,mode+"-inbox",tasks);
                var pair=new StackPanel {Orientation=Orientation.Horizontal};
                sessions.VerticalAlignment=tasks.VerticalAlignment=VerticalAlignment.Top;
                pair.Children.Add(sessions);
                pair.Children.Add(tasks);
                Capture(dir,mode+"-overview",pair);
                view.originalItem=data.Inbox[0];
                view.originalMessage=new InboxOriginal {
                    Origin="产品联调 · 小林 · 12 月 25 日 10:20",
                    Text="新版灵动岛已经可以试用了。麻烦今天 14:30 前核对一下验收清单，重点看看浅色和深色模式下的会话卡片。\n\n有问题就在这里反馈，谢谢！"
                };
                view.Capture(dir,mode+"-original");
                view.ClearOriginal();
            }
            data.Inbox[0].Previous="确认验收清单";
            for (int i=1;i<7;i++)
                data.Inbox.Add(new InboxItem {Source="demo"+i,Version="1",Title="核对项目交付文档 "+i,Level="P2"});
            view.Capture(dir,"inbox-scroll");
            view.inboxOpen=false;
            view.Capture(dir,"inbox-folded");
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

        // Verify hit testing on the real template without opening Feishu or
        // making any changes to the user's inbox.
        void VerifyInboxTargets(InboxItem item)
        {
            var card=(Border)InboxCard(item);
            card.Measure(new Size(340,Double.PositiveInfinity));
            card.Arrange(new Rect(0,0,340,card.DesiredSize.Height));
            card.UpdateLayout();
            var layer=(Grid)card.Child;
            var link=(Button)layer.Children[0];
            AssertTarget(card,link,new Point(40,16));
            AssertTarget(card,link,new Point(300,16));
            int buttons=0;
            foreach (UIElement child in ((StackPanel)layer.Children[1]).Children)
            {
                var action=child as Button;
                if (action==null) continue;
                var middle=new Point(action.ActualWidth/2,action.ActualHeight/2);
                AssertTarget(card,action,action.TranslatePoint(middle,card));
                buttons++;
            }
            if (buttons!=3) throw new Exception("Missing preview, ignore or accept control");
        }

        static void AssertTarget(Border card,Button expected,Point at)
        {
            var hit=VisualTreeHelper.HitTest(card,at);
            var element=hit==null ? null : hit.VisualHit;
            while (element!=null && !(element is Button))
                element=VisualTreeHelper.GetParent(element);
            if (element!=expected) throw new Exception("Wrong inbox click target at "+at);
        }

        void Capture(string dir,string name)
        {
            Capture(dir,name,PreviewFrame());
        }

        Border PreviewFrame()
        {
            Render(false);
            var frame=new Border { Width=Width,Height=Height };
            Content=null;
            frame.Child=surface;
            return frame;
        }

        static void Capture(string dir,string name,FrameworkElement frame)
        {
            frame.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            frame.Arrange(new Rect(frame.DesiredSize));
            frame.UpdateLayout();
            var image=new RenderTargetBitmap((int)frame.ActualWidth*2,(int)frame.ActualHeight*2,192,192,PixelFormats.Pbgra32);
            image.Render(frame);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var stream=File.Create(System.IO.Path.Combine(dir,name+".png"))) png.Save(stream);
        }
    }
}
