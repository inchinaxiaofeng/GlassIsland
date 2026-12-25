using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace ClawdIsland
{
    // Resolve the clicked Claude Code session locally. No command lines, prompts,
    // terminal buffers or window titles are sent to the HUD or written to disk.
    internal static class ClaudeTerminal
    {
        const string Missing="未找到运行中的 Claude Code，右键可恢复会话";
        const string Unknown="无法确认原终端，请检查 Claude Code 窗口";
        const string Ambiguous="该会话有多个进程，请选择原终端";
        const string PickTab="已切到终端，请手动选择 Claude Code 标签页";
        const string Denied="Windows 未切换到前台，请查看任务栏";
        const int RootOwner=3;
        const int Restore=9;
        const string HostClass="CASCADIA_HOSTING_WINDOW_CLASS";
        static readonly object ConsoleGate=new object();

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint GetConsoleTitle(StringBuilder title,int capacity);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int type);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr hwnd,StringBuilder name,int capacity);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        internal sealed class Record
        {
            public int pid { get; set; }
            public string sessionId { get; set; }
            public string procStart { get; set; }
            public string kind { get; set; }
            public string entrypoint { get; set; }
            public string jobId { get; set; }
            public string cwd { get; set; }
        }

        internal sealed class Target
        {
            internal Func<bool> Current;
            internal IntPtr Window;
            internal int HostPid;
            internal bool Tabbed;
            internal string Title;
        }

        internal static bool Valid(string id)
        {
            Guid guid;
            return id!=null && id.Length==36 && Guid.TryParseExact(id,"D",out guid) && guid!=Guid.Empty;
        }

        internal static bool Matches(Record row,int pid,long fileTime)
        {
            return row!=null && row.pid==pid && pid>0 && Valid(row.sessionId) &&
                row.procStart==fileTime.ToString(CultureInfo.InvariantCulture);
        }

        static string ConfigFolder()
        {
            var root=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (String.IsNullOrWhiteSpace(root))
                root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude");
            return root;
        }

        static Record Read(Process process)
        {
            var file=new FileInfo(Path.Combine(ConfigFolder(),"sessions",process.Id+".json"));
            if (!file.Exists || file.Length>256*1024 || (file.Attributes&FileAttributes.ReparsePoint)!=0) return null;
            var row=new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(file.FullName));
            return Matches(row,process.Id,process.StartTime.ToFileTimeUtc()) ? row : null;
        }

        // Use a live process list rather than following stale records from old
        // sessions. A matching PID alone isn't enough after Windows reuses it.
        static List<Record> Scan(out bool uncertain)
        {
            var found=new List<Record>();
            uncertain=false;
            int desktop;
            using (var self=Process.GetCurrentProcess()) desktop=self.SessionId;
            foreach (var process in Process.GetProcessesByName("claude"))
            using (process)
            {
                try
                {
                    if (process.SessionId!=desktop) continue;
                    var row=Read(process);
                    if (row==null) { uncertain=true; continue; }
                    found.Add(row);
                }
                catch (Exception) { uncertain=true; }
            }
            return found;
        }

        // The short job ID is assigned by Claude Code, never derived from the
        // conversation UUID or accepted from the web HUD. Confirm the mapping
        // even for completed jobs: a live worker can be idle after its turn.
        sealed class JobState
        {
            public string sessionId { get; set; }
        }

        internal static bool VerifiedJob(Record row,string root)
        {
            if (row.kind!="bg" || row.entrypoint!="cli" || !Valid(row.sessionId) ||
                !ClaudeResume.ValidJobId(row.jobId)) return false;
            try
            {
                string folder=ClaudeResume.LocalFolder(Path.Combine(root,"jobs",row.jobId));
                if (folder==null) return false;
                var file=new FileInfo(Path.Combine(folder,"state.json"));
                if (!file.Exists || file.Length>256*1024 || (file.Attributes&FileAttributes.ReparsePoint)!=0) return false;
                var state=new JavaScriptSerializer().Deserialize<JobState>(File.ReadAllText(file.FullName));
                return state!=null && String.Equals(state.sessionId,row.sessionId,StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        internal static Dictionary<string,string> BackgroundJobs()
        {
            // One process snapshot for all cards. A badge is never used as
            // authority to attach: clicks always perform a fresh lookup.
            bool uncertain;
            var jobs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in Scan(out uncertain).GroupBy(r=>r.sessionId,StringComparer.OrdinalIgnoreCase))
            {
                var row=group.First();
                if (group.Count()==1 && VerifiedJob(row,ConfigFolder())) jobs.Add(row.sessionId,row.jobId);
            }
            return jobs;
        }

        static bool Attach(Record session)
        {
            using (var process=Process.GetProcessById(session.pid))
            {
                if (!String.Equals(process.ProcessName,"claude",StringComparison.OrdinalIgnoreCase)) return false;
                var live=Read(process);
                return live!=null && live.procStart==session.procStart && live.sessionId==session.sessionId &&
                    live.jobId==session.jobId && VerifiedJob(live,ConfigFolder()) && !process.HasExited &&
                    ClaudeResume.Attach(live.jobId,live.cwd);
            }
        }

        static bool Current(Record session)
        {
            using (var p=Process.GetProcessById(session.pid))
            {
                if (!String.Equals(p.ProcessName,"claude",StringComparison.OrdinalIgnoreCase)) return false;
                var row=Read(p);
                return row!=null && row.procStart==session.procStart && row.sessionId==session.sessionId &&
                    row.kind=="interactive" && row.entrypoint=="cli";
            }
        }

        static string ClassName(IntPtr handle)
        {
            var name=new StringBuilder(128);
            GetClassName(handle,name,name.Capacity);
            return name.ToString();
        }

        static Target Locate(int pidToAttach,Func<bool> current)
        {
            var title=new StringBuilder(4096);
            IntPtr console;
            lock (ConsoleGate)
            {
                // GUI process normally has no console. Never detach an existing
                // one. Attachment lasts only for the two metadata queries.
                if (!current() || !AttachConsole(pidToAttach)) return null;
                try
                {
                    console=GetConsoleWindow();
                    if (GetConsoleTitle(title,title.Capacity)>=title.Capacity-1) title.Clear();
                }
                finally { FreeConsole(); }
            }
            if (console==IntPtr.Zero) return null;
            var host=GetAncestor(console,RootOwner);
            if (host==IntPtr.Zero || !IsWindowVisible(host)) return null;
            int pid;
            if (GetWindowThreadProcessId(host,out pid)==0) return null;
            var name=ClassName(host);
            bool wt=name==HostClass;
            if (!wt && (console!=host || name!="ConsoleWindowClass")) return null;
            using (var p=Process.GetProcessById(pid))
            {
                var exe=p.ProcessName.ToLowerInvariant();
                if (wt ? exe!="windowsterminal" && exe!="windowsterminalpreview" :
                    exe!="conhost" && exe!="openconsole") return null;
            }
            return new Target {Current=current,HostPid=pid,Window=host,Tabbed=wt,Title=title.ToString()};
        }

        // Never use the active window, a project substring or a tab index
        // guessed from process order. Claude may be running more than once.
        internal static int FindTab(string title,string[] names)
        {
            if (String.IsNullOrWhiteSpace(title)) return -1;
            int index=Array.IndexOf(names,title);
            return index>=0 && index==Array.LastIndexOf(names,title) ? index : -1;
        }

        internal static SelectionItemPattern MatchTab(Target target)
        {
            var root=AutomationElement.FromHandle(target.Window);
            var items=root.FindAll(TreeScope.Descendants,new PropertyCondition(
                AutomationElement.ControlTypeProperty,ControlType.TabItem)).Cast<AutomationElement>().ToArray();
            int match=FindTab(target.Title,items.Select(t=>t.Current.Name).ToArray());
            if (match<0 || items[match].Current.Name!=target.Title) return null;
            object value;
            return items[match].TryGetCurrentPattern(SelectionItemPattern.Pattern,out value)
                ? value as SelectionItemPattern : null;
        }

        static bool OwnsWindow(Target target)
        {
            int pid;
            return GetWindowThreadProcessId(target.Window,out pid)!=0 && pid==target.HostPid &&
                IsWindowVisible(target.Window) && target.Current();
        }

        internal static string FocusTerminal(int pid,Func<bool> current,Stopwatch elapsed)
        {
            var target=Locate(pid,current);
            return target==null ? null : Activate(target,elapsed);
        }

        static string Activate(Target target,Stopwatch elapsed)
        {
            if (target==null || elapsed.ElapsedMilliseconds>2500 || !OwnsWindow(target)) return Unknown;
            var window=target.Window;
            if (IsIconic(window))
            {
                ShowWindowAsync(window,Restore);
                for (int i=0;i<25 && IsIconic(window);i++) Thread.Sleep(12);
            }
            SetForegroundWindow(window);
            for (int i=0;i<25 && GetForegroundWindow()!=window;i++) Thread.Sleep(12);
            if (GetForegroundWindow()!=window || IsIconic(window)) return Denied;
            if (!target.Tabbed) return "";
            try
            {
                var tab=MatchTab(target);
                if (tab==null || elapsed.ElapsedMilliseconds>2600 || GetForegroundWindow()!=window ||
                    !OwnsWindow(target)) return PickTab;
                if (!tab.Current.IsSelected) tab.Select();
                for (int i=0;i<15 && !tab.Current.IsSelected;i++) Thread.Sleep(12);
                return tab.Current.IsSelected && GetForegroundWindow()==window ? "" : PickTab;
            }
            catch (Exception) { return PickTab; }
        }

        internal static string Open(string id,string cwd,bool resume,List<Record> matches,bool uncertain,
            Func<Record,string> focus,Func<string,string,bool> start,Func<Record,bool> attach)
        {
            if (!Valid(id)) return Unknown;
            if (matches.Count>1) return Ambiguous;
            if (matches.Count==1)
            {
                var row=matches[0];
                if (!String.Equals(row.sessionId,id,StringComparison.OrdinalIgnoreCase) || row.entrypoint!="cli")
                    return Unknown;
                if (row.kind=="bg")
                {
                    if (!ClaudeResume.ValidJobId(row.jobId)) return "后台任务编号无效，请在 Claude Code 中查看";
                    return attach(row) ? "已启动连接，请在终端确认后台会话" : "无法连接后台会话，请用 claude agents 查看";
                }
                return row.kind=="interactive" ? focus(row) : Unknown;
            }
            if (uncertain) return Unknown;
            if (!resume) return Missing;
            // The HUD acknowledges only a confirmed focus. A process can start
            // successfully and still fail to restore the requested session.
            return start(id,cwd) ? "已启动 Claude Code，请在终端确认会话恢复" :
                "无法恢复，右键可复制命令到原项目终端";
        }

        internal static async Task<string> FocusAsync(string id,string cwd,bool resume)
        {
            if (!Valid(id)) return Unknown;
            var elapsed=Stopwatch.StartNew();
            // UI Automation must run off the WPF dispatcher on an MTA thread.
            var action=Task.Run(delegate {
                try
                {
                    bool uncertain;
                    var matches=Scan(out uncertain).Where(r=>
                        String.Equals(r.sessionId,id,StringComparison.OrdinalIgnoreCase)).ToList();
                    if (elapsed.ElapsedMilliseconds>2500) return Unknown;
                    return Open(id,cwd,resume,matches,uncertain,
                        row=>FocusTerminal(row.pid,()=>Current(row),elapsed) ?? Unknown,ClaudeResume.Start,Attach);
                }
                catch (Exception) { return Unknown; }
            });
            if (await Task.WhenAny(action,Task.Delay(3500)).ConfigureAwait(false)!=action)
                return "终端响应超时，请检查原窗口";
            return await action.ConfigureAwait(false);
        }
    }
}
