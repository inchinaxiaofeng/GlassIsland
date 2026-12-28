using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace ClawdIsland
{
    // Follow only the Antigravity desktop window's own loopback sidebar links.
    // Never construct arbitrary URLs or click hyperlinks inside chat prose.
    internal static class AntigravityWindow
    {
        const string MissingApp="未找到运行中的 Antigravity 窗口";
        const string Denied="Windows 未切换到前台，请查看任务栏";
        const string MissingSidebar="已切到 Antigravity，请展开侧栏后手动选择该会话";
        const string MissingSession="已切到 Antigravity，侧栏未找到该会话，请展开项目或显示更多后重试";
        const string Unconfirmed="已切到 Antigravity，未能确认会话切换";
        const string WindowClass="Chrome_WidgetWin_1";
        const int Restore=9;
        const int BudgetMs=4000;
        const int MaxScanNodes=1800;

        delegate bool EnumProc(IntPtr hwnd,IntPtr lparam);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc,IntPtr lparam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr hwnd,StringBuilder name,int capacity);

        // Keep the loopback hub origin strict: only http://127.0.0.1:<port>
        // without credentials. Ignore data: shells and external webviews.
        internal static Uri ParseHub(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            Uri uri;
            if (!Uri.TryCreate(raw.Trim(),UriKind.Absolute,out uri)) return null;
            if (!String.Equals(uri.Scheme,"http",StringComparison.OrdinalIgnoreCase)) return null;
            if (!String.Equals(uri.Host,"127.0.0.1",StringComparison.Ordinal)) return null;
            if (uri.IsDefaultPort || uri.Port<=0 || uri.UserInfo.Length>0) return null;
            return uri;
        }

        internal static string ConversationId(string rawUrl,Uri page)
        {
            if (page==null) return null;
            Uri uri=ParseHub(rawUrl);
            if (uri==null) return null;
            if (uri.Port!=page.Port) return null;
            string[] parts=uri.AbsolutePath.Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length!=2 || !String.Equals(parts[0],"c",StringComparison.Ordinal)) return null;
            return ClaudeTerminal.Valid(parts[1]) ? parts[1].ToLowerInvariant() : null;
        }

        internal static bool IsSidebarContainer(string name,string className,string localizedType)
        {
            string label=(name ?? "").Trim();
            if (String.Equals(label,"Sidebar",StringComparison.OrdinalIgnoreCase) ||
                label=="边栏" || label=="侧边栏" || label=="側邊欄") return true;
            if (!String.IsNullOrEmpty(className) &&
                className.IndexOf("bg-sidebar",StringComparison.OrdinalIgnoreCase)>=0) return true;
            string kind=(localizedType ?? "").Trim();
            if ((String.Equals(kind,"navigation",StringComparison.OrdinalIgnoreCase) ||
                 kind=="导航" || kind=="導覽") &&
                (!String.IsNullOrEmpty(className) &&
                 className.IndexOf("sidebar",StringComparison.OrdinalIgnoreCase)>=0)) return true;
            return false;
        }

        // Bounded virtualized-sidebar scroll state machine, mirroring macOS
        // Antigravity.swift: scroll down up to 3 distinct bottoms, then up up to 5 tops.
        internal sealed class SidebarSearch
        {
            readonly HashSet<string> down=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> up=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool forward=true;

            internal string Next(string firstId,string lastId,out bool scrollDown)
            {
                scrollDown=false;
                if (String.IsNullOrEmpty(firstId) || String.IsNullOrEmpty(lastId) ||
                    String.Equals(firstId,lastId,StringComparison.OrdinalIgnoreCase)) return null;
                if (forward && down.Count<3 && down.Add(lastId))
                {
                    scrollDown=true;
                    return lastId;
                }
                forward=false;
                if (up.Count<5 && up.Add(firstId)) return firstId;
                return null;
            }
        }

        struct CandidateWindow
        {
            public IntPtr Handle;
            public int Pid;
            public bool Minimized;
        }

        static string ClassName(IntPtr handle)
        {
            var name=new StringBuilder(128);
            GetClassName(handle,name,name.Capacity);
            return name.ToString();
        }

        static bool IsAntigravityProcess(int pid,int desktopSession)
        {
            if (pid<=0) return false;
            try
            {
                using (var p=Process.GetProcessById(pid))
                    return p.SessionId==desktopSession && !p.HasExited &&
                        String.Equals(p.ProcessName,"Antigravity",StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        static List<CandidateWindow> FindWindows(int desktopSession)
        {
            var list=new List<CandidateWindow>();
            EnumWindows(delegate(IntPtr hwnd,IntPtr _) {
                if (!IsWindowVisible(hwnd)) return true;
                if (ClassName(hwnd)!=WindowClass) return true;
                int pid;
                if (GetWindowThreadProcessId(hwnd,out pid)==0) return true;
                if (!IsAntigravityProcess(pid,desktopSession)) return true;
                list.Add(new CandidateWindow { Handle=hwnd, Pid=pid, Minimized=IsIconic(hwnd) });
                return true;
            },IntPtr.Zero);
            return list;
        }

        static bool OwnsWindow(IntPtr hwnd,int expectedPid,int desktopSession)
        {
            int pid;
            return hwnd!=IntPtr.Zero && IsWindowVisible(hwnd) &&
                GetWindowThreadProcessId(hwnd,out pid)!=0 && pid==expectedPid &&
                IsAntigravityProcess(pid,desktopSession);
        }

        static string ReadValue(AutomationElement element)
        {
            if (element==null) return null;
            try
            {
                object pattern;
                if (!element.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)) return null;
                var value=pattern as ValuePattern;
                return value==null ? null : value.Current.Value;
            }
            catch (Exception) { return null; }
        }

        static AutomationElement FindHub(IntPtr hwnd,out Uri page)
        {
            page=null;
            try
            {
                var root=AutomationElement.FromHandle(hwnd);
                if (root==null) return null;
                var docs=root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
                if (docs==null) return null;
                for (int i=0;i<docs.Count;i++)
                {
                    var doc=docs[i];
                    Uri parsed=ParseHub(ReadValue(doc));
                    if (parsed!=null) { page=parsed; return doc; }
                }
            }
            catch (Exception) { }
            return null;
        }

        // Breadth-first scan keeps depth shallow and avoids walking the full
        // chat transcript when the sidebar sits near the top of the hub tree.
        static AutomationElement FindSidebar(AutomationElement hub,Stopwatch elapsed)
        {
            if (hub==null) return null;
            var walker=TreeWalker.ControlViewWalker;
            var queue=new Queue<Tuple<AutomationElement,int>>();
            AutomationElement fallbackNav=null;
            queue.Enqueue(Tuple.Create(hub,0));
            int visited=0;
            while (queue.Count>0 && visited<MaxScanNodes && elapsed.ElapsedMilliseconds<BudgetMs)
            {
                var current=queue.Dequeue();
                var node=current.Item1;
                int depth=current.Item2;
                visited++;
                if (depth>0)
                {
                    try
                    {
                        string name=node.Current.Name;
                        string cls=node.Current.ClassName;
                        string loc=node.Current.LocalizedControlType;
                        if (IsSidebarContainer(name,cls,loc)) return node;
                        if (fallbackNav==null &&
                            (String.Equals(loc,"navigation",StringComparison.OrdinalIgnoreCase) ||
                             loc=="导航" || loc=="導覽"))
                            fallbackNav=node;
                    }
                    catch (Exception) { continue; }
                }
                if (depth>=10) continue;
                try
                {
                    var child=walker.GetFirstChild(node);
                    int siblings=0;
                    while (child!=null && siblings<24 && visited+queue.Count<MaxScanNodes)
                    {
                        var type=child.Current.ControlType;
                        if (type==ControlType.Group || type==ControlType.Pane ||
                            type==ControlType.Custom || type==ControlType.List)
                            queue.Enqueue(Tuple.Create(child,depth+1));
                        child=walker.GetNextSibling(child);
                        siblings++;
                    }
                }
                catch (Exception) { }
            }
            return fallbackNav;
        }

        struct LinkHit
        {
            public string Id;
            public AutomationElement Element;
        }

        static bool ScanLinks(AutomationElement sidebar,Uri page,string targetId,
                              out AutomationElement match,out LinkHit first,out LinkHit last,out int count)
        {
            match=null;
            first=new LinkHit();
            last=new LinkHit();
            count=0;
            try
            {
                var links=sidebar.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Hyperlink));
                if (links==null) return false;
                for (int i=0;i<links.Count;i++)
                {
                    var el=links[i];
                    string cid=ConversationId(ReadValue(el),page);
                    if (cid==null) continue;
                    count++;
                    if (String.Equals(cid,targetId,StringComparison.OrdinalIgnoreCase))
                    {
                        match=el;
                        return true;
                    }
                    var hit=new LinkHit { Id=cid, Element=el };
                    if (first.Element==null) first=hit;
                    last=hit;
                }
                return count>0;
            }
            catch (Exception) { return false; }
        }

        static bool TryInvoke(AutomationElement element)
        {
            try
            {
                object pattern;
                if (!element.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)) return false;
                var invoke=pattern as InvokePattern;
                if (invoke==null) return false;
                invoke.Invoke();
                return true;
            }
            catch (Exception) { return false; }
        }

        static bool TryScrollIntoView(AutomationElement element)
        {
            try
            {
                object pattern;
                if (!element.TryGetCurrentPattern(ScrollItemPattern.Pattern,out pattern)) return false;
                var scroll=pattern as ScrollItemPattern;
                if (scroll==null) return false;
                scroll.ScrollIntoView();
                return true;
            }
            catch (Exception) { return false; }
        }

        static bool ActivateWindow(CandidateWindow target,int desktopSession,Stopwatch elapsed)
        {
            if (!OwnsWindow(target.Handle,target.Pid,desktopSession)) return false;
            if (IsIconic(target.Handle))
            {
                ShowWindowAsync(target.Handle,Restore);
                for (int i=0;i<25 && IsIconic(target.Handle) && elapsed.ElapsedMilliseconds<BudgetMs;i++)
                    Thread.Sleep(12);
            }
            SetForegroundWindow(target.Handle);
            for (int i=0;i<25 && GetForegroundWindow()!=target.Handle && elapsed.ElapsedMilliseconds<BudgetMs;i++)
                Thread.Sleep(12);
            return GetForegroundWindow()==target.Handle && !IsIconic(target.Handle) &&
                OwnsWindow(target.Handle,target.Pid,desktopSession);
        }

        static string FocusSync(string targetId)
        {
            if (!ClaudeTerminal.Valid(targetId)) return MissingSession;
            targetId=targetId.ToLowerInvariant();
            var elapsed=Stopwatch.StartNew();
            int desktopSession;
            using (var self=Process.GetCurrentProcess()) desktopSession=self.SessionId;
            var windows=FindWindows(desktopSession);
            if (windows.Count==0) return MissingApp;

            // Phase 1: if any window already has the target conversation open,
            // prefer raising that exact window instead of navigating another one.
            CandidateWindow chosen=windows[0];
            bool picked=false;
            for (int i=0;i<windows.Count && elapsed.ElapsedMilliseconds<1500;i++)
            {
                Uri page;
                var hub=FindHub(windows[i].Handle,out page);
                if (hub!=null && String.Equals(ConversationId(page.AbsoluteUri,page),targetId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    chosen=windows[i];
                    picked=true;
                    break;
                }
            }
            if (!picked)
            {
                for (int i=0;i<windows.Count;i++)
                    if (!windows[i].Minimized) { chosen=windows[i]; break; }
            }

            if (!ActivateWindow(chosen,desktopSession,elapsed)) return Denied;

            // Phase 2: inspect the activated window's hub; allow brief settle
            // if the Electron window was just restored from minimized state.
            Uri hubPage=null;
            AutomationElement hubDoc=null;
            for (int attempt=0;attempt<6 && elapsed.ElapsedMilliseconds<BudgetMs;attempt++)
            {
                if (GetForegroundWindow()!=chosen.Handle || !OwnsWindow(chosen.Handle,chosen.Pid,desktopSession))
                    return Unconfirmed;
                hubDoc=FindHub(chosen.Handle,out hubPage);
                if (hubDoc!=null && hubPage!=null) break;
                Thread.Sleep(100);
            }
            if (hubDoc==null || hubPage==null) return Unconfirmed;
            if (String.Equals(ConversationId(hubPage.AbsoluteUri,hubPage),targetId,StringComparison.OrdinalIgnoreCase))
                return GetForegroundWindow()==chosen.Handle && OwnsWindow(chosen.Handle,chosen.Pid,desktopSession)
                    ? "" : Unconfirmed;

            // Phase 3: locate the sidebar and search its /c/<uuid> links.
            var search=new SidebarSearch();
            bool retriedEmpty=false;
            while (elapsed.ElapsedMilliseconds<BudgetMs)
            {
                if (GetForegroundWindow()!=chosen.Handle || !OwnsWindow(chosen.Handle,chosen.Pid,desktopSession))
                    return Unconfirmed;
                Uri currentPage;
                var currentHub=FindHub(chosen.Handle,out currentPage);
                if (currentHub==null || currentPage==null || currentPage.Port!=hubPage.Port) return Unconfirmed;
                if (String.Equals(ConversationId(currentPage.AbsoluteUri,hubPage),targetId,
                    StringComparison.OrdinalIgnoreCase)) return "";

                var sidebar=FindSidebar(currentHub,elapsed);
                if (sidebar==null)
                {
                    if (!retriedEmpty) { retriedEmpty=true; Thread.Sleep(150); continue; }
                    return MissingSidebar;
                }

                AutomationElement match;
                LinkHit first,last;
                int linkCount;
                ScanLinks(sidebar,hubPage,targetId,out match,out first,out last,out linkCount);
                if (GetForegroundWindow()!=chosen.Handle || !OwnsWindow(chosen.Handle,chosen.Pid,desktopSession))
                    return Unconfirmed;

                if (match!=null)
                {
                    if (!TryInvoke(match)) return Unconfirmed;
                    // Poll briefly until Antigravity switches to the target conversation URL.
                    while (elapsed.ElapsedMilliseconds<BudgetMs)
                    {
                        Thread.Sleep(80);
                        if (GetForegroundWindow()!=chosen.Handle || !OwnsWindow(chosen.Handle,chosen.Pid,desktopSession))
                            return Unconfirmed;
                        Uri after;
                        if (FindHub(chosen.Handle,out after)!=null && after!=null &&
                            String.Equals(ConversationId(after.AbsoluteUri,hubPage),targetId,
                            StringComparison.OrdinalIgnoreCase))
                            return "";
                    }
                    return Unconfirmed;
                }

                if (linkCount==0)
                {
                    if (!retriedEmpty) { retriedEmpty=true; Thread.Sleep(150); continue; }
                    return MissingSidebar;
                }

                bool scrollDown;
                string edge=search.Next(first.Id,last.Id,out scrollDown);
                if (edge==null) return MissingSession;
                var anchor=scrollDown ? last.Element : first.Element;
                if (!TryScrollIntoView(anchor)) return MissingSession;
                Thread.Sleep(180);
            }
            return Unconfirmed;
        }

        internal static async Task<string> FocusAsync(string conversationId)
        {
            if (!ClaudeTerminal.Valid(conversationId)) return MissingSession;
            // UI Automation must run off the WPF dispatcher on an MTA thread.
            var action=Task.Run(delegate {
                try { return FocusSync(conversationId); }
                catch (Exception) { return Unconfirmed; }
            });
            if (await Task.WhenAny(action,Task.Delay(BudgetMs+500)).ConfigureAwait(false)!=action)
                return Unconfirmed;
            return await action.ConfigureAwait(false);
        }
    }
}
