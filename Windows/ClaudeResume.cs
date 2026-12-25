using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ClawdIsland
{
    // Explicit user action only. Never pass project paths or HUD text through
    // a shell, look for a binary in the project, or supply a prompt to Claude.
    internal static class ClaudeResume
    {
        const uint NewConsole=0x00000010;
        const string Package=@"Microsoft\WinGet\Packages\Anthropic.ClaudeCode_Microsoft.Winget.Source_8wekyb3d8bbwe\claude.exe";

        [StructLayout(LayoutKind.Sequential)]
        struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved,Desktop,Title;
            public int X,Y,XSize,YSize,XChars,YChars,Fill,Flags;
            public short ShowWindow,ReservedSize;
            public IntPtr ReservedData,Input,Output,Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInfo
        {
            public IntPtr Process,Thread;
            public int ProcessId,ThreadId;
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern bool CreateProcessW(string application,StringBuilder command,
            IntPtr processAttributes,IntPtr threadAttributes,bool inherit,uint flags,
            IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo process);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static string LocalFolder(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length<3 || path[1]!=':' ||
                !((path[0]>='A' && path[0]<='Z') || (path[0]>='a' && path[0]<='z')) ||
                (path[2]!='\\' && path[2]!='/') || path.IndexOf(':',2)>=0) return null;
            var parts=path.Substring(3).Split('\\','/');
            foreach (var part in parts)
                if (part.EndsWith(".",StringComparison.Ordinal) || part.EndsWith(" ",StringComparison.Ordinal) ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars())>=0) return null;
            var root=new DriveInfo(path.Substring(0,1));
            if (root.DriveType!=DriveType.Fixed) return null;
            var directory=root.RootDirectory;
            foreach (var part in parts)
            {
                if (part.Length==0) continue;
                directory=new DirectoryInfo(Path.Combine(directory.FullName,part));
                if (!directory.Exists || (directory.Attributes&FileAttributes.ReparsePoint)!=0) return null;
            }
            return directory.Exists ? directory.FullName : null;
        }

        static string Binary(string folder,string relative)
        {
            if (String.IsNullOrEmpty(folder)) return null;
            var directory=LocalFolder(Path.Combine(folder,Path.GetDirectoryName(relative)));
            if (directory==null) return null;
            var file=new FileInfo(Path.Combine(directory,"claude.exe"));
            return file.Exists && (file.Attributes&FileAttributes.ReparsePoint)==0 ? file.FullName : null;
        }

        internal sealed class Launch
        {
            public string Exe,Command,Directory;
        }

        // Tests supply isolated profile roots. The launch path always uses the
        // OS profile folders and only the exact Claude Code install locations.
        internal static Launch Prepare(string id,string cwd,string profile,string appData)
        {
            Guid parsed;
            if (id==null || id.Length!=36 || !Guid.TryParseExact(id,"D",out parsed) ||
                !String.Equals(id,parsed.ToString("D"),StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var directory=LocalFolder(cwd);
                if (directory==null) return null;
                var exe=Binary(profile,@".local\bin\claude.exe") ?? Binary(appData,Package);
                if (exe==null) return null;
                return new Launch { Exe=exe,Directory=directory,Command="\""+exe+"\" --resume "+parsed.ToString("D") };
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }

        internal static bool Start(string id,string cwd)
        {
            var launch=Prepare(id,cwd,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (launch==null) return false;
            var startup=new StartupInfo { Size=Marshal.SizeOf(typeof(StartupInfo)) };
            ProcessInfo handles;
            if (!CreateProcessW(launch.Exe,new StringBuilder(launch.Command),IntPtr.Zero,IntPtr.Zero,
                false,NewConsole,IntPtr.Zero,launch.Directory,ref startup,out handles)) return false;
            CloseHandle(handles.Thread);
            CloseHandle(handles.Process);
            return true;
        }
    }
}
