using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ClawdIsland;

// The handler never connects to a user's HUD or opens a link or terminal.
static class HudTests
{
    const string Id = "00000000-0000-0000-0000-00000000000a";
    const string Chat = "https://applink.feishu.cn/client/chat/open?openChatId=oc_a1_B-X&position=103";
    const string ThreadLink = "https://applink.feishu.cn/client/thread/open?open_chat_id=oc_ab&open_thread_id=omt_A-b_1" +
                              "&openchatid=oc_ab&openthreadid=omt_A-b_1&thread_position=9";
    sealed class Fake : HttpMessageHandler
    {
        public string Reply, Last;
        public HttpStatusCode Code = HttpStatusCode.OK;
        public Dictionary<string, object> Body;
        public int Calls;
        public string ExpectedKey;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Check(request.RequestUri.GetLeftPart(UriPartial.Authority) == "http://127.0.0.1:23338", "loopback");
            Last = request.Method.Method + " " + request.RequestUri.AbsolutePath;
            IEnumerable<string> keys;
            bool hasKey = request.Headers.TryGetValues("X-Clawd-Inbox-Key", out keys);
            if (Last == "POST /api/inbox/original")
                Check(hasKey && String.Join(",", keys) == ExpectedKey && request.RequestUri.Query == "", "original key");
            else
                Check(!hasKey, "no key outside original endpoint");
            if (request.Content != null)
            {
                Check(request.Content.Headers.ContentType.MediaType == "application/json", "JSON");
                var json = await request.Content.ReadAsStringAsync();
                Body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            }
            return new HttpResponseMessage(Code) { Content = new StringContent(Reply, Encoding.UTF8, "application/json") };
        }
    }

    static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
    }

    static void CheckLinks(FeishuSource item)
    {
        foreach (var url in new[] { Chat, ThreadLink })
        {
            item.Url = url;
            Check(item.Url == url && item.OriginalTarget(true) == url, "unchanged web target");
            Check(item.OriginalTarget(false) == url.Replace("https:", "feishu:"), "native scheme only");
        }
        foreach (var value in new[] {
            null, "", " " + Chat, Chat + "\n", Chat + "\0", Chat + "&other=1", Chat + "#link",
            Chat.Replace("https:", "file:"), Chat.Replace("https:", "http:"), Chat.Replace("https:", "feishu:"),
            Chat.Replace(".cn/", ".cn.example.org/"), Chat.Replace(".cn/", ".cn:443/"),
            Chat.Replace(".cn/", ".cn@example.org/"), Chat.Replace("chat/open", "chat/../chat/open"),
            Chat.Replace("chat/open", "chat%2fopen"), Chat.Replace("oc_a1_B-X", "oc_"),
            Chat.Replace("oc_a1_B-X", "oc_%22"), Chat.Replace("103", "１２３"), Chat.Replace("103", "-1"),
            ThreadLink.Replace("openchatid=oc_ab", "openchatid=oc_b"),
            ThreadLink.Replace("openthreadid=omt_A", "openthreadid=omt_B"),
            ThreadLink.Replace("omt_", "om_"), ThreadLink.Replace("&thread_position=9", ""),
            Chat + new string('1',2048) })
        {
            item.Url = value;
            Check(item.Url == "" && item.OriginalTarget(false) == "" && item.OriginalTarget(true) == "",
                  "reject noncanonical original link");
        }
    }

    static async Task CheckTodoLinks()
    {
        var fake = new Fake();
        using (var hud = new Hud(fake, _ => { throw new Exception("unexpected launch"); }))
        {
            fake.Reply = @"{""sessions"":[],""todos"":[
                {""id"":1,""title"":""跟进发布"",""inbox_url"":""" + Chat + @"""},
                {""id"":2,""title"":""核对报告"",""status"":""done"",""inbox_url"":""" + ThreadLink + @"""},
                {""id"":3,""title"":""手动添加""},
                {""id"":4,""inbox_url"":""file:///example""},
                {""id"":5,""inbox_url"":{""href"":""" + Chat + @"""}},
                {""id"":6,""inbox_url"":null}]}";
            var tasks = (await hud.ReadAsync()).Todos;
            Check(tasks.Count == 6 && fake.Calls == 1, "links require no secondary lookup");
            Check(tasks[0].Url == Chat && tasks[0].Due == "", "accepted task without deadline");
            Check(tasks[1].Done && tasks[1].Url == ThreadLink, "completed task keeps thread position");
            for (int i = 2; i < tasks.Count; ++i)
                Check(tasks[i].Id == i+1 && tasks[i].Url == "", "bad optional link preserves task");
        }
    }

    static async Task CheckOriginal()
    {
        var fake = new Fake { ExpectedKey = new string('a',64) };
        var item = new InboxItem { Source = "demo", Version = "v1", Url = Chat };
        int reads = 0;
        using (var hud = new Hud(fake, _ => { throw new Exception("unexpected launch"); },
                                 () => { reads++; return fake.ExpectedKey; }))
        {
            fake.Reply = @"{""ok"":true,""text"":""第一行\n第二行"",""origin"":""项目群""}";
            var original = await hud.OriginalAsync(item);
            Check(original.Text == "第一行\n第二行" && original.Origin == "项目群", "original response");
            Check(fake.Last == "POST /api/inbox/original" && fake.Body.Count == 2 &&
                  (string)fake.Body["source"] == "demo" && (string)fake.Body["version"] == "v1", "original reference only");
            fake.Reply = @"{""sessions"":[],""todos"":[]}";
            await hud.ReadAsync();
            fake.Reply = @"{""ok"":true}";
            await hud.ReviewAsync(item,false);
            Check(reads == 1, "only direct requests read key");
            fake.Reply = @"{""sessions"":[],""todos"":[],""inbox"":[
                {""source"":""x"",""version"":""1"",""title"":""A"",""url"":{""href"":""https://example.org""}},
                {""source"":""y"",""version"":""2"",""title"":""B"",""url"":""file:///example""}]}";
            var malformed = await hud.ReadAsync();
            Check(malformed.Inbox.Count == 2 && malformed.Inbox.TrueForAll(i => i.Url == ""),
                  "bad optional URLs do not hide suggestions or become links");
            fake.ExpectedKey = new string('0',64);
            fake.Code = HttpStatusCode.Conflict;
            try { await hud.OriginalAsync(item); throw new Exception("stale original"); }
            catch (InboxConflictException) { }
            fake.Code = HttpStatusCode.Forbidden;
            try { await hud.OriginalAsync(item); throw new Exception("unauthorized original"); }
            catch (HttpRequestException) { }
            fake.Code = HttpStatusCode.OK;
            foreach (var invalid in new[] {
                @"{""ok"":false,""text"":""text"",""origin"":""chat""}", @"{""ok"":true}",
                @"{""ok"":true,""origin"":""chat"",""text"":"" ""}", @"{""ok"":true,""origin"":""chat"",""text"":5}",
                @"{""ok"":true,""text"":""text"",""origin"":null}" })
            {
                fake.Reply = invalid;
                try { await hud.OriginalAsync(item); throw new Exception("incomplete original"); }
                catch (InvalidDataException) { }
            }
            int calls = fake.Calls;
            foreach (var key in new[] { null, "", new string('g',64), new string('F',64), new string('a',63),
                                        new string('b',64) + "\n", new string('c',64) + " " })
            {
                fake.ExpectedKey = key;
                try { await hud.OriginalAsync(item); throw new Exception("invalid key"); }
                catch (InvalidDataException) { }
            }
            Check(calls == fake.Calls, "invalid keys do not leave client");
        }
    }

    static async Task CheckSessionTitles()
    {
        var fake = new Fake();
        using (var hud = new Hud(fake,_=>{ throw new Exception("unexpected link"); }))
        {
            fake.Reply=@"{""sessions"":[
                {""id"":""claude:s1"",""workspace"":""same"",""status"":""RUNNING"",""summarizedTitle"":true,
                 ""conversationTitle"":""排查离线同步失败"",""requestPreview"":""核对重试次数""},
                {""id"":""claude:s2"",""workspace"":""same"",""status"":""RUNNING"",""summarizedTitle"":true,
                 ""conversationTitle"":""更新架构设计文档"",""requestPreview"":""<task-notification><task-id>hidden""},
                {""id"":""claude:s3"",""workspace"":""same"",""status"":""RUNNING"",
                 ""conversationTitle"":""<task-notification> hidden"",""requestPreview"":""<system-reminder> hidden""},
                {""id"":""codex:s4"",""status"":""DONE"",""conversationTitle"":""https://example.test/private"",
                 ""requestPreview"":""# Files mentioned by the user: hidden ## My request: 调整主题""},
                {""id"":""codex:s5"",""status"":""DONE"",""workspace"":""https-github-com-example-repo"",
                 ""conversationTitle"":""C:\\Private directory\\file.md"",""requestPreview"":""<local-command-stdout>hidden""},
                {""id"":""codex:s6"",""status"":""RUNNING"",""task"":""[https://example.test](https://example.test) 检查安装包""},
                {""id"":""s7"",""status"":""DONE"",""conversationTitle"":""手动命名"",""requestPreview"":""手动命名""},
                {""id"":""s8"",""status"":""DONE"",""conversationTitle"":""<hook_event> hidden"",""requestPreview"":""继续""}
            ],""todos"":[]}";
            var cards=(await hud.ReadAsync()).Sessions;
            Check(cards[0].SummarizedTitle && cards[0].Title=="排查离线同步失败" && cards[0].Preview=="核对重试次数",
                  "stable summary with a separate request");
            Check(cards[1].Title=="更新架构设计文档" && cards[1].Preview=="","suppress task XML");
            Check(cards[2].Title=="same · s3" && cards[2].Preview=="","project and short id fallback");
            Check(cards[3].Title=="调整主题" && cards[3].Preview=="","prefer request to old URL title");
            Check(cards[4].Title=="会话 s5" && Session.ProjectLabel(cards[4].Workspace)=="","hide path and slug");
            Check(cards[5].Title=="检查安装包","remove URL wrappers");
            Check(cards[6].Title=="手动命名" && !cards[6].SummarizedTitle && cards[6].Preview=="","legacy name");
            Check(cards[7].Title=="会话 s8" && cards[7].Preview=="","ignore metadata and short confirmations");
        }
    }

    static async Task CheckClientRouting()
    {
        var fake=new Fake();
        string link=null, requested=null;
        using (var hud=new Hud(fake,x=>{ link=x; return true; },null,null,
            ()=>new Dictionary<string,string> { {Id,"beef0001"} },
            (agent,id,cwd,resume)=>{
                Check(id==Id && cwd==@"C:\Test","use exact original session and working directory");
                requested=agent+(resume?" restore":" focus");
                return Task.FromResult(AgentTerminal.Route(agent,resume,agent=="codex" || resume ? 0 : 1,
                    ()=>"",()=>true));
            }))
        {
            fake.Reply=@"{""sessions"":[
                {""id"":""claude:00000000-0000-0000-0000-00000000000a"",""status"":""DONE""},
                {""id"":""codex:00000000-0000-0000-0000-00000000000a"",""status"":""BG_WAIT"",""isCLI"":true,""workspacePath"":""C:\\Test""},
                {""id"":""00000000-0000-0000-0000-00000000000a"",""status"":""DONE"",""isCLI"":true,""workspacePath"":""C:\\Test""}
            ],""todos"":[]}";
            var items=(await hud.ReadAsync()).Sessions;
            fake.Reply=@"{""ok"":true}";
            items[1].Unread=items[2].Unread=true;
            int calls=fake.Calls;
            Check(items[0].HasClaudeJob && items[0].ResumeCommand=="claude attach beef0001","local worker metadata");
            Check(items[1].IsBackground && !items[1].HasClaudeJob && items[1].ResumeCommand=="codex resume "+Id,
                "waiting client is not a Claude job");
            Check(await hud.FocusAsync(items[1])=="" && requested=="codex focus" && link=="codex://threads/"+Id &&
                fake.Calls==calls,"fall back to exact desktop thread without acknowledging CLI focus");
            link=null;
            Check(!String.IsNullOrEmpty(await hud.FocusAsync(items[1],true)) && requested=="codex restore" &&
                link==null && fake.Calls==calls,"CLI restore preserves unread");
            items[1].IsCli=false;
            requested=null;
            Check(await hud.FocusAsync(items[1])=="" && requested==null && link=="codex://threads/"+Id,
                "desktop click bypasses terminal detection");
            Check(!String.IsNullOrEmpty(await hud.FocusAsync(items[1],true)) && requested=="codex restore" &&
                fake.Calls==calls+1,"desktop explicit restore preserves unread");
            Check(!items[2].IsBackground && items[2].ResumeCommand=="agy --conversation "+Id &&
                await hud.FocusAsync(items[2])=="" && requested=="antigravity focus" && fake.Calls==calls+2,
                "Antigravity CLI focus acknowledges the session");
            Check(!String.IsNullOrEmpty(await hud.FocusAsync(items[2],true)) && requested=="antigravity restore" &&
                fake.Calls==calls+2,"Antigravity restore preserves unread");
        }
    }

    static async Task CheckClaudeFocus()
    {
        var fake = new Fake();
        int requests = 0;
        string result = "unavailable";
        bool restore = false;
        using (var hud = new Hud(fake, _ => { throw new Exception("unexpected link"); }, null, (id,cwd,resume) => {
            Check(id==Id && cwd==@"C:\项目", "only session id and original working directory");
            requests++;
            restore=resume;
            return Task.FromResult(result);
        }))
        {
            fake.Reply=@"{""sessions"":[{""id"":""claude:00000000-0000-0000-0000-00000000000a"",
                ""status"":""DONE"",""unread"":true,""workspace"":""项目"",""workspacePath"":""C:\\项目""}],""todos"":[]}";
            var item=(await hud.ReadAsync()).Sessions[0];
            int previous=fake.Calls;
            Check(await hud.FocusAsync(item)=="unavailable" && !restore && requests==1 &&
                fake.Calls==previous,"failed focus leaves unread unchanged");
            result="";
            fake.Reply=@"{""ok"":true}";
            Check(await hud.FocusAsync(item)=="" && requests==2 && !restore &&
                fake.Last=="POST /api/session/focus" && (string)fake.Body["workspace"]=="" &&
                (string)fake.Body["id"]==item.Id,"successful focus only acknowledges this session");
            result=ClaudeTerminal.Open(Id, item.WorkspacePath, true, new List<ClaudeTerminal.Record>(), false,
                row=>{throw new Exception("unexpected window");}, (id,cwd)=>true,
                row=>{throw new Exception("unexpected attach");});
            Check(!String.IsNullOrEmpty(await hud.FocusAsync(item,true)) && restore && requests==3 &&
                fake.Calls==previous+1,"launching a new process preserves unread");
            result="";
            Check(await hud.FocusAsync(item,true)=="" && restore && requests==4 &&
                fake.Calls==previous+2,"explicit restore can focus an existing session and acknowledge it");
            var worker=new ClaudeTerminal.Record { sessionId=Id, entrypoint="cli", kind="bg", jobId="beef0001" };
            result=ClaudeTerminal.Open(Id,item.WorkspacePath,false,new List<ClaudeTerminal.Record>{worker},false,
                row=>{throw new Exception("unexpected window");}, (id,cwd)=>false, row=>true);
            Check(!String.IsNullOrEmpty(await hud.FocusAsync(item)) && requests==5 && fake.Calls==previous+2,
                "starting a background connection preserves unread");
            item.Id+=" & launch";
            Check(await hud.FocusAsync(item,true)!="" && requests==5,"never route invalid IDs");
        }
    }

    static async Task Run()
    {
        await CheckSessionTitles();
        await CheckClaudeFocus();
        await CheckClientRouting();
        CheckLinks(new InboxItem());
        CheckLinks(new Todo());
        await CheckTodoLinks();
        await CheckOriginal();
        var fake = new Fake();
        string launched = null;
        bool accepted = true;
        using (var hud = new Hud(fake, link => { launched = link; return accepted; }))
        {
            fake.Reply = @"{""sessions"":[
                {""id"":""codex:00000000-0000-0000-0000-00000000000a"",""status"":""DONE"",
                 ""conversationTitle"":"" 项目  监控 "",""requestPreview"":""检查结果"",""workspace"":""中文 项目"",
                 ""unread"":true,""updatedAt"":123.45,""statusSince"":122},
                {""id"":""b"",""status"":""BG_WAIT"",""task"":""# Files mentioned by the user: private.txt""},
                {""id"":""c"",""status"":""RUNNING"",""requestPreview"":"""",""task"":""private""},
                {""id"":""d"",""status"":""IDLE"",""conversationTitle"":""文档"",""task"":""文档""},
                {""id"":""internal"",""status"":""IDLE"",""conversationTitle"":""讨论"",""requestPreview"":""<send_user_message_question_reply> [part...""},
                {""id"":""e"",""status"":""RUNNING"",""task"":""旧版任务"",""isCLI"":true,""lastEvent"":""PermissionRequest""}
              ],""todos"":[{""id"":1,""title"":""复盘"",""priority"":""P0"",""due_time"":""18:00"",
                 ""due_state"":""soon"",""status"":""done"",""is_daily"":1}]}";
            var data = await hud.ReadAsync();
            Check(fake.Last == "GET /api/state" && data.Sessions.Count == 6, "state");
            var s = data.Sessions[0];
            Check(s.Source == "codex" && s.Title == "项目 监控" && s.Preview == "检查结果", "card");
            Check(s.Unread && s.UpdatedAt == 123.45 && s.StartedAt == 122, "timing");
            Check(data.Sessions[1].Title == "会话 b" && data.Sessions[2].Title == "会话 c", "hide attachments");
            Check(data.Sessions[3].Preview == "" && data.Sessions[5].Title == "旧版任务", "fallback");
            Check(data.Sessions[4].Preview == "" && data.Sessions[4].Title == "讨论", "client message");
            Check(data.Sessions[5].IsCli && data.Sessions[5].Status == "WAITING_FOR_APPROVAL", "waiting");
            var t = data.Todos[0];
            Check(t.Id == 1 && t.Title == "复盘" && t.Priority == "P0" && t.Done && t.Daily &&
                  t.Due == "18:00" && t.DueState == "soon", "task");
            Check(data.Inbox.Count == 0, "old HUD without inbox");

            fake.Reply = @"{""sessions"":[
              {""id"":""claude:00000000-0000-0000-0000-00000000000a"",""source"":""claude"",""status"":""RUNNING"",
               ""workspace"":""Example"",""isCLI"":true,""unread"":true},
              {""id"":""claude:00000000-0000-0000-0000-00000000000a&start"",""status"":""IDLE"",""workspace"":""Example""}
            ],""todos"":[{""id"":5,""due_time"":""09:00"",""inbox_due"":""2027-01-05 09:00""}],
            ""inbox"":[{""source"":""candidate_1"",""version"":""v1"",""title"":""核对验收记录"",""level"":""P0"",
                         ""due"":""2027-01-06 11:30"",""project"":""项目"",""note"":""核对版本"",""previous"":""旧记录"",
                         ""url"":""" + Chat + @"""},
                       {""source"":""candidate_2"",""version"":""v2"",""title"":""复盘""},
                       {""source"":""incomplete"",""title"":""缺少版本""},null]}";
            var incoming = await hud.ReadAsync();
            var cli = incoming.Sessions[0];
            var bad = incoming.Sessions[1];
            var calls = fake.Calls;
            Check(cli.IsCli && cli.Source == "claude" && cli.ResumeCommand == "claude --resume " + Id, "claude CLI");
            Check(bad.IsCli && bad.Source == "claude" && bad.ResumeCommand == "", "claude invalid id");
            Check(await hud.FocusAsync(cli) != "" && await hud.FocusAsync(bad) != "" &&
                  fake.Calls == calls && launched == null, "no CLI launch or implicit read");
            Check(incoming.Todos[0].Due == "2027-01-05 09:00" && incoming.Todos.Count == 1 &&
                  incoming.Inbox.Count == 2, "suggestions do not count as todos");
            var item = incoming.Inbox[0];
            Check(item.Url == Chat && incoming.Inbox[1].Url == "", "optional original URL");
            Check(item.Title == "核对验收记录" && item.Level == "P0" && item.Project == "项目" &&
                  item.Due == "2027-01-06 11:30" && item.Note == "核对版本" && item.Previous == "旧记录", "candidate");
            Check(incoming.Inbox[1].Level == "P1" && incoming.Inbox[1].Previous == "", "candidate defaults");
            fake.Reply = @"{""ok"":true}";
            await hud.ReviewAsync(item,true);
            Check(fake.Last == "POST /api/inbox/accept" && fake.Body.Count == 2 &&
                  (string)fake.Body["source"] == "candidate_1" && (string)fake.Body["version"] == "v1", "accept");
            await hud.ReviewAsync(incoming.Inbox[1],false);
            Check(fake.Last == "POST /api/inbox/ignore" && fake.Body.Count == 2 &&
                  (string)fake.Body["source"] == "candidate_2" && (string)fake.Body["version"] == "v2", "ignore");
            fake.Code = HttpStatusCode.Conflict;
            try { await hud.ReviewAsync(item,true); throw new Exception("stale suggestion accepted"); }
            catch (InboxConflictException) { }
            fake.Code = HttpStatusCode.OK;

            fake.Reply = @"{""ok"":true}";
            await hud.AddAsync(" 计划 \"A\" 🎯 18:00 ", "P2", true);
            Check(fake.Last == "POST /api/todo/add" && (string)fake.Body["title"] == "计划 \"A\" 🎯 18:00"
                && (string)fake.Body["prio"] == "P2" && (bool)fake.Body["is_daily"], "add");
            await hud.ToggleAsync(11);
            Check(fake.Last == "POST /api/todo/toggle" && (int)fake.Body["id"] == 11, "toggle");
            await hud.DeleteAsync(12);
            Check(fake.Last == "POST /api/todo/delete" && (int)fake.Body["id"] == 12, "delete");
            await hud.PomoAsync(13);
            Check(fake.Last == "POST /api/todo/pomo" && (int)fake.Body["id"] == 13, "pomo");

            Check(await hud.FocusAsync(s) == "" && launched == "codex://threads/" + Id, "launch");
            Check(fake.Last == "POST /api/session/focus" && (string)fake.Body["id"] == s.Id
                && (string)fake.Body["workspace"] == "", "acknowledge only");
            accepted = false;
            await hud.FocusAsync(s);
            Check((string)fake.Body["workspace"] == "中文 项目", "fallback");
            int count = fake.Calls;
            launched = null;
            s.IsCli = true;
            Check(await hud.FocusAsync(s) != "" && s.ResumeCommand == "codex resume " + Id, "terminal");
            s.IsCli = false;
            s.Workspace = "";
            s.Id += "&start";
            Check(await hud.FocusAsync(s) != "" && s.ResumeCommand == "", "reject malformed IDs");
            Check(launched == null && fake.Calls == count, "preserve unread");
            await hud.MarkReadAsync("codex:example");
            Check(fake.Last == "POST /api/session/focus" && (string)fake.Body["id"] == "codex:example"
                && (string)fake.Body["workspace"] == "" && launched == null, "explicit acknowledge");
            fake.Reply = @"{""ok"":false}";
            try { await hud.ToggleAsync(1); throw new Exception("failed mutation ignored"); }
            catch (InvalidDataException) { }
            fake.Code = HttpStatusCode.Forbidden;
            try { await hud.ReadAsync(); throw new Exception("invalid status ignored"); }
            catch (HttpRequestException) { }
        }
    }

    static void Main()
    {
        Run().GetAwaiter().GetResult();
        Console.WriteLine("HUD checks passed.");
    }
}
