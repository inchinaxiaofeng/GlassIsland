using System;
using System.IO;
using System.Linq;
using System.Text;
using ClawdIsland;

internal static class MailTests
{
    static readonly string Root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mail-"+Guid.NewGuid().ToString("N"));
    const string Meta="{\"protocol_version\":\"0.1\",\"store_id\":\"sample\"}";
    static void Write(string name,string text)
    {
        var path=Path.Combine(Root,name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path,text,new UTF8Encoding(false));
    }

    static void Message(string id,string sender,string to,string thread,string rest="",string body="")
    {
        Write("messages/"+id+"_sample.md","---\r\nid: "+id+"\r\nfrom: "+sender+
              "\r\nto:"+to+"\r\nthread_id: "+thread+
              "\r\nsubject: \"测试\\\"主题\\\"\"\r\ncreated_at: \"2026-12-24T10:30:00.000Z\"\r\n"+
              "type: note\r\n"+rest+"---\r\n\r\n"+body+"\r\n");
    }

    static void Check(bool value,string name)
    {
        if (!value) throw new Exception(name);
    }

    static void Rejected(Action attempt,string name)
    {
        try { attempt(); }
        catch (ArgumentException) { return; }
        catch (IOException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception(name);
    }

    static void Main()
    {
        foreach (var bad in new[]{@"\\machine\share",@"\\?\C:\fake",@"C:\mail\..\other","mail",@"C:file",@"D:\mail:stream"})
            Rejected(()=>new AgentMailStore(bad),"Unsafe home");
        var store=new AgentMailStore(Root);
        Check(store.MatchesHome(Root.Replace('\\','/')+"/") &&
              new AgentMailStore(Root+"\\").MatchesHome(Root),"Same mailbox with alternate separators");
        Check(!store.MatchesHome(Root+"-other"),"Do not open a different mailbox");
        Rejected(()=>store.MatchesHome(Root+@"\..\other"),"Unsafe workbench home");
        Rejected(()=>store.Read(),"Missing mailbox");
        Directory.CreateDirectory(Path.Combine(Root,"messages"));
        Write(".agent_mail.json",Meta);
        Check(store.Read().Messages.Count==0,"Empty mailbox");
        Message("A1","agy","\r\n  - \"human#session\"","A1","","私人消息\n---\n尾部");
        Message("A2","human"," [codex]","A1","cc: [human]\r\n","回复");
        Message("A3","codex"," [cc]","A3","","Agent 间消息");
        Message("A4","cc"," [all]","A4");
        Message("A5","codex"," [agy]","A5","cc:\r\n  - human\r\n");
        Message("A6","cc"," [human]","A6");
        Message("A7","cc"," [human]","A7");
        Message("A8","human"," [human]","A8");
        Message("A9","agy"," [\"@plan\"]","A9","plan_id: work\r\n");
        Message("B1","agy","\r\n  - \"@plan:other\"","B1");
        Message("B2","agy"," [\"@plan:updated\"]","B2");
        Message("B3","codex"," [\"*\"]","B3","",new string('字',18000));
        Write("plans/work/plan.md","---\nid: work\nparticipants:\n  - human\n---\n");
        Write("plans/updated/plan.md","---\nid: updated\ncreated_by: cc\n---\n");
        Write("plans/updated/updates/added.md","---\nadd_participants: [human]\n---\n");
        Write("cursors/human__desktop.json","{\"agent_id\":\"human\",\"acked_ids\":[\"A4\"],\"archived_ids\":[\"A6\"]}");
        Write("cursors/human__notebook.json","{\"read_ids\":[\"A7\"]}");
        Write("cursors/human__wrong.json","{\"agent_id\":\"cc\",\"read_ids\":[\"A1\"]}");
        Write("cursors/codex__desktop.json","{\"read_ids\":[\"A5\"]}");
        Write("messages/notmail.md","---\nid: error\nfrom: agy\n"+new string('x',70000));
        string[] files=Directory.GetFiles(Root,"*",SearchOption.AllDirectories);
        var modified=files.Select(File.GetLastWriteTimeUtc).ToArray();
        var snapshot=store.Read();
        Check(snapshot.Messages.Count==11 && snapshot.Messages[0].Id=="B3","All recent messages except archived");
        Check(snapshot.Unread.SetEquals(new[]{"A1","A5","A8","A9","B2","B3"}),"Recipient, plan and cursor merge");
        Check(snapshot.Messages.All(x=>x.Body==null),"Metadata only");
        Check(snapshot.Messages.Single(x=>x.Id=="A7").Incoming && !snapshot.Messages.Single(x=>x.Id=="A3").Incoming,
              "Inbox includes read messages and excludes agent-only messages");
        var chosen=snapshot.Messages.Single(x=>x.Id=="A1");
        Check(chosen.Subject=="测试\"主题\"" && chosen.To=="human#session","Unicode and recipient");
        store.Read();
        var rows=store.Thread(chosen);
        Check(rows.Count==2 && rows[0].Id=="A1" && rows[1].Id=="A2" &&
              rows[0].Body=="私人消息\n---\n尾部" && rows[1].Body=="回复","Chronological history");
        Check(chosen.Body==null,"Preview is separate from cached headers");
        Check(store.Thread(snapshot.Messages[0])[0].Body.EndsWith("…"),"Long bodies are bounded");
        Check(modified.SequenceEqual(files.Select(File.GetLastWriteTimeUtc)) &&
              files.Length==Directory.GetFiles(Root,"*",SearchOption.AllDirectories).Length,"No writes");
        Write("cursors/human__new.json","{\"read_ids\":[\"A1\"]}");
        Check(!store.Read().Unread.Contains("A1"),"Cursor refresh");
        Message("A1","cc"," [human]","different","",new string('z',20));
        Rejected(()=>store.Thread(chosen),"Thread changed during selection");
        Message("A1","cc"," [human]","A1","",new string('z',100));
        Write("cursors/human__new.json","{\"archived_ids\":[\"A1\"]}");
        Rejected(()=>store.Thread(chosen),"Archived during selection");
        for (int i=0;i<102;i++) Message("C"+i.ToString("D3"),"cc"," [human]","C000");
        var start=store.Read().Messages.Single(x=>x.Id=="C000");
        var history=store.Thread(start);
        Check(history.Count==100 && history.First().Id=="C000","Window includes selected message");
        Write(".agent_mail.json","{\"external\":true,\"store_id\":\"sample\"}");
        Rejected(()=>store.Read(),"External mailbox");
        Write(".agent_mail.json","{\"store_id\":\"new-id\"}");
        Rejected(()=>store.Read(),"Replaced mailbox");
        CheckDraftStore();
        Console.WriteLine("Passed Agent Mail local history, read-only, cursor, draft store and scope checks.");
    }

    static void CheckDraftStore()
    {
        string draftFile=Path.Combine(Root,"drafts","island-drafts.json");
        var drafts=new MailDraftStore(draftFile);
        Check(!drafts.HasUnsavedDrafts && drafts.Count==0,"Fresh draft store is empty");

        // Isolated by (store_id, identity, thread_key)
        drafts.Set(new MailDraft { StoreId="store-a", Identity="human@a", ThreadKey="new", To="cc@a", Subject="S1", Body="Body A" });
        drafts.Set(new MailDraft { StoreId="store-a", Identity="human@a", ThreadKey="T1", ReplyTo="M1", To="cc@a", Subject="Re: S1", Body="Reply A" });
        drafts.Set(new MailDraft { StoreId="store-b", Identity="human@b", ThreadKey="T1", ReplyTo="M1", To="cc@b", Subject="Re: S2", Body="Reply B" });
        Check(drafts.HasUnsavedDrafts && drafts.Count==3,"Three isolated drafts saved");
        Check(drafts.HasDraftFor("store-a","human@a","new"),"Has new draft");
        Check(drafts.HasDraftFor("store-a","human@a","T1"),"Has thread draft in store-a");
        Check(drafts.HasDraftFor("store-b","human@b","T1"),"Has thread draft in store-b");
        Check(!drafts.HasDraftFor("store-a","other@a","T1"),"Different identity is isolated");

        // Reload from disk preserves all drafts
        var reloaded=new MailDraftStore(draftFile);
        Check(reloaded.Count==3 && reloaded.Get("store-a","human@a","T1").Body=="Reply A" &&
              reloaded.Get("store-b","human@b","T1").Body=="Reply B","Drafts survive reload");

        // Clearing one key preserves others
        reloaded.Remove("store-a","human@a","T1");
        Check(!reloaded.HasDraftFor("store-a","human@a","T1") &&
              reloaded.HasDraftFor("store-a","human@a","new") &&
              reloaded.HasDraftFor("store-b","human@b","T1"),"Remove clears only target key");

        // Corrupt JSON is ignored safely
        string corruptFile=Path.Combine(Root,"drafts","corrupt.json");
        File.WriteAllText(corruptFile,"{not valid json",new UTF8Encoding(false));
        var corrupt=new MailDraftStore(corruptFile);
        Check(!corrupt.HasUnsavedDrafts && corrupt.Count==0,"Corrupt draft JSON ignored safely");

        // Oversize JSON (>256KB) is ignored safely
        string bigFile=Path.Combine(Root,"drafts","oversize.json");
        File.WriteAllText(bigFile,"{\"version\":1,\"drafts\":[{\"Body\":\""+new string('x',MailDraftStore.MaxDraftBytes+100)+"\"}]}",new UTF8Encoding(false));
        var big=new MailDraftStore(bigFile);
        Check(!big.HasUnsavedDrafts && big.Count==0,"Oversize draft JSON ignored safely");
    }
}
