using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        static TextBlock Text(string value, double size, Brush brush, bool strong=false)
        {
            return new TextBlock {
                Text=value ?? "", FontSize=size, Foreground=brush, FontFamily=Art.Typeface,
                FontWeight=strong ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis
            };
        }

        static StackPanel Row(params FrameworkElement[] children)
        {
            var row=new StackPanel {Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center};
            foreach (var child in children) row.Children.Add(child);
            return row;
        }

        static FrameworkElement Space(double width) { return new Border{Width=width}; }

        static Border Box(UIElement child,Brush fill,double radius)
        {
            return new Border { Child=child, Background=fill, CornerRadius=new CornerRadius(radius) };
        }

        static Grid Columns(FrameworkElement left, FrameworkElement fill, FrameworkElement right)
        {
            var grid=new Grid();
            foreach (var width in new [] {GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width=width });
            var parts=new[]{left,fill,right};
            for (int i=0;i<3;i++)
                if (parts[i]!=null)
                {
                    Grid.SetColumn(parts[i],i);
                    grid.Children.Add(parts[i]);
                }
            return grid;
        }

        static readonly ControlTemplate Plain=ButtonTemplate();
        static ControlTemplate ButtonTemplate()
        {
            var outer=new FrameworkElementFactory(typeof(Border));
            outer.SetValue(Border.BackgroundProperty,Brushes.Transparent);
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);
            outer.AppendChild(presenter);
            return new ControlTemplate(typeof(Button)) { VisualTree=outer };
        }

        Button ButtonFor(FrameworkElement child, string title, Action action, Brush fill=null, double radius=10, Brush hover=null)
        {
            var rest=fill ?? Brushes.Transparent;
            var over=hover ?? palette.Hover;
            var box=Box(child,rest,radius);
            var button=new Button {Content=box, Template=Plain, ToolTip=title,
                Cursor=Cursors.Hand, Focusable=true, Padding=new Thickness(0)};
            AutomationProperties.SetName(button,title);
            button.MouseEnter+=delegate { box.Background=over; };
            button.MouseLeave+=delegate { box.Background=rest; };
            button.Click+=delegate { action(); };
            return button;
        }

        Button Tool(string glyph, string title, Action action, Brush color=null, double size=17)
        {
            var icon=Art.Icon(glyph,color ?? palette.Secondary,size,2.2);
            icon.Margin=new Thickness(6);
            return ButtonFor(icon,title,action);
        }

        Button Primary(string label,string glyph,Action click)
        {
            var row=Row(Art.Icon(glyph,Brushes.White,15,2.6),Space(5),Text(label,13,Brushes.White,true));
            row.Margin=new Thickness(13,6,14,6);
            return ButtonFor(row,label,click,palette.Emphasis,18,Art.Brush("F97343"));
        }

        void Popup(FrameworkElement element, params Tuple<string,Action>[] items)
        {
            var menu=new ContextMenu {FontFamily=Art.Typeface, FontSize=13};
            foreach (var item in items)
            {
                var action=item.Item2;
                var entry=new MenuItem {Header=item.Item1};
                entry.Click+=delegate { action(); };
                menu.Items.Add(entry);
            }
            element.ContextMenu=menu;
        }

        static Tuple<string,Action> Choice(string label,Action fn) { return Tuple.Create(label,fn); }

        static int CountPadding(int count) { return count>99 ? 16 : count>9 ? 6 : 0; }

        FrameworkElement Signal(FrameworkElement symbol,int count,bool highlight,string label,bool review=false)
        {
            var p=palette;
            var value=Text(Number(count),14,review ? p.Blue : highlight ? p.Amber : p.Ink,true);
            var pair=Row(symbol,Space(5),value);
            pair.HorizontalAlignment=HorizontalAlignment.Center;
            var badge=Box(pair,review ? p.BlueTint : highlight ? p.OrangeTint : Brushes.Transparent,14);
            badge.Width=45+CountPadding(count);
            badge.Height=26;
            badge.VerticalAlignment=VerticalAlignment.Center;
            if (highlight) { badge.BorderThickness=new Thickness(1); badge.BorderBrush=p.Color("44DB7208","65FFA65F"); }
            badge.ToolTip=label+" "+count;
            return badge;
        }

        FrameworkElement Capsule()
        {
            var p=palette;
            int waiting=state.Sessions.Count(Waiting);
            int active=state.Sessions.Count(Active);
            int unread=state.Sessions.Count(s=>s.Unread);
            int tasks=state.Todos.Count(t=>!t.Done);
            FrameworkElement taskBadge=null;
            var bar=Row();
            bar.HorizontalAlignment=HorizontalAlignment.Center;
            if (online && waiting>0)
            {
                var question=Text("?",11,Brushes.White,true);
                question.HorizontalAlignment=HorizontalAlignment.Center;
                question.Margin=new Thickness(0,0,0,3);
                var mark=new Grid();
                mark.Children.Add(Art.Icon("chat",p.Emphasis,21,1.6));
                mark.Children.Add(question);
                var bubble=Row(mark,Space(3),Text(Number(waiting),14,p.Orange,true));
                bubble.ToolTip=waiting+" 个会话等待处理";
                bar.Children.Add(bubble);
            }
            else bar.Children.Add(Art.Mark(22));
            bar.Children.Add(Space(3));
            if (!online)
            {
                bar.Children.Add(Space(7));
                bar.Children.Add(Art.Icon("wifi",p.Muted,15));
                bar.Children.Add(Space(6));
                bar.Children.Add(Text(loadedOnce ? "服务未连接" : "正在连接",12,p.Secondary,true));
            }
            else
            {
                bar.Children.Add(Signal(Art.Wave(active>0 ? p.Orange : p.Secondary,active>0),active,false,"运行中"));
                bar.Children.Add(Signal(Art.Icon("tray",unread>0?p.Amber:p.Secondary,17,2.1),unread,unread>0,"未读"));
                taskBadge=Signal(Art.Icon("list",p.Secondary,16,2.35),tasks,false,"待办");
                bar.Children.Add(taskBadge);
                if (state.Inbox.Count>0)
                    bar.Children.Add(Signal(Art.Icon("plane",p.Blue,16,2.3),state.Inbox.Count,false,"飞书待确认",true));
            }
            if (focusId!=0)
            {
                timer=Text(Remaining(),13,p.Orange,true);
                bar.Children.Add(Space(5));
                bar.Children.Add(new Border { Width=1, Height=14, Background=p.Line });
                bar.Children.Add(Space(7));
                bar.Children.Add(timer);
            }
            FrameworkElement mailBadge=null;
            if (mailEnabled)
            {
                bar.Children.Add(Space(5));
                bar.Children.Add(new Border { Width=1,Height=15,Background=p.Line });
                bar.Children.Add(Space(5));
                mailBadge=MailBadge();
                bar.Children.Add(mailBadge);
            }
            var handle=Box(bar,Brushes.Transparent,19);
            AutomationProperties.SetName(handle,"Clawd Island，单击展开，拖动定位");
            Handle(handle,point=>{
                if (mailBadge!=null && point.X>=mailBadge.TranslatePoint(new Point(),handle).X-5)
                    ExpandMail();
                else Expand(taskBadge!=null && point.X>=taskBadge.TranslatePoint(new Point(),handle).X);
            });
            var options=new List<Tuple<string,Action>> {
                Choice("查看会话",()=>Expand(false)),Choice("查看待办",()=>Expand(true)) };
            if (mailEnabled) options.Add(Choice("查看 Agent Mail",ExpandMail));
            options.Add(Choice("日报中心",()=>OpenPage(true)));
            if (!panelSize.IsEmpty) options.Add(Choice("恢复面板自动大小",ResetPanelSize));
            options.Add(Choice("回到屏幕顶部",()=>desktop.Reset()));
            options.Add(Choice("退出灵动岛",Close));
            Popup(handle,options.ToArray());
            return handle;
        }

        FrameworkElement Header()
        {
            var p=palette;
            var logo=showMail ? Art.Icon("mail",p.Green,21,2.3) : Art.Mark(22);
            string name=showMail?"Agent Mail":mailEnabled && !wide?"Clawd Kit":"Clawd Studio Kit";
            var title=Box(Columns(Row(logo, Space(7)),Text(name,14,p.Ink,true),null),Brushes.Transparent,4);
            title.Height=32;
            title.ToolTip="单击收起，拖动可移动";
            Handle(title,point=>Collapse());
            Func<bool,Button> tab = todos => {
                int count=todos ? state.Todos.Count(t=>!t.Done) : state.Sessions.Count;
                string label=(todos?"待办":"会话")+(online ? " "+Number(count) : "");
                bool selected=!showMail && todos==showTodos;
                var text=Text(label,12.5,selected?p.Ink:p.Secondary,true);
                text.Margin=new Thickness(10,4,10,5);
                FrameworkElement contents=text;
                if (online && todos && state.Inbox.Count>0)
                {
                    text.Margin=new Thickness(9,4,5,5);
                    contents=Row(text,new Border {Width=6,Height=6,CornerRadius=new CornerRadius(3),
                        Background=p.Blue,Margin=new Thickness(0,0,8,0)});
                    label+="，飞书待确认 "+state.Inbox.Count;
                }
                return ButtonFor(contents,label,()=>{ editing=false; Expand(todos); },selected ? p.Selection : Brushes.Transparent,10);
            };
            var choices=Row(tab(false),tab(true));
            if (mailEnabled)
            {
                var label=Text("邮件"+(MailUnread>0?" "+Number(MailUnread):""),12.5,
                    showMail || MailUnread>0?p.Green:p.Secondary,true);
                label.Margin=new Thickness(9,4,9,5);
                choices.Children.Add(ButtonFor(label,"Agent Mail  Ctrl+3",ExpandMail,
                    showMail?p.Selection:Brushes.Transparent,10));
            }
            var tabs=Box(choices,p.GreyTint,12);
            tabs.Padding=new Thickness(2);
            var tools=Row(tabs,Space(5),Tool("up","收起  Esc",Collapse,p.Secondary,16));
            return Columns(null,title,tools);
        }

        FrameworkElement Empty()
        {
            var p=palette;
            var stack=new StackPanel { HorizontalAlignment=HorizontalAlignment.Center, Margin=new Thickness(0,20,0,22) };
            stack.Children.Add(Art.Icon(!online ? "wifi" : showTodos?"list":"chat",p.Muted,25,1.6));
            var title=Text(!online ? "没有连接到本机面板" : showTodos?"今天还没有待办":"暂无会话",
                14,p.Ink,true);
            title.HorizontalAlignment=HorizontalAlignment.Center;
            title.Margin=new Thickness(0,9,0,4);
            stack.Children.Add(title);
            if (!online)
            {
                var reconnect=Text("启动并重连",12.5,p.Orange,true);
                reconnect.Margin=new Thickness(10,4,10,4);
                stack.Children.Add(ButtonFor(reconnect,"启动本机面板",StartHud));
            }
            else
                stack.Children.Add(Text(showTodos ? "添加任务，安排今天的工作" : "新会话开始后会自动显示",12,p.Secondary));
            return Box(stack,p.GreyTint,16);
        }

        FrameworkElement Footer()
        {
            var p=palette;
            var left=Primary("添加任务","plus",BeginAdd);
            left.IsEnabled=online;
            left.Opacity=online ? 1 : .5;
            var report=Row(Art.Icon("report",p.Secondary,16),Space(5),Text("日报",13,p.Secondary,true));
            report.Margin=new Thickness(8,5,8,5);
            var tools=Row(ButtonFor(report,"打开本机日报中心",()=>OpenPage(true)),Space(5),
                SizeTool());
            FrameworkElement middle=null;
            if (focusId!=0)
            {
                timer=Text(Remaining(),13,p.Orange,true);
                var row=Row(Art.Icon("timer",p.Orange,14),Space(4),timer,Space(3),Art.Icon("close",p.Orange,13));
                row.Margin=new Thickness(7,5,7,5);
                middle=ButtonFor(row,"结束本次专注",()=>FocusTask(null),p.OrangeTint,15);
                middle.HorizontalAlignment=HorizontalAlignment.Center;
            }
            var footer=Columns(left,middle,tools);
            footer.Margin=new Thickness(0,10,0,0);
            return footer;
        }

        // Keep the controls visible as the panel shrinks. Only the content
        // viewport should take the spare height or scroll.
        static Grid StretchRows(FrameworkElement flexible,params FrameworkElement[] rows)
        {
            var grid=new Grid();
            foreach (var row in rows)
            {
                if (row==null) continue;
                Grid.SetRow(row,grid.RowDefinitions.Count);
                grid.RowDefinitions.Add(new RowDefinition {
                    Height=row==flexible ? new GridLength(1,GridUnitType.Star) : GridLength.Auto
                });
                grid.Children.Add(row);
            }
            return grid;
        }

        FrameworkElement PanelContent(double width,double maxHeight)
        {
            var header=Header();
            header.Margin=new Thickness(0,10,0,10);
            TextBlock alert=null;
            if (!String.IsNullOrEmpty(message))
            {
                alert=Text(message,12,palette.Amber,true);
                alert.Margin=new Thickness(5,0,5,8);
                alert.ToolTip=message;
            }
            var body=showMail ? MailPanel(maxHeight) : originalItem!=null ?
                OriginalPanel(maxHeight) : ListPanel(width,maxHeight);
            return StretchRows(body,header,alert,body);
        }

        FrameworkElement ListPanel(double width,double maxHeight)
        {
            var rows=new StackPanel();
            if (!online || (showTodos ? state.Todos.Count==0 && state.Inbox.Count==0 : state.Sessions.Count==0))
                rows.Children.Add(Empty());
            else if (showTodos)
            {
                if (state.Inbox.Count>0) AddInbox(rows);
                foreach (var t in state.Todos.OrderBy(x=>x.Done)) rows.Children.Add(TodoCard(t));
            }
            else
                foreach (var s in state.Sessions.OrderByDescending(Waiting)) rows.Children.Add(SessionCard(s));
            if (rows.Children.Count>0) ((FrameworkElement)rows.Children[rows.Children.Count-1]).Margin=new Thickness(0);
            var bottom=editing && showTodos && online ? Editor() : Footer();
            bottom.Measure(new Size(width-30,Double.PositiveInfinity));
            scroll=new ScrollViewer {
                Content=rows, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Max(65,Math.Min(wide?510:355,maxHeight-94-bottom.DesiredSize.Height)),
                Focusable=false, PanningMode=PanningMode.VerticalOnly
            };
            var line=new Border { Height=1,Background=palette.Line,Margin=new Thickness(0,12,0,0) };
            return StretchRows(scroll,scroll,line,bottom,new Border { Height=13 });
        }
    }
}
