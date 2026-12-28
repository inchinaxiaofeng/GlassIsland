using System;
using System.Collections.Generic;
using System.IO;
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
        int starts=0,focuses=0,attaches=0;
        bool allowed=true;
        var found=new List<Record>();
        Func<bool,bool,string> open=(resume,uncertain)=>ClaudeTerminal.Open(Key,@"C:\Test",resume,found,uncertain,
            m=>{ focuses++; return "focus"; },(id,path)=>{ starts++; return id==Key && path==@"C:\Test"; },
            m=>{ attaches++; return allowed && m.jobId=="0123abcd"; });
        Check(open(false,false)!="" && open(true,true)!="" && starts==0,"missing or indeterminate won't auto launch");
        Check(!String.IsNullOrEmpty(open(true,false)) && starts==1,"starting a resume is not confirmed focus");
        found.Add(row);
        Check(open(true,false)=="focus" && open(false,true)=="focus" && focuses==2 && starts==1,"live session wins");
        found.Add(row);
        Check(open(true,false)!="" && focuses==2 && starts==1,"multiple matches");
        found.RemoveAt(1);
        row.kind="background";
        Check(open(true,false)!="" && focuses==2 && starts==1,"noninteractive process");
        row.kind="bg";
        Check(open(false,false)!="" && attaches==0,"missing job id");
        row.jobId="0123abcd";
        Check(open(false,true).StartsWith("已启动") && open(true,false).StartsWith("已启动") &&
            attaches==2 && starts==1 && focuses==2,
            "a live worker always attaches instead of resuming");
        allowed=false;
        Check(open(true,false)!="" && starts==1 && attaches==3,"attach failure never starts a duplicate");
        found.Add(row);
        Check(open(false,false)!="" && attaches==3,"ambiguous background owner");
        found.RemoveAt(1);
        row.entrypoint="sdk";
        Check(open(false,false)!="" && attaches==3,"reject non-CLI workers");
        row.entrypoint="cli";
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N"));
        var folder=Directory.CreateDirectory(Path.Combine(root,"jobs",row.jobId));
        string job=Path.Combine(folder.FullName,"state.json");
        Check(!ClaudeTerminal.VerifiedJob(row,root),"missing job");
        File.WriteAllText(job,"{\"sessionId\":\""+Key+"\",\"state\":\"done\"}");
        Check(ClaudeTerminal.VerifiedJob(row,root),"idle live job remains attachable");
        File.WriteAllText(job,"{\"sessionId\":\""+Guid.NewGuid()+"\"}");
        Check(!ClaudeTerminal.VerifiedJob(row,root),"reject reassigned job");
        File.WriteAllText(job,"{");
        Check(!ClaudeTerminal.VerifiedJob(row,root),"incomplete state is not evidence");
        foreach (string agent in new[]{"codex","antigravity"})
        {
            int resumed=0;
            Func<bool> launch=()=>{ resumed++; return true; };
            Check(AgentTerminal.Route(agent,true,1,()=>"focused",launch)=="focused","active owner wins");
            Check(AgentTerminal.Route(agent,true,1,()=>null,launch)!="" && resumed==0,"no second terminal");
            Check(AgentTerminal.Route(agent,true,2,null,launch)!="" &&
                AgentTerminal.Route(agent,true,-1,null,launch)!="" && resumed==0,"unknown owner is not gone");
            Check(AgentTerminal.Route(agent,false,0,null,launch)!="" && resumed==0,"no implicit resume");
            Check(AgentTerminal.Route(agent,true,0,null,launch).StartsWith("已启动") && resumed==1,
                "explicit client resume is not confirmed focus");
            Check(AgentTerminal.LockPath(agent,Key+" /?",root,null)==null,"reject invalid lock ID");
        }
        Check(AgentTerminal.Route("codex",false,0,null,null)==null,"keep Codex thread link fallback");
        Check(AgentTerminal.LockPath("codex",Key,root,root)==Path.Combine(root,"thread-writer-locks",Key+".lock") &&
            AgentTerminal.LockPath("antigravity",Key,root,null)==Path.Combine(root,@".gemini\antigravity-cli\presence",Key+".lock"),
            "agent-specific locks");
        row.kind="interactive";
        row.sessionId=Guid.NewGuid().ToString("D");
        Check(open(true,false)!="" && focuses==2 && starts==1,"unrelated registry row");
        Console.WriteLine("Passed Claude attach and tab resolution, Codex and Antigravity owner routing and duplicate launch checks.");
    }
}
