using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Edge=ClawdIsland.Desktop.Edge;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ClawdIsland
{
    internal sealed partial class Island : Window
    {
        readonly Hud hud = new Hud();
        readonly DispatcherTimer beat = new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer messageTimeout = new DispatcherTimer { Interval=TimeSpan.FromSeconds(3.5) };
        readonly Dictionary<TextBlock,double> runningClocks = new Dictionary<TextBlock,double>();
        static readonly DateTime Epoch = new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        Desktop desktop;
        Palette palette;
        Snapshot state = new Snapshot();
        bool online, loadedOnce, expanded, showTodos, wide, closed, working, polling, dragging;
        int revision;
        bool pendingLayout, resizing;
        Size panelSize=Size.Empty;
        static string PanelSizeFile { get { return System.IO.Path.Combine(Profile,".config","clawd-studio","island-size.txt"); } }
        ScrollViewer scroll;
        TextBlock timer;
        Grid surface;
        string message = "";
        int focusId;
        DateTime deadline;
        bool editing, daily;
        bool inboxOpen=true;
        const int InboxPage=4;
        int inboxLimit=InboxPage;
        string draft = "", priority = "P1";

        internal Island()
        {
            Title="Clawd Island";
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            WindowStartupLocation=WindowStartupLocation.Manual;
            ShowActivated=false;
            ShowInTaskbar=false;
            SizeToContent=SizeToContent.Manual;
            Topmost=true;
            Width=196;
            Height=58;
            FontFamily=Art.Typeface;
            UseLayoutRounding=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            ReadTheme();
            SourceInitialized += delegate {
                desktop=new Desktop(this);
                panelSize=Desktop.ReadPanelSize(PanelSizeFile);
                desktop.DisplayChanged += delegate {
                    if (theme=="system") palette=new Palette(Art.SystemDark());
                    Render(false);
                };
                Render(false);
            };
            Loaded += delegate { ConfigureMail(); CreateTray(); beat.Start(); Tick(); };
            Closing += HandleClosing;
            Closed += delegate {
                closed=true;
                beat.Stop(); messageTimeout.Stop();
                DisposeTray();
                if (desktop!=null) desktop.Dispose();
                hud.Dispose();
            };
            beat.Tick += delegate { Tick(); };
            messageTimeout.Tick += delegate { messageTimeout.Stop(); message=""; Render(false); };
            PreviewKeyDown += HandleKey;
        }

        static bool Active(Session s) { return s.Status=="RUNNING" || s.Status=="BG_WAIT"; }
        static bool Waiting(Session s)
        {
            return s.Status=="WAITING_FOR_INPUT" || s.Status=="WAITING_FOR_USER" ||
                s.Status=="WAITING_INPUT" || s.Status=="AWAITING_USER_INPUT" || s.Status=="WAITING_FOR_APPROVAL";
        }
        static string Number(int count) { return count>99 ? "99+" : count.ToString(); }
        static string Elapsed(double start)
        {
            double now=(DateTime.UtcNow-Epoch).TotalSeconds;
            if (start<=0 || start>now) return "0:00";
            var ts=TimeSpan.FromSeconds(now-start);
            return (int)ts.TotalMinutes+":"+ts.Seconds.ToString("00");
        }

        // Ignore heartbeat timestamps when comparing active rows. Retain the
        // scroll position, keyboard focus and mouse capture while data is stable.
        static bool Same(Snapshot a, Snapshot b)
        {
            return a.Sessions.Select(s=>new {s.Id,s.Unread,s.Status,s.Title,s.SummarizedTitle,s.Preview,s.Workspace,s.WorkspacePath,s.IsCli,s.BackgroundJobId,s.Source,s.StartedAt})
                .SequenceEqual(b.Sessions.Select(s=>new {s.Id,s.Unread,s.Status,s.Title,s.SummarizedTitle,s.Preview,s.Workspace,s.WorkspacePath,s.IsCli,s.BackgroundJobId,s.Source,s.StartedAt}))
              && a.Todos.Select(t=>new {t.Id,t.Title,t.Daily,t.Done,t.Due,t.Priority,t.DueState,t.Url})
                .SequenceEqual(b.Todos.Select(t=>new {t.Id,t.Title,t.Daily,t.Done,t.Due,t.Priority,t.DueState,t.Url}))
              && a.Inbox.Select(t=>new {t.Source,t.Version,t.Title,t.Level,t.Project,t.Note,t.Due,t.Previous,t.Url})
                .SequenceEqual(b.Inbox.Select(t=>new {t.Source,t.Version,t.Title,t.Level,t.Project,t.Note,t.Due,t.Previous,t.Url}));
        }

        static bool NewSignal(Snapshot a, Snapshot b)
        {
            return b.Inbox.Count>a.Inbox.Count || b.Sessions.Any(s=>a.Sessions.Any(prev=>prev.Id==s.Id &&
                ((!prev.Unread && s.Unread) || (!Waiting(prev) && Waiting(s)) ||
                 (Active(prev) && (s.Status=="DONE" || s.Status=="ERROR")))) ||
                 ((s.Unread || Waiting(s)) && a.Sessions.All(prev=>prev.Id!=s.Id)));
        }

        async void Tick()
        {
            if (localEnabled && DateTime.UtcNow>=nextMailCheck) RefreshMail();
            if (teamEnabled && DateTime.UtcNow>=nextTeamCheck) RefreshTeam();
            foreach (var clock in runningClocks) clock.Key.Text=Elapsed(clock.Value);
            if (focusId!=0)
            {
                if (deadline<=DateTime.UtcNow)
                {
                    int id=focusId;
                    focusId=0;
                    Render(false);
                    try { await hud.PomoAsync(id); }
                    catch (Exception) { if (!closed) Notice("专注结束，未能记录本次计时"); }
                }
                else if (timer!=null) timer.Text=Remaining();
            }
            if (!closed && !polling && !working) await RefreshState();
        }

        async Task RefreshState(bool afterAction=false)
        {
            polling=true;
            int version=revision;
            Snapshot next=null;
            try { next=await hud.ReadAsync(); }
            catch (Exception) { /* Keep the window available while the HUD restarts. */ }
            finally { polling=false; }
            if (closed || version!=revision) return;
            bool changed=pendingLayout || !loadedOnce || online!=(next!=null);
            bool signal=false;
            if (next!=null)
            {
                if (focusId!=0 && !next.Todos.Any(t=>t.Id==focusId))
                {
                    focusId=0;
                    changed=true;
                }
                signal=online && NewSignal(state,next);
                changed=changed || !Same(state,next);
                state=next;
            }
            online=next!=null;
            if (originalItem!=null && (!online || !IsCurrent(originalItem))) ClearOriginal();
            loadedOnce=true;
            if (!online && !requestedStart) StartHud();
            requestedStart=true;
            if (!changed || (showMail && !pendingLayout && !afterAction)) return;
            if (resizing || dragging || (!afterAction && editing && expanded && showTodos && online && originalItem==null))
            {
                pendingLayout=true;
                return;
            }
            Render(false);
            if (signal && !expanded && Art.Motion)
            {
                var glow=new DropShadowEffect { Color=Art.Brush("FF8143").Color, ShadowDepth=0, BlurRadius=16 };
                surface.Effect=glow;
                var blink=new DoubleAnimation(.94,0,TimeSpan.FromMilliseconds(920));
                blink.Completed+=delegate { if (surface.Effect==glow) surface.Effect=null; };
                glow.BeginAnimation(DropShadowEffect.OpacityProperty,blink);
            }
        }

        void Notice(string text)
        {
            if (closed) return;
            message=text;
            messageTimeout.Stop(); messageTimeout.Start();
            if (expanded) Render(false);
            else if (tray!=null) tray.ShowBalloonTip(3500,"Clawd Island",text,System.Windows.Forms.ToolTipIcon.Info);
        }

        async void Act(Func<Task> action, Action success=null)
        {
            if (working || closed) return;
            working=true;
            ++revision;
            try
            {
                await action();
                if (!closed && success!=null) success();
            }
            catch (InboxConflictException) { Notice("事项已变化、已处理或重名，请核对最新列表"); }
            catch (Exception) { Notice("操作未确认，请检查面板状态"); }
            try { if (!closed) await RefreshState(true); }
            finally { working=false; }
        }

        internal void Expand(bool todos)
        {
            if (showMail) LeaveMail();
            ClearOriginal();
            bool opening=!expanded;
            if (opening) { inboxOpen=true; inboxLimit=InboxPage; }
            if (opening || todos!=showTodos) scroll=null;
            expanded=true;
            showTodos=todos;
            Render(opening);
            Activate();
        }

        void Collapse()
        {
            if (!expanded) return;
            if (showMail) LeaveMail();
            ClearOriginal();
            expanded=false;
            editing=false;
            message="";
            scroll=null;
            Keyboard.ClearFocus();
            Render(true);
        }

        void HandleClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveCurrentDraft();
            if (mailDrafts!=null && mailDrafts.HasUnsavedDrafts)
            {
                if (MessageBox.Show(this,"还有未发送的邮件草稿（已自动保存）。确定要关闭灵动岛吗？",
                    "Clawd Island",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                {
                    e.Cancel=true;
                }
            }
        }

        void HandleKey(object sender,KeyEventArgs e)
        {
            if (!expanded) return;
            if (e.Key==Key.Escape)
            {
                if (mailComposing) { CloseCompose(false); Render(false); }
                else if (mailSelection!=null) BackToMail();
                else if (originalItem!=null) BackToInbox();
                else if (editing) { editing=false; Render(false); }
                else Collapse();
                e.Handled=true;
            }
            else if (!editing && !e.IsRepeat)
            {
                if (e.Key==Key.Tab && originalItem==null && mailSelection==null)
                {
                    int tabs=mailEnabled?3:2;
                    int current=showMail?2:showTodos?1:0;
                    int next=(current+((Keyboard.Modifiers&ModifierKeys.Shift)!=0?tabs-1:1))%tabs;
                    if (next==2) ExpandMail(); else Expand(next==1);
                    e.Handled=true;
                }
                if (mailEnabled && Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.D3)
                { ExpandMail(); e.Handled=true; }
                if (Keyboard.Modifiers==ModifierKeys.Control && (e.Key==Key.D1 || e.Key==Key.D2))
                { Expand(e.Key==Key.D2); e.Handled=true; }
            }
        }

        void Handle(FrameworkElement target,Action<Point> click)
        {
            Point origin=new Point();
            target.Cursor=Cursors.Hand;
            target.MouseLeftButtonDown += (sender,e) => {
                origin=e.GetPosition(target);
                target.CaptureMouse();
                e.Handled=true;
            };
            target.MouseMove += (sender,e) => {
                if (!target.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed ||
                    (e.GetPosition(target)-origin).Length<4) return;
                target.ReleaseMouseCapture();
                dragging=true;
                try { desktop.Drag(); }
                finally { dragging=false; Render(false); }
            };
            target.MouseLeftButtonUp += (sender,e) => {
                if (!target.IsMouseCaptured) return;
                target.ReleaseMouseCapture();
                e.Handled=true;
                click(origin);
            };
        }

        void ResetPanelSize()
        {
            wide=false;
            panelSize=Size.Empty;
            if (desktop!=null && !Desktop.SavePanelSize(PanelSizeFile,panelSize))
                Notice("无法保存面板大小");
            Render(false);
        }

        Button SizeTool()
        {
            if (!panelSize.IsEmpty)
                return Tool("small","恢复自动大小",ResetPanelSize,palette.Secondary,16);
            return Tool(wide?"small":"large",wide?"还原面板":"放大面板",
                ()=>{ wide=!wide; Render(false); },palette.Secondary,16);
        }

        void AddGrips(Grid root)
        {
            // A nearly clear hit target also receives input in the transparent
            // shadow margin of this layered window. Keep controls unobstructed.
            var hit=new FrameworkElementFactory(typeof(Border));
            hit.SetValue(Border.BackgroundProperty,Art.Brush("02000000"));
            var template=new ControlTemplate(typeof(Thumb)) { VisualTree=hit };
            foreach (var x in new[]{Edge.None,Edge.Left,Edge.Right})
            foreach (var y in new[]{Edge.None,Edge.Top,Edge.Bottom})
            {
                var edge=x|y;
                if (edge==Edge.None) continue;
                bool corner=x!=Edge.None && y!=Edge.None;
                var thumb=new Thumb {
                    Template=template, Focusable=false, IsTabStop=false,
                    ToolTip="拖动调整面板大小，双击恢复自动大小",
                    Cursor=x==Edge.None ? Cursors.SizeNS : y==Edge.None ? Cursors.SizeWE :
                        (x==Edge.Left)==(y==Edge.Top) ? Cursors.SizeNWSE : Cursors.SizeNESW,
                    Width=x==Edge.None ? Double.NaN : corner ? 22 : 10,
                    Height=y==Edge.None ? Double.NaN : corner ? 22 : 10,
                    HorizontalAlignment=x==Edge.None ? HorizontalAlignment.Stretch :
                        x==Edge.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    VerticalAlignment=y==Edge.None ? VerticalAlignment.Stretch :
                        y==Edge.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                    Margin=new Thickness(x==Edge.None ? 17 : -5,y==Edge.None ? 17 : -5,
                                         x==Edge.None ? 17 : -5,y==Edge.None ? 17 : -5)
                };
                Point origin=new Point();
                bool moved=false;
                thumb.PreviewMouseLeftButtonDown+=(sender,e)=>{
                    if (e.ClickCount!=2) return;
                    e.Handled=true;
                    ResetPanelSize();
                };
                thumb.DragStarted+=delegate {
                    if (desktop==null || !desktop.BeginSizing()) return;
                    origin=PointToScreen(Mouse.GetPosition(this));
                    resizing=true;
                    moved=false;
                    if (scroll!=null) scroll.MaxHeight=Double.PositiveInfinity;
                };
                thumb.DragDelta+=delegate {
                    if (!resizing) return;
                    var delta=PointToScreen(Mouse.GetPosition(this))-origin;
                    if (!moved && delta.Length<2) return;
                    moved=true;
                    desktop.SizeTo(edge,delta);
                };
                thumb.DragCompleted+=delegate {
                    if (!resizing) return;
                    resizing=false;
                    var size=desktop.EndSizing(moved);
                    if (!size.IsEmpty)
                    {
                        panelSize=new Size(Math.Max(Desktop.MinPanelWidth,size.Width),
                            Math.Max(Desktop.MinPanelHeight,size.Height));
                        if (!Desktop.SavePanelSize(PanelSizeFile,panelSize)) Notice("无法保存面板大小");
                    }
                    if (moved || pendingLayout) Render(false);
                };
                root.Children.Add(thumb);
            }
        }

        string Remaining()
        {
            var left=TimeSpan.FromSeconds(Math.Max(0,Math.Ceiling((deadline-DateTime.UtcNow).TotalSeconds)));
            return left.Minutes.ToString("00")+":"+left.Seconds.ToString("00");
        }

        void Render(bool animate)
        {
            if (closed) return;
            if (resizing) { pendingLayout=true; return; }
            pendingLayout=false;
            double offset=scroll==null ? 0 : scroll.VerticalOffset;
            scroll=null;
            timer=null;
            runningClocks.Clear();
            var p=palette;
            int extra=online ? new[]{state.Sessions.Count(Active),state.Sessions.Count(s=>s.Unread),
                state.Todos.Count(t=>!t.Done)}.Sum(n=>CountPadding(n)) : 0;
            int waiting=state.Sessions.Count(Waiting);
            if (online && waiting>0) extra+=10+CountPadding(waiting);
            if (online && state.Inbox.Count>0) extra+=45+CountPadding(state.Inbox.Count);
            if (mailEnabled) extra+=56+CountPadding(MailUnread);
            bool manual=expanded && !panelSize.IsEmpty;
            double width=expanded ? (manual ? panelSize.Width : wide ? 516 : 390) : 176+extra+(focusId==0?0:56);
            if (desktop!=null) width=Math.Min(width,Math.Max(1,desktop.MaximumWidth-20));
            if (manual) wide=width>=460;
            double maxHeight=desktop==null ? 650 : Math.Max(1,desktop.MaximumHeight-20);
            FrameworkElement inner=expanded ? PanelContent(width,maxHeight) : Capsule();
            inner.Margin=expanded ? new Thickness(15,1,15,1) : new Thickness(1);
            double height=38;
            if (expanded)
            {
                if (manual) height=panelSize.Height;
                else
                {
                    inner.Measure(new Size(width,Double.PositiveInfinity));
                    height=Math.Ceiling(inner.DesiredSize.Height);
                }
                height=Math.Min(height,maxHeight);
                // The preset cap is only for measuring an automatic frame.
                // All live layout is constrained by the window's star row.
                if (scroll!=null) scroll.MaxHeight=Double.PositiveInfinity;
            }
            var glass=p.GlassSurface(expanded);
            surface=new Grid { Margin=new Thickness(10), Background=null };
            surface.Children.Add(glass);
            surface.Children.Add(inner);
            if (expanded) AddGrips(surface);
            Content=surface;
            if (desktop!=null) desktop.Resize(width+20,height+20,expanded);
            else { Width=width+20; Height=height+20; }
            if (scroll!=null && offset>0) scroll.ScrollToVerticalOffset(offset);
            if (animate && Art.Motion)
            {
                var scale=new ScaleTransform(1,1);
                glass.RenderTransformOrigin=new Point(.5,0);
                glass.RenderTransform=scale;
                var duration=TimeSpan.FromMilliseconds(expanded ? 230 : 140);
                var ease=new CubicEase { EasingMode=EasingMode.EaseOut };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(
                    expanded ? .52 : .89,1,duration){ EasingFunction=ease });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(
                    expanded ? .18 : .85,1,duration){ EasingFunction=ease });
                inner.Opacity=0;
                inner.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,
                    TimeSpan.FromMilliseconds(155)){ BeginTime=TimeSpan.FromMilliseconds(expanded ? 80 : 0) });
            }
            UpdateTrayTooltip();
        }

        internal string FormatTrayTooltip()
        {
            string tip;
            if (!online)
            {
                if (mailEnabled)
                    tip=MailUnread>0 ? "Clawd Island · "+Number(MailUnread)+" 封未读" : "Clawd Island";
                else
                    tip="Clawd Island · 未连接";
            }
            else
            {
                tip="Clawd Island · "+Number(state.Sessions.Count(Active))+" 运行中  "+
                    Number(state.Sessions.Count(s=>s.Unread))+" 未读  "+Number(state.Todos.Count(t=>!t.Done))+" 待办"+
                    (state.Inbox.Count>0?"  "+Number(state.Inbox.Count)+" 待确认":"");
                if (mailEnabled)
                {
                    bool ready=mail!=null || teamMail!=null || (teamMailboxes!=null && teamMailboxes.Count>0);
                    if (ready && MailUnread>0)
                    {
                        string suffix="  "+Number(MailUnread)+" 封未读";
                        if (tip.Length+suffix.Length<=63) tip+=suffix;
                        else tip="Clawd Island · "+Number(MailUnread)+" 封未读";
                    }
                    else if (!ready)
                    {
                        string suffix="  – 邮件";
                        if (tip.Length+suffix.Length<=63) tip+=suffix;
                    }
                }
            }
            return tip.Length>63 ? tip.Substring(0,63) : tip;
        }

        void UpdateTrayTooltip()
        {
            if (tray!=null) tray.Text=FormatTrayTooltip();
        }
    }
}
