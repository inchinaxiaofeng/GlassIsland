using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClawdIsland
{
    internal sealed partial class Island
    {
        // Original text is not part of the polled snapshot. Keep it only while
        // this version of the card is open, even if a request completes later.
        InboxItem originalItem;
        InboxOriginal originalMessage;
        int originalRequest;
        string originalError = "";
        double inboxOffset;

        bool IsCurrent(InboxItem item)
        {
            return state.Inbox.Any(row=>row.Source==item.Source && row.Version==item.Version && row.Url==item.Url);
        }

        void ClearOriginal()
        {
            if (originalItem==null) return;
            ++originalRequest;
            originalItem=null;
            originalMessage=null;
            originalError="";
            scroll=null;
        }

        void BackToInbox()
        {
            ClearOriginal();
            Render(false);
            if (scroll!=null) scroll.ScrollToVerticalOffset(inboxOffset);
        }

        void JumpToOriginal(InboxItem item, bool web)
        {
            if (!IsCurrent(item)) { Notice("事项已变化，请重新选择"); return; }
            if (item.OpenOriginal(web)) { Collapse(); return; }
            if (!web && originalItem==null) ShowOriginal(item);
            else Notice(web ? "无法打开浏览器，可复制链接重试" : "未能启动飞书，请用浏览器打开");
        }

        void JumpToTask(Todo task, bool web)
        {
            if (!state.Todos.Any(t=>t.Id==task.Id && t.Url==task.Url) || String.IsNullOrEmpty(task.Url))
            {
                Notice("待办来源已变化，请重新选择");
                return;
            }
            // An accepted item is no longer eligible for the inbox preview API.
            if ((!web && task.OpenOriginal(false)) || task.OpenOriginal(true)) Collapse();
            else Notice("无法打开飞书原文，可右键复制链接");
        }

        void CopyOriginalLink(FeishuSource item)
        {
            if (String.IsNullOrEmpty(item.Url)) return;
            try { Clipboard.SetText(item.Url); Notice("已复制飞书原文链接"); }
            catch (Exception) { Notice("剪贴板不可用"); }
        }

        async void ShowOriginal(InboxItem item)
        {
            if (closed || !expanded || !showTodos || !IsCurrent(item)) return;
            if (originalItem==null) inboxOffset=scroll==null ? 0 : scroll.VerticalOffset;
            int request=++originalRequest;
            messageTimeout.Stop();
            message="";
            scroll=null;
            originalItem=item;
            originalMessage=null;
            originalError="";
            Render(false);
            InboxOriginal result=null;
            string problem="";
            try { result=await hud.OriginalAsync(item); }
            catch (InboxConflictException) { problem="原消息已变化或该事项已处理，请返回列表刷新。"; }
            catch (Exception) { problem="暂时无法读取原文，请检查飞书登录和访问权限，或使用原文链接。"; }
            if (closed || request!=originalRequest || !IsCurrent(item)) return;
            originalMessage=result;
            originalError=problem;
            Render(false);
        }

        FrameworkElement OriginalPanel(double maxHeight)
        {
            var item=originalItem;
            var p=palette;
            var backText=Row(Art.Icon("back",p.Blue,14,2.5),Space(2),Text("待确认",12.5,p.Blue,true));
            backText.Margin=new Thickness(3,5,7,5);
            var back=ButtonFor(backText,"返回待确认列表  Esc",BackToInbox);
            var label=Row(Art.Icon("plane",p.Blue,14),Space(5),Text("飞书原文",13,p.Blue,true));
            label.Margin=new Thickness(0,0,5,0);
            var heading=Columns(back,null,label);
            heading.Margin=new Thickness(0,0,0,7);

            var content=new StackPanel { Margin=new Thickness(13,11,13,12) };
            var title=Text(item.Title,14,p.Ink,true);
            title.TextWrapping=TextWrapping.Wrap;
            title.MaxHeight=44;
            title.ToolTip=item.Title;
            content.Children.Add(title);
            if (originalMessage!=null)
            {
                var origin=Text(originalMessage.Origin,12,p.Secondary);
                origin.Margin=new Thickness(0,5,0,0);
                origin.TextWrapping=TextWrapping.Wrap;
                origin.MaxHeight=38;
                origin.ToolTip=originalMessage.Origin;
                content.Children.Add(origin);
            }
            content.Children.Add(new Border { Background=p.Line,Height=1,Margin=new Thickness(0,10,0,9) });
            if (originalMessage!=null)
            {
                // Plain, selectable text only. Never interpret message markup or links.
                var body=new TextBox {Text=originalMessage.Text, IsReadOnly=true, IsUndoEnabled=false,
                    TextWrapping=TextWrapping.Wrap, Foreground=p.Ink, Background=Brushes.Transparent,
                    BorderThickness=new Thickness(0), Padding=new Thickness(0), FontFamily=Art.Typeface,
                    FontSize=14, VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
                AutomationProperties.SetName(body,"飞书原消息");
                TextBlock.SetLineHeight(body,22);
                content.Children.Add(body);
            }
            else
            {
                bool failed=originalError.Length>0;
                var hint=Text(failed?originalError:"正在读取原消息…",13,failed?p.Amber:p.Secondary);
                hint.TextWrapping=TextWrapping.Wrap;
                hint.Margin=new Thickness(0,4,0,6);
                content.Children.Add(hint);
            }
            var card=Box(content,p.BlueTint,14);
            card.BorderThickness=new Thickness(1);
            card.BorderBrush=p.Color("363D75D6","5077B1FF");
            scroll=new ScrollViewer {
                Content=card, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Focusable=false,
                MaxHeight=Math.Max(64,Math.Min(wide?510:355,maxHeight-175)),
                PanningMode=PanningMode.VerticalOnly
            };
            var tools=Row();
            var left=Row();
            if (!String.IsNullOrEmpty(item.Url))
            {
                var copy=Text("复制链接",12.5,p.Secondary,true);
                copy.Margin=new Thickness(8,6,8,6);
                left.Children.Add(ButtonFor(copy,"复制飞书原文链接",()=>CopyOriginalLink(item)));
                var web=Text("浏览器",12.5,p.Secondary,true);
                web.Margin=new Thickness(8,6,8,6);
                tools.Children.Add(ButtonFor(web,"用浏览器打开原文",()=>JumpToOriginal(item,true)));
                var jump=Row(Text("打开飞书",12.5,Brushes.White,true),Space(4),Art.Icon("go",Brushes.White,13,2.4));
                jump.Margin=new Thickness(12,6,10,6);
                tools.Children.Add(Space(4));
                tools.Children.Add(ButtonFor(jump,"定位到飞书原消息",()=>JumpToOriginal(item,false),
                    Art.Brush("2866C6"),16,Art.Brush("1E54AB")));
            }
            if (originalError.Length>0)
            {
                var retry=Text("重试",12.5,p.Blue,true);
                retry.Margin=new Thickness(6,6,6,6);
                left.Children.Add(ButtonFor(retry,"重新读取原文",()=>ShowOriginal(item)));
            }
            var footer=Columns(left,null,tools);
            footer.Margin=new Thickness(0,10,0,13);
            return StretchRows(scroll,heading,scroll,footer);
        }
    }
}
