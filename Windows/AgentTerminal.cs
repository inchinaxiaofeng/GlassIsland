using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ClawdIsland
{
    // Codex and agy leave empty lock files after exit. Only a live owner
    // of this exact UUID can identify a terminal. Query on clicks, not ticks.
    internal static class AgentTerminal
    {
        const string Unknown="无法确认会话进程，请右键复制恢复命令";
        const string Busy="会话仍在运行，请检查原终端";
        const string Missing="未找到运行中的终端，右键可恢复会话";

        [StructLayout(LayoutKind.Sequential)]
        struct Owner
        {
            public int Pid;
            public System.Runtime.InteropServices.ComTypes.FILETIME Start;
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct App
        {
            public Owner Process;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Service;
            public int Type,Status,Session,Restartable;
        }

        [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int RmStartSession(out uint handle,uint flags,StringBuilder key);
        [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int RmRegisterResources(uint handle,uint count,string[] files,uint apps,IntPtr owners,
            uint services,IntPtr names);
        [DllImport("rstrtmgr.dll",ExactSpelling=true)]
        static extern int RmGetList(uint handle,out uint needed,ref uint count,[Out] App[] apps,ref uint reasons);
        [DllImport("rstrtmgr.dll",ExactSpelling=true)]
        static extern int RmEndSession(uint handle);

        // A null result means the check failed. An empty list is a successful
        // lookup with no owner. Never request a shutdown or restart.
        static Owner[] Owners(string file)
        {
            uint handle;
            if (RmStartSession(out handle,0,new StringBuilder(33))!=0) return null;
            try
            {
                if (RmRegisterResources(handle,1,new[]{file},0,IntPtr.Zero,0,IntPtr.Zero)!=0) return null;
                uint count=8,needed,reasons=0;
                var apps=new App[count];
                if (RmGetList(handle,out needed,ref count,apps,ref reasons)!=0) return null;
                var result=new Owner[count];
                for (int i=0;i<count;i++) result[i]=apps[i].Process;
                return result;
            }
            finally { RmEndSession(handle); }
        }

        static bool Current(Owner owner,string client)
        {
            long stamp=((long)owner.Start.dwHighDateTime<<32) | (uint)owner.Start.dwLowDateTime;
            using (var self=Process.GetCurrentProcess())
            using (var p=Process.GetProcessById(owner.Pid))
                return p.SessionId==self.SessionId && p.StartTime.ToFileTimeUtc()==stamp &&
                    String.Equals(p.ProcessName,client,StringComparison.OrdinalIgnoreCase) && !p.HasExited;
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagesByPackageFamily(string family,ref uint count,
            [Out] IntPtr[] names,ref uint length,[Out] char[] buffer);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagePathByFullName(string name,ref uint length,StringBuilder path);

        // Resolve the current signed Store package, not PATH or a project binary.
        internal static string CodexRoot()
        {
            const string family="OpenAI.Codex_2p2nqsd0c76g0";
            uint count=0,len=0;
            if (GetPackagesByPackageFamily(family,ref count,null,ref len,null)!=122 ||
                count==0 || count>64 || len>32768) return null;
            var names=new char[len];
            if (GetPackagesByPackageFamily(family,ref count,new IntPtr[count],ref len,names)!=0) return null;
            foreach (var name in new string(names).Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries))
            {
                var path=new StringBuilder(1024);
                uint size=(uint)path.Capacity;
                if (GetPackagePathByFullName(name,ref size,path)==0 &&
                    File.Exists(Path.Combine(path.ToString(),@"app\resources\codex.exe"))) return path.ToString();
            }
            return null;
        }

        internal static string LockPath(string source,string id,string profile,string codexHome)
        {
            if (!ClaudeTerminal.Valid(id)) return null;
            string folder;
            if (source=="codex")
                folder=Path.Combine(String.IsNullOrWhiteSpace(codexHome) ? Path.Combine(profile,".codex") : codexHome,
                    "thread-writer-locks");
            else if (source=="antigravity") folder=Path.Combine(profile,@".gemini\antigravity-cli\presence");
            else return null;
            return Path.Combine(folder,id.ToLowerInvariant()+".lock");
        }

        // null asks the caller to open this exact Codex thread via its desktop URI.
        internal static string Route(string source,bool resume,int owners,Func<string> focus,Func<bool> start)
        {
            if (source!="codex" && source!="antigravity") return Unknown;
            if (owners==1)
            {
                string result=focus();
                if (result!=null) return result;
                return source=="codex" ? null : Busy;
            }
            if (owners==0 && resume)
                return start() ? "已启动客户端，请在终端确认会话恢复" : "无法启动客户端，请右键复制恢复命令";
            if (source=="codex" && !resume) return null;
            return owners==0 ? Missing : Unknown;
        }

        internal static Task<string> OpenAsync(string source,string id,string cwd,bool resume)
        {
            return Task.Run(delegate {
                var elapsed=Stopwatch.StartNew();
                string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string path=LockPath(source,id,profile,Environment.GetEnvironmentVariable("CODEX_HOME"));
                if (path==null) return Unknown;
                try
                {
                    if (ClaudeResume.LocalFolder(Path.GetDirectoryName(path))==null)
                        return source=="codex" && !resume ? null : Unknown;
                    if ((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                        return Unknown;
                    var owners=Owners(path);
                    if (elapsed.ElapsedMilliseconds>3000) return "查询终端超时，请稍后重试";
                    return Route(source,resume,owners==null ? -1 : owners.Length,delegate {
                        Owner owner=owners[0];
                        string client=source=="codex" ? "codex" : "agy";
                        if (!Current(owner,client)) return null;
                        return ClaudeTerminal.FocusTerminal(owner.Pid,()=>Current(owner,client),elapsed);
                    },delegate {
                        string root=source=="codex" ? CodexRoot() : null;
                        // Recheck after resolving the executable. Another client
                        // might have opened the session since the initial click.
                        var again=Owners(path);
                        if (again==null || again.Length!=0) return false;
                        return ClaudeResume.Run(ClaudeResume.PrepareClient(source,id,cwd,
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),root));
                    });
                }
                catch (Exception) { return source=="codex" && !resume ? null : Unknown; }
            });
        }
    }
}
