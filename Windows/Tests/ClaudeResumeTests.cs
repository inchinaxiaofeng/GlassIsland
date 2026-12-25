using System;
using System.IO;
using ClawdIsland;

// Only exercise request preparation. No console is created or command run.
static class ClaudeResumeTests
{
    static void Check(bool condition,string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    static void Main()
    {
        const string id="a0000001-0000-4000-8000-00000000000b";
        // Keep the WinGet path within the legacy compiler's MAX_PATH limit.
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"r-"+Guid.NewGuid().ToString("N").Substring(0,10));
        string profile=Path.Combine(root,"示例 用户");
        string appData=Path.Combine(profile,"L");
        string project=Path.Combine(root,"测试项目 A & B");
        string package=Path.Combine(appData,
            @"Microsoft\WinGet\Packages\Anthropic.ClaudeCode_Microsoft.Winget.Source_8wekyb3d8bbwe\claude.exe");
        string native=Path.Combine(profile,@".local\bin\claude.exe");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(Path.GetDirectoryName(package));
        Directory.CreateDirectory(Path.GetDirectoryName(native));
        Func<string,string,ClaudeResume.Launch> prepare=(key,cwd)=>ClaudeResume.Prepare(key,cwd,profile,appData);
        File.WriteAllText(Path.Combine(project,"claude.exe"),"ignored");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(native),"claude.cmd"),"ignored");
        Check(prepare(id,project)==null,"Never run a project binary, script or PATH fallback");
        File.WriteAllText(package,"WinGet placeholder");
        var winget=prepare(id.ToUpperInvariant(),project);
        Check(winget!=null && winget.Exe==package && winget.Directory==project &&
              winget.Command=="\""+package+"\" --resume "+id,"WinGet executable and canonical ID");
        File.WriteAllText(native,"native placeholder");
        var direct=prepare(id,project.Replace('\\','/')+"/");
        Check(direct!=null && direct.Exe==native && direct.Directory==project &&
              direct.Command=="\""+native+"\" --resume "+id,"Native executable and separate working directory");
        var job=ClaudeResume.Prepare("1234abcd",project,profile,appData,true);
        Check(job!=null && job.Exe==native && job.Command=="\""+native+"\" attach 1234abcd","exact attach command");
        foreach (var bad in new[]{null,"",id,"--help  ","1234abcg","12/45abc","1234abcd\n","1234abcd echo"})
            Check(ClaudeResume.Prepare(bad,project,profile,appData,true)==null,"reject invalid job ID");
        string codex=Path.Combine(profile,@"app\resources\codex.exe");
        string agy=Path.Combine(appData,@"agy\bin\agy.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(codex));
        Directory.CreateDirectory(Path.GetDirectoryName(agy));
        File.WriteAllText(codex,"test");
        File.WriteAllText(agy,"test");
        Check(ClaudeResume.PrepareClient("codex",id,project,appData,profile).Command==
            "\""+codex+"\" resume "+id,"Codex desktop package CLI");
        Check(ClaudeResume.PrepareClient("antigravity",id,project,appData,profile).Command==
            "\""+agy+"\" --conversation "+id,"Antigravity CLI");
        Check(ClaudeResume.PrepareClient("other",id,project,appData,profile)==null &&
            ClaudeResume.PrepareClient("codex",id+"?",project,appData,profile)==null &&
            ClaudeResume.PrepareClient("antigravity",id,project+"\\..",appData,profile)==null &&
            ClaudeResume.PrepareClient("codex",id,project,appData,null)==null,"reject invalid client launch");
        foreach (var key in new[]{null,"","claude:"+id,id+" --help",id+"\n"," "+id,id.Replace("-",""),
            "{"+id+"}",id.Substring(0,35)+"g",id.Substring(0,35)+"\0",id+" & echo x"})
            Check(prepare(key,project)==null,"Reject non-UUID or extra arguments");
        foreach (var cwd in new[]{null,"",".","relative","file:///C:/work",@"\\server\share",@"\\?\C:\",
            @"\\.\pipe\test",@"C:folder",@"\folder",project+"\\..",project+"\\.",project+" ",project+".",
            project+":stream",project+"\0",project+"\"",project+"\n",project+"\\missing",package,"cmd.exe /c x"})
            Check(prepare(id,cwd)==null,"Reject missing, nonlocal, invalid or ambiguous project paths");
        Console.WriteLine("Passed isolated Claude resume executable, working directory and UUID checks.");
    }
}
