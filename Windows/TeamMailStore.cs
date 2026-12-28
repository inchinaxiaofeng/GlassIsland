using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace ClawdIsland
{
    internal sealed class TeamMailboxInfo
    {
        public string Alias { get; set; }
        public string StoreId { get; set; }
        public string Identity { get; set; }
        public bool Observe { get; set; }
        public string State { get; set; }
        public int UnreadCount { get; set; }
        public MailSnapshot Snapshot { get; set; }
    }

    // Separate from the internal mailbox reader. The native Agent Mail client
    // owns authentication, verified snapshots and the shared sync lock.
    internal sealed class TeamMailStore
    {
        readonly string settings, original, interpreter;
        readonly Dictionary<string,object> config;
        const int MaxResponse=16*1024*1024;

        internal string PrimaryAlias { get { return StringValue(config,"alias"); } }
        internal string PrimaryStoreId { get { return StringValue(config,"store_id"); } }
        internal string PrimaryIdentity { get { return StringValue(config,"me"); } }
        internal bool PrimaryObserve { get { return BoolValue(config,"observe"); } }

        static string StringValue(Dictionary<string,object> map,string key)
        {
            object val;
            return map!=null && map.TryGetValue(key,out val) && val is string ? (string)val : "";
        }

        static bool BoolValue(Dictionary<string,object> map,string key)
        {
            object val;
            return map!=null && map.TryGetValue(key,out val) && val is bool && (bool)val;
        }

        static void CheckFile(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' ||
                path.Substring(2).Contains(':') || Path.GetFullPath(path)!=path ||
                new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new InvalidDataException();
            var file=new FileInfo(path);
            if (!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
            for (var dir=file.Directory; dir!=null; dir=dir.Parent)
                if ((dir.Attributes&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
        }

        static string SettingsText(string path)
        {
            CheckFile(path);
            if (new FileInfo(path).Length>16384) throw new InvalidDataException();
            return File.ReadAllText(path);
        }

        internal TeamMailStore(string path)
        {
            settings=path;
            original=SettingsText(path);
            config=new JavaScriptSerializer { RecursionLimit=5 }.Deserialize<Dictionary<string,object>>(original);
            interpreter=(string)config["python"];
            if (!String.Equals(Path.GetFileName(interpreter),"python.exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            CheckBinding();
        }

        void CheckBinding()
        {
            if (SettingsText(settings)!=original) throw new InvalidDataException();
            CheckFile(interpreter);
            CheckFile(Path.Combine((string)config["client"],"agent_mail","__init__.py"));
        }

        sealed class Result
        {
            public string state { get; set; }
            public string alias { get; set; }
            public string store_id { get; set; }
            public string identity { get; set; }
            public bool observe { get; set; }
            public int unread_count { get; set; }
            public List<MailboxEntry> mailboxes { get; set; }
            public List<Letter> messages { get; set; }
        }

        sealed class MailboxEntry
        {
            public string alias { get; set; }
            public string store_id { get; set; }
            public string identity { get; set; }
            public bool observe { get; set; }
            public string state { get; set; }
            public int unread_count { get; set; }
            public List<Letter> messages { get; set; }
        }

        sealed class Letter
        {
            public string Id { get; set; }
            public string ThreadId { get; set; }
            public string From { get; set; }
            public string To { get; set; }
            public string Cc { get; set; }
            public string ReplyTo { get; set; }
            public string Subject { get; set; }
            public string CreatedAt { get; set; }
            public string Kind { get; set; }
            public string Body { get; set; }
            public string StoreId { get; set; }
            public string Alias { get; set; }
            public string Identity { get; set; }
            public bool Incoming { get; set; }
            public bool Unread { get; set; }
        }

        static MailSnapshot BuildSnapshot(List<Letter> rows,string defaultStoreId,string defaultAlias,string defaultIdentity)
        {
            var snapshot=new MailSnapshot();
            if (rows==null) return snapshot;
            foreach (var row in rows)
            {
                string sid=String.IsNullOrEmpty(row.StoreId) ? defaultStoreId : row.StoreId;
                var item=new MailItem {
                    Id=row.Id, ThreadId=row.ThreadId, Subject=row.Subject,
                    From=row.From, To=row.To, Cc=row.Cc, ReplyTo=row.ReplyTo,
                    CreatedAt=row.CreatedAt, Kind=row.Kind,
                    Incoming=row.Incoming, Body=row.Body,
                    StoreId=sid,
                    Alias=String.IsNullOrEmpty(row.Alias) ? defaultAlias : row.Alias,
                    Identity=String.IsNullOrEmpty(row.Identity) ? defaultIdentity : row.Identity
                };
                snapshot.Messages.Add(item);
                if (row.Incoming && row.Unread) snapshot.Unread.Add(row.Id);
            }
            return snapshot;
        }

        MailSnapshot Run(string operation,string selected,string targetStoreId,bool allMailboxes,out string state,out List<TeamMailboxInfo> mailboxes)
        {
            CheckBinding();
            var json=new JavaScriptSerializer { RecursionLimit=8, MaxJsonLength=MaxResponse };
            var request=json.Serialize(new { config, operation, selected, target_store_id=targetStoreId ?? "", all_mailboxes=allMailboxes });
            var encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(request));
            string source;
            using (var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("TeamMail.py")))
                source=reader.ReadToEnd();
            var input=Encoding.UTF8.GetBytes(source+"\nrespond('"+encoded+"')\n");
            // No dynamic command line, shell, script file, logs or response on disk.
            var start=new ProcessStartInfo(interpreter,"-I -B -S -X utf8 -") {
                WorkingDirectory=Path.GetDirectoryName(interpreter),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            Result result;
            using (var worker=Process.Start(start))
            {
                var output=worker.StandardOutput.ReadToEndAsync();
                var errors=worker.StandardError.ReadToEndAsync();
                try
                {
                    worker.StandardInput.BaseStream.Write(input,0,input.Length);
                    worker.StandardInput.Close();
                    if (!worker.WaitForExit(operation=="pull"?110000:15000)) throw new TimeoutException();
                    if (worker.ExitCode!=0 || !output.Wait(2500) || !errors.Wait(2500))
                        throw new InvalidDataException();
                    result=json.Deserialize<Result>(output.Result);
                }
                finally { if (!worker.HasExited) worker.Kill(); }
            }
            CheckBinding();
            if (result==null || (result.messages==null && result.mailboxes==null)) throw new InvalidDataException();
            mailboxes=new List<TeamMailboxInfo>();
            if (result.mailboxes!=null && result.mailboxes.Count>0)
            {
                foreach (var entry in result.mailboxes)
                {
                    if (entry==null) continue;
                    string sid=String.IsNullOrEmpty(entry.store_id) ? PrimaryStoreId : entry.store_id;
                    string al=String.IsNullOrEmpty(entry.alias) ? PrimaryAlias : entry.alias;
                    string id=String.IsNullOrEmpty(entry.identity) ? PrimaryIdentity : entry.identity;
                    var snap=BuildSnapshot(entry.messages,sid,al,id);
                    mailboxes.Add(new TeamMailboxInfo {
                        Alias=al, StoreId=sid, Identity=id, Observe=entry.observe,
                        State=entry.state ?? result.state, UnreadCount=snap.Unread.Count, Snapshot=snap
                    });
                }
            }
            else
            {
                string sid=String.IsNullOrEmpty(result.store_id) ? PrimaryStoreId : result.store_id;
                string al=String.IsNullOrEmpty(result.alias) ? PrimaryAlias : result.alias;
                string id=String.IsNullOrEmpty(result.identity) ? PrimaryIdentity : result.identity;
                var snap=BuildSnapshot(result.messages,sid,al,id);
                mailboxes.Add(new TeamMailboxInfo {
                    Alias=al, StoreId=sid, Identity=id, Observe=result.observe || PrimaryObserve,
                    State=result.state, UnreadCount=snap.Unread.Count, Snapshot=snap
                });
            }
            state=result.state;
            return mailboxes.Count>0 ? mailboxes[0].Snapshot : new MailSnapshot();
        }

        internal MailSnapshot Read(bool pull,out string state)
        {
            List<TeamMailboxInfo> boxes;
            return Run(pull?"pull":"list","", "", true, out state, out boxes);
        }

        internal MailSnapshot ReadAll(bool pull,out string state,out List<TeamMailboxInfo> mailboxes)
        {
            return Run(pull?"pull":"list","", "", true, out state, out mailboxes);
        }

        internal List<MailItem> Thread(MailItem item)
        {
            if (item==null || String.IsNullOrEmpty(item.StoreId)) throw new InvalidDataException();
            string state;
            List<TeamMailboxInfo> boxes;
            var rows=Run("thread",item.Id,item.StoreId,true,out state,out boxes).Messages;
            if (rows.Any(m=>m.ThreadId!=item.ThreadId) || !rows.Any(m=>m.Id==item.Id))
                throw new InvalidDataException();
            return rows;
        }
    }
}
