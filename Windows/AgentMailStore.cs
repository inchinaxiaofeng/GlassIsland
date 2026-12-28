using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ClawdIsland
{
    internal sealed class MailSnapshot
    {
        public List<MailItem> Messages=new List<MailItem>();
        public HashSet<string> Unread=new HashSet<string>();
    }

    internal sealed class MailItem
    {
        public string Id, ThreadId, Subject, From, To, Cc, ReplyTo, Body, CreatedAt, Kind;
        public string Alias, Identity;
        public bool Incoming;
        internal string StoreId;
    }

    // A single background reader for an explicitly selected local store.
    // No cursors, acknowledgements or mail are written by the island.
    internal sealed class AgentMailStore
    {
        readonly DirectoryInfo home;
        readonly Stack<DirectoryInfo> parents=new Stack<DirectoryInfo>();
        readonly JavaScriptSerializer json=new JavaScriptSerializer { RecursionLimit=8, MaxJsonLength=4*1024*1024 };
        Dictionary<string,Header> cache=new Dictionary<string,Header>();
        string storeId;
        internal string StoreId { get { return storeId; } }

        static DirectoryInfo LocalDirectory(string root)
        {
            if (String.IsNullOrWhiteSpace(root) || !Regex.IsMatch(root,@"^[a-zA-Z]:[\\/]") ||
                root.Substring(2).Contains(':') || root.Split('\\','/').Any(s=>s.EndsWith(".") || s.EndsWith(" ")))
                throw new ArgumentException("Select an absolute local Agent Mail directory.");
            return new DirectoryInfo(root);
        }

        internal AgentMailStore(string root)
        {
            home=LocalDirectory(root);
            for (var dir=home;dir!=null;dir=dir.Parent) parents.Push(dir);
        }

        internal bool MatchesHome(string path)
        {
            return String.Equals(home.FullName.TrimEnd('\\'),LocalDirectory(path).FullName.TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        static bool Plain(FileSystemInfo entry)
        {
            return (entry.Attributes & FileAttributes.ReparsePoint)==0;
        }

        static IEnumerable<FileInfo> Files(DirectoryInfo dir,string pattern)
        {
            if (!dir.Exists) yield break;
            if (!Plain(dir)) throw new InvalidDataException();
            foreach (var file in dir.EnumerateFiles(pattern, SearchOption.TopDirectoryOnly))
                if (Plain(file)) yield return file;
        }

        static StreamReader Open(FileInfo file)
        {
            // Check fresh attributes even for a header cached by a prior poll.
            file=new FileInfo(file.FullName);
            if (!file.Exists || !Plain(file)) throw new InvalidDataException();
            return new StreamReader(new FileStream(file.FullName,FileMode.Open,FileAccess.Read,
                FileShare.Read | FileShare.Delete),Encoding.UTF8);
        }

        Dictionary<string,object> Json(FileInfo file)
        {
            using (var reader=Open(file))
            {
                if (reader.BaseStream.Length>json.MaxJsonLength) throw new InvalidDataException();
                var data=json.Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
                if (data==null) throw new InvalidDataException();
                return data;
            }
        }

        void Validate()
        {
            if (new DriveInfo(home.Root.Name).DriveType!=DriveType.Fixed) throw new InvalidDataException();
            // Check from the drive down, before enumerating any descendants.
            foreach (var dir in parents)
            {
                dir.Refresh();
                if (!dir.Exists || !Plain(dir)) throw new InvalidDataException();
            }
            var meta=Json(new FileInfo(Path.Combine(home.FullName,".agent_mail.json")));
            object external, id;
            if ((meta.TryGetValue("external",out external) && !Object.Equals(external,false)) ||
                !meta.TryGetValue("store_id",out id) || String.IsNullOrWhiteSpace(id as string))
                throw new InvalidDataException();
            if (storeId!=null && storeId!=(string)id) throw new InvalidDataException();
            storeId=(string)id;
        }

        static void Merge(HashSet<string> set,Dictionary<string,object> state,string name)
        {
            object values;
            if (!state.TryGetValue(name,out values)) return;
            var items=values as System.Collections.IEnumerable;
            if (items==null || values is string) throw new InvalidDataException();
            set.UnionWith(items.Cast<object>().OfType<string>());
        }

        void Cursors(HashSet<string> seen,HashSet<string> archived)
        {
            var dir=new DirectoryInfo(Path.Combine(home.FullName,"cursors"));
            foreach (var file in Files(dir,"human__*.json"))
            {
                var state=Json(file);
                object agent;
                if (state.TryGetValue("agent_id",out agent) &&
                    !String.Equals(agent as string,"human",StringComparison.OrdinalIgnoreCase)) continue;
                Merge(seen,state,"read_ids");
                Merge(seen,state,"acked_ids");
                Merge(archived,state,"archived_ids");
            }
        }

        // Agent Mail writes a restricted Markdown front matter format. Parse
        // only scalar metadata and address lists. Never interpret body markup.
        sealed class Header : Dictionary<string,List<string>>
        {
            public FileInfo File;
            public string Field(string key)
            {
                return ContainsKey(key) && this[key].Count!=0 ? this[key][0] : "";
            }
            public IEnumerable<string> List(string key)
            {
                return ContainsKey(key) ? this[key] : Enumerable.Empty<string>();
            }
        }

        string Scalar(string raw)
        {
            string value=raw.Trim();
            if (value.Length>1 && value[0]=='"' && value.EndsWith("\""))
                return json.Deserialize<string>(value) ?? "";
            if (value.Length>1 && value[0]=='\'' && value.EndsWith("'"))
                return value.Substring(1,value.Length-2).Replace("''","'");
            return value=="null" || value=="~" ? "" : value;
        }

        Header Parse(FileInfo file,StreamReader reader)
        {
            // Bound even a single malformed line, and stop before processing any body.
            var result=new Header { File=file };
            List<string> items=null;
            var line=new StringBuilder();
            bool start=true;
            for (int i=0;i<65536;i++)
            {
                int c=reader.Read();
                if (c>=0 && c!='\n') { line.Append((char)c); continue; }
                string text=line.ToString().Trim();
                line.Clear();
                if (start)
                {
                    if (text!="---") return null;
                    start=false;
                    continue;
                }
                if (text=="---") return result;
                if (c<0) break;
                if (text.Length==0 || text[0]=='#') continue;
                if (items!=null && text.StartsWith("- ")) { items.Add(Scalar(text.Substring(2))); continue; }
                items=null;
                int split=text.IndexOf(':');
                if (split<1) continue;
                var key=text.Substring(0,split).Trim();
                switch (key)
                {
                    case "id": case "from": case "from_agent": case "to": case "cc": case "subject":
                    case "created_at": case "thread_id": case "type": case "plan_id":
                    case "participants": case "created_by": case "add_participants": break;
                    default: continue;
                }
                var raw=text.Substring(split+1).Trim();
                var list=result[key]=new List<string>();
                if (raw.Length==0) items=list;
                else if (raw.StartsWith("[") && raw.EndsWith("]"))
                    list.AddRange(raw.Substring(1,raw.Length-2).Split(',').Select(Scalar).Where(x=>x.Length>0));
                else list.Add(Scalar(raw));
            }
            return null;
        }

        Header ReadHeader(FileInfo file)
        {
            try { using (var reader=Open(file)) return Parse(file,reader); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        HashSet<string> Plans()
        {
            var plans=new HashSet<string>();
            var dir=new DirectoryInfo(Path.Combine(home.FullName,"plans"));
            if (!dir.Exists || !Plain(dir)) return plans;
            foreach (var folder in dir.EnumerateDirectories().Where(Plain))
            {
                var plan=new FileInfo(Path.Combine(folder.FullName,"plan.md"));
                if (!plan.Exists || !Plain(plan)) continue;
                var data=ReadHeader(plan);
                if (data==null) continue;
                var updates=new DirectoryInfo(Path.Combine(folder.FullName,"updates"));
                if (data.Field("created_by")=="human" || data.List("participants").Contains("human") ||
                    Files(updates,"*.md").Select(ReadHeader).Any(h=>h!=null && h.List("add_participants").Contains("human")))
                    plans.Add(data.Field("id").Length>0 ? data.Field("id") : folder.Name);
            }
            return plans;
        }

        static bool IsHuman(string target) { return target.Split('#')[0].Trim()=="human"; }

        static bool Incoming(Header h,string sender,Lazy<HashSet<string>> plans)
        {
            if (sender=="human") return h.List("to").Any(IsHuman);
            return h.List("to").Concat(h.List("cc")).Any(r=>IsHuman(r) || r=="*" || r=="all" ||
                (r=="@plan" && plans.Value.Contains(h.Field("plan_id"))) ||
                (r.StartsWith("@plan:",StringComparison.Ordinal) && plans.Value.Contains(r.Substring(6))));
        }

        public MailSnapshot Read()
        {
            Validate();
            var dir=new DirectoryInfo(Path.Combine(home.FullName,"messages"));
            if (!dir.Exists || !Plain(dir)) throw new InvalidDataException();
            var seen=new HashSet<string>();
            var archived=new HashSet<string>();
            Cursors(seen,archived);
            var plans=new Lazy<HashSet<string>>(Plans);
            var result=new MailSnapshot();
            var next=new Dictionary<string,Header>();
            var ids=new HashSet<string>();
            foreach (var file in Files(dir,"*.md"))
            {
                Header h;
                if (!cache.TryGetValue(file.Name,out h) || h.File.Length!=file.Length ||
                    h.File.LastWriteTimeUtc!=file.LastWriteTimeUtc) h=ReadHeader(file);
                if (h==null) continue;
                var id=h.Field("id");
                string sender=h.Field("from");
                if (sender.Length==0) sender=h.Field("from_agent");
                if (id.Length==0 || sender.Length==0 || archived.Contains(id) || !ids.Add(id)) continue;
                next[file.Name]=h;
                bool incoming=Incoming(h,sender,plans);
                if (incoming && !seen.Contains(id)) result.Unread.Add(id);
                string thread=h.Field("thread_id");
                result.Messages.Add(new MailItem {
                    Id=id, StoreId=storeId, ThreadId=thread.Length==0?id:thread,
                    Incoming=incoming, Subject=h.Field("subject"), From=sender,
                    To=String.Join(", ",h.List("to")), CreatedAt=h.Field("created_at"), Kind=h.Field("type")
                });
            }
            // Agent Mail's ULID filenames sort chronologically.
            result.Messages.Sort((a,b)=>String.CompareOrdinal(b.Id,a.Id));
            cache=next;
            return result;
        }

        public List<MailItem> Thread(MailItem selected)
        {
            if (selected==null || storeId==null || selected.StoreId!=storeId) throw new InvalidDataException();
            var rows=Read().Messages.Where(x=>x.ThreadId==selected.ThreadId).Reverse().ToList();
            int index=rows.FindIndex(x=>x.Id==selected.Id);
            if (index<0) throw new InvalidDataException();
            rows=rows.Skip(Math.Max(0,Math.Min(index,rows.Count-100))).Take(100).ToList();
            var headers=cache.Values.ToDictionary(x=>x.Field("id"));
            foreach (var row in rows)
            {
                var saved=headers[row.Id];
                using (var reader=Open(saved.File))
                {
                    var h=Parse(saved.File,reader);
                    if (h==null || h.Field("id")!=row.Id ||
                        h.Field("from")!=saved.Field("from") || h.Field("subject")!=row.Subject ||
                        (h.Field("thread_id").Length==0?row.Id:h.Field("thread_id"))!=row.ThreadId)
                        throw new InvalidDataException();
                    var chars=new char[16385];
                    int n=reader.ReadBlock(chars,0,chars.Length);
                    var count=Math.Min(16384,n);
                    if (count>0 && Char.IsHighSurrogate(chars[count-1])) count--;
                    string body=new string(chars,0,count).Replace("\r\n","\n");
                    if (body.StartsWith("\n",StringComparison.Ordinal)) body=body.Substring(1);
                    row.Body=body.TrimEnd('\r','\n')+(n==chars.Length?"…":"");
                }
            }
            Validate();
            return rows;
        }
    }
}
