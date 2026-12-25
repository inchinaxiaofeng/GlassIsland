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
    // Separate from the internal mailbox reader. The native Agent Mail client
    // owns authentication, verified snapshots and the shared sync lock.
    internal sealed class TeamMailStore
    {
        readonly string settings, original, interpreter;
        readonly Dictionary<string,object> config;
        const int MaxResponse=16*1024*1024;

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
            public List<Letter> messages { get; set; }
        }

        sealed class Letter
        {
            public string Id { get; set; }
            public string ThreadId { get; set; }
            public string From { get; set; }
            public string To { get; set; }
            public string Subject { get; set; }
            public string CreatedAt { get; set; }
            public string Kind { get; set; }
            public string Body { get; set; }
            public bool Incoming { get; set; }
            public bool Unread { get; set; }
        }

        MailSnapshot Run(string operation,string selected,out string state)
        {
            CheckBinding();
            var json=new JavaScriptSerializer { RecursionLimit=8, MaxJsonLength=MaxResponse };
            var request=json.Serialize(new { config,operation,selected });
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
            if (result==null || result.messages==null) throw new InvalidDataException();
            var snapshot=new MailSnapshot();
            foreach (var row in result.messages)
            {
                var item=new MailItem { Id=row.Id,ThreadId=row.ThreadId,Subject=row.Subject,
                    From=row.From,To=row.To,CreatedAt=row.CreatedAt,Kind=row.Kind,
                    Incoming=row.Incoming,Body=row.Body,StoreId=(string)config["store_id"] };
                snapshot.Messages.Add(item);
                if (row.Incoming && row.Unread) snapshot.Unread.Add(row.Id);
            }
            state=result.state;
            return snapshot;
        }

        internal MailSnapshot Read(bool pull,out string state)
        {
            return Run(pull?"pull":"list","",out state);
        }

        internal List<MailItem> Thread(MailItem item)
        {
            if (item.StoreId!=(string)config["store_id"]) throw new InvalidDataException();
            string state;
            var rows=Run("thread",item.Id,out state).Messages;
            if (rows.Any(m=>m.ThreadId!=item.ThreadId) || !rows.Any(m=>m.Id==item.Id))
                throw new InvalidDataException();
            return rows;
        }
    }
}
