using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ClawdIsland
{
    internal sealed class MailDraft
    {
        public string StoreId { get; set; }
        public string Identity { get; set; }
        public string ThreadKey { get; set; }
        public string ReplyTo { get; set; }
        public string To { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public string Kind { get; set; }
        public bool ExpectsReply { get; set; }

        public bool IsEmpty()
        {
            return String.IsNullOrWhiteSpace(To) &&
                   String.IsNullOrWhiteSpace(Subject) &&
                   String.IsNullOrWhiteSpace(Body);
        }

        public MailDraft Clone()
        {
            return new MailDraft {
                StoreId = StoreId,
                Identity = Identity,
                ThreadKey = ThreadKey,
                ReplyTo = ReplyTo,
                To = To,
                Subject = Subject,
                Body = Body,
                Kind = Kind,
                ExpectsReply = ExpectsReply
            };
        }
    }

    // Isolated per-(store_id, identity, thread_key) draft persistence.
    // Atomic save, rejects symlinks and oversize files (>256KB), ignores corrupt JSON safely.
    internal sealed class MailDraftStore
    {
        internal const int MaxDraftBytes = 256 * 1024;
        readonly string filePath;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { RecursionLimit = 8, MaxJsonLength = MaxDraftBytes };
        readonly Dictionary<string, MailDraft> drafts = new Dictionary<string, MailDraft>(StringComparer.Ordinal);

        internal MailDraftStore(string path)
        {
            filePath = path;
            Load();
        }

        internal static string DefaultPath(string profile)
        {
            return Path.Combine(profile, ".config", "clawd-studio", "island-drafts.json");
        }

        internal static string MakeKey(string storeId, string identity, string threadKey)
        {
            string s = String.IsNullOrWhiteSpace(storeId) ? "local" : storeId.Trim();
            string id = String.IsNullOrWhiteSpace(identity) ? "human" : identity.Trim();
            string tk = String.IsNullOrWhiteSpace(threadKey) ? "new" : threadKey.Trim();
            return s + "\x1f" + id + "\x1f" + tk;
        }

        static bool IsReparsePoint(FileSystemInfo info)
        {
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }

        static bool IsSafeTarget(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            try
            {
                var file = new FileInfo(path);
                if (IsReparsePoint(file)) return false;
                for (var dir = file.Directory; dir != null; dir = dir.Parent)
                {
                    if (IsReparsePoint(dir)) return false;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        sealed class DiskEnvelope
        {
            public int version { get; set; }
            public List<MailDraft> drafts { get; set; }
        }

        void Load()
        {
            drafts.Clear();
            if (!IsSafeTarget(filePath)) return;
            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists || info.Length == 0 || info.Length > MaxDraftBytes) return;
                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                var env = json.Deserialize<DiskEnvelope>(raw);
                if (env == null || env.drafts == null) return;
                foreach (var d in env.drafts)
                {
                    if (d == null || d.IsEmpty()) continue;
                    string key = MakeKey(d.StoreId, d.Identity, d.ThreadKey);
                    drafts[key] = d.Clone();
                }
            }
            catch (Exception)
            {
                // Ignore corrupt or unreadable drafts safely without crashing the island.
                drafts.Clear();
            }
        }

        void Save()
        {
            if (!IsSafeTarget(filePath)) return;
            string tempPath = null;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (String.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                if (!IsSafeTarget(filePath)) return;
                var env = new DiskEnvelope {
                    version = 1,
                    drafts = drafts.Values.Where(d => d != null && !d.IsEmpty()).Select(d => d.Clone()).ToList()
                };
                string payload = json.Serialize(env);
                byte[] bytes = new UTF8Encoding(false).GetBytes(payload);
                if (bytes.Length > MaxDraftBytes) return;
                tempPath = Path.Combine(dir, "island-drafts." + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllBytes(tempPath, bytes);
                if (File.Exists(filePath))
                {
                    if (IsReparsePoint(new FileInfo(filePath))) return;
                    File.Replace(tempPath, filePath, null);
                }
                else
                {
                    File.Move(tempPath, filePath);
                }
                tempPath = null;
            }
            catch (Exception) { /* Best-effort atomic persistence. */ }
            finally
            {
                if (tempPath != null)
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                    catch (Exception) { }
                }
            }
        }

        internal MailDraft Get(string storeId, string identity, string threadKey)
        {
            MailDraft found;
            if (drafts.TryGetValue(MakeKey(storeId, identity, threadKey), out found))
                return found.Clone();
            return null;
        }

        internal void Set(MailDraft draft)
        {
            if (draft == null) return;
            string key = MakeKey(draft.StoreId, draft.Identity, draft.ThreadKey);
            if (draft.IsEmpty())
            {
                if (drafts.Remove(key)) Save();
                return;
            }
            drafts[key] = draft.Clone();
            Save();
        }

        internal void Remove(string storeId, string identity, string threadKey)
        {
            if (drafts.Remove(MakeKey(storeId, identity, threadKey)))
                Save();
        }

        internal bool HasDraftFor(string storeId, string identity, string threadKey)
        {
            MailDraft found;
            return drafts.TryGetValue(MakeKey(storeId, identity, threadKey), out found) && !found.IsEmpty();
        }

        internal bool HasUnsavedDrafts
        {
            get { return drafts.Values.Any(d => d != null && !d.IsEmpty()); }
        }

        internal int Count
        {
            get { return drafts.Values.Count(d => d != null && !d.IsEmpty()); }
        }
    }
}
