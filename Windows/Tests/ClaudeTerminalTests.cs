using System;
using System.Collections.Generic;
using ClawdIsland;
using Record=ClawdIsland.ClaudeTerminal.Record;

// Pure routing tests, without attaching to a user's console or starting a CLI.
static class ClaudeTerminalTests
{
    const string Key="f296006b-d5ee-4df9-93b0-ee0096c9a3c9";
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }
    static void Main()
    {
        var row=new Record {pid=10,procStart="133000000000000001",sessionId=Key,kind="interactive",entrypoint="cli"};
        Check(ClaudeTerminal.Matches(row,10,133000000000000001L),"matching live session");
        Check(!ClaudeTerminal.Matches(row,11,133000000000000001L) &&
              !ClaudeTerminal.Matches(row,10,133000000000000002L),"PID mismatch/reuse");
        Check(!ClaudeTerminal.Valid(Key+" --help") && !ClaudeTerminal.Valid("claude:"+Key) &&
              !ClaudeTerminal.Valid(Guid.Empty.ToString()) && !ClaudeTerminal.Valid(null),"reject malformed IDs");
        Check(ClaudeTerminal.FindTab("项目甲",new[]{"项目甲的副本","项目甲","项目"})==1,"unique exact tab");
        Check(ClaudeTerminal.FindTab("项目甲",new[]{"项目甲","项目甲"})<0 &&
              ClaudeTerminal.FindTab("项目甲",new[]{"项目甲一"})<0 &&
              ClaudeTerminal.FindTab("",new[]{""})<0,"don't guess from duplicate, partial or empty titles");
        int starts=0,focuses=0;
        var found=new List<Record>();
        Func<bool,bool,string> open=(resume,uncertain)=>ClaudeTerminal.Open(Key,@"C:\Test",resume,found,uncertain,
            m=>{ focuses++; return "focus"; },(id,path)=>{ starts++; return id==Key && path==@"C:\Test"; });
        Check(open(false,false)!="" && open(true,true)!="" && starts==0,"missing or indeterminate won't auto launch");
        Check(!String.IsNullOrEmpty(open(true,false)) && starts==1,"starting a resume is not confirmed focus");
        found.Add(row);
        Check(open(true,false)=="focus" && open(false,true)=="focus" && focuses==2 && starts==1,"live session wins");
        found.Add(row);
        Check(open(true,false)!="" && focuses==2 && starts==1,"multiple matches");
        found.RemoveAt(1);
        row.kind="background";
        Check(open(true,false)!="" && focuses==2 && starts==1,"noninteractive process");
        row.kind="interactive";
        row.sessionId=Guid.NewGuid().ToString("D");
        Check(open(true,false)!="" && focuses==2 && starts==1,"unrelated registry row");
        Console.WriteLine("Passed Claude session matching, tab disambiguation and duplicate launch checks.");
    }
}
