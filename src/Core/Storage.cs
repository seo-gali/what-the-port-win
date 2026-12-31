using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;

namespace WhatThePort {
    [DataContract] public sealed class Settings {
        [DataMember] public int ScanSeconds = 3;
        [DataMember] public double MemoryGB = 2;
        [DataMember] public int GrowthMB = 500;
        [DataMember] public int CpuPercent = 80;
        [DataMember] public double IdleHours = 4;
        [DataMember] public string Cleanup = "Off";
        [DataMember] public string Terminal = "PowerShell";
        [DataMember] public bool Notifications = true;
        [DataMember] public bool AllListeners = false;
        [DataMember] public string Language = "ko";
        [DataMember] public int? PanelLeft;
        [DataMember] public int? PanelBottom;
        [DataMember(EmitDefaultValue=false)] public int? PanelSize;
        [DataMember] public double? PanelWidth;
        [DataMember] public double? PanelHeight;
        [DataMember] public int? FontScale;
        [DataMember] public int? PanelOpacity;
        public void Validate() {
            if (String.IsNullOrEmpty(Language)) Language = "ko";
            if (Language != "ko" && Language != "en") throw new ArgumentException("Invalid language.");
            if (ScanSeconds < 1 || ScanSeconds > 30 || Double.IsNaN(MemoryGB) || MemoryGB < .1 || MemoryGB > 1024 || GrowthMB < 0 || GrowthMB > 1048576 || CpuPercent < 1 || CpuPercent > 100 || Double.IsNaN(IdleHours) || IdleHours < .05 || IdleHours > 720) throw new ArgumentException("Check the sampling, alert and idle thresholds.");
            if (!new [] {"Off", "Ask", "Automatic"}.Contains(Cleanup)) throw new ArgumentException("Invalid cleanup mode.");
            if (!new [] {"PowerShell", "Windows Terminal"}.Contains(Terminal)) throw new ArgumentException("Invalid terminal.");
            if (PanelLeft.HasValue != PanelBottom.HasValue || (PanelLeft.HasValue && (Math.Abs((long)PanelLeft.Value)>1000000 || Math.Abs((long)PanelBottom.Value)>1000000))) throw new ArgumentException("Invalid saved panel position.");
            if (PanelSize.HasValue && (PanelSize<0 || PanelSize>3)) throw new ArgumentException("Invalid panel size.");
            if (PanelWidth.HasValue != PanelHeight.HasValue || (PanelWidth.HasValue && (Double.IsNaN(PanelWidth.Value) || Double.IsNaN(PanelHeight.Value) || PanelWidth<344 || PanelWidth>10000 || PanelHeight<460 || PanelHeight>10000))) throw new ArgumentException("Invalid panel dimensions.");
            if (FontScale.HasValue && (FontScale<80 || FontScale>125)) throw new ArgumentException("Invalid font percentage.");
            if (PanelOpacity.HasValue && (PanelOpacity<40 || PanelOpacity>100)) throw new ArgumentException("Invalid background opacity.");
            if (PanelSize.HasValue) {
                if (!PanelWidth.HasValue) { PanelWidth=new double[]{344,440,500,560}[PanelSize.Value];PanelHeight=new double[]{460,594,660,720}[PanelSize.Value]; }
                PanelSize=null;
            }
        }
        public Settings Copy() { return (Settings)MemberwiseClone(); }
    }
    [DataContract] public sealed class ProjectLink {
        [DataMember] public string Folder;
        [DataMember] public int Port;
        [DataMember] public string Agent;
        [DataMember] public string Session;
        [DataMember] public string Preview;
        public void Validate() {
            ValidateLocalProject();
            if (!String.IsNullOrEmpty(Preview)) RequireSafePreview();
        }
        internal void ValidateLocalProject() {
            ValidateFields();
            if (!ProjectMetadata.IsLocalPath(Folder) || !Directory.Exists(Folder)) throw new ArgumentException("Choose an existing local project folder without links.");
        }
        internal bool IsValidStored() { try { ValidateFields(); return true; } catch { return false; } }
        void ValidateFields() {
            if (Port < 1 || Port > 65535) throw new ArgumentException("Port must be between 1 and 65535.");
            if (String.IsNullOrWhiteSpace(Folder) || !Path.IsPathRooted(Folder) || Path.GetPathRoot(Folder).Length < 3) throw new ArgumentException("Choose an existing absolute project folder.");
            Path.GetFullPath(Folder);
            if (!String.IsNullOrEmpty(Agent) && Agent != "Codex" && Agent != "Claude Code") throw new ArgumentException("Choose Codex or Claude Code.");
            if (!String.IsNullOrEmpty(Session) && (String.IsNullOrEmpty(Agent) || !Regex.IsMatch(Session, @"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,127}\z"))) throw new ArgumentException("Session ID must contain only letters, digits, dashes and underscores.");
            // Legacy links remain readable for repair and local session use.
            if (!String.IsNullOrEmpty(Preview) && PreviewAddress(Preview)==null) throw new ArgumentException(PreviewError);
        }
        public static bool SameFolder(string left,string right) {
            return !String.IsNullOrEmpty(left) && !String.IsNullOrEmpty(right) &&
                String.Equals(left.TrimEnd('\\','/'), right.TrimEnd('\\','/'), StringComparison.OrdinalIgnoreCase);
        }
        const string PreviewError="Use an HTTPS preview URL on vercel.app (no credentials or custom ports).";
        internal void RequireSafePreview() {
            if (!ValidPreview(Preview)) throw new ArgumentException(PreviewError);
        }
        static Uri PreviewAddress(string value) {
            Uri u;
            return Uri.TryCreate(value, UriKind.Absolute, out u) && u.Scheme == "https" && String.IsNullOrEmpty(u.UserInfo) && u.IsDefaultPort && u.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase) && u.Host.Length > ".vercel.app".Length ? u : null;
        }
        public static bool ValidPreview(string value) {
            var uri=PreviewAddress(value);
            return uri!=null && !HasCredential(uri.Query) && !HasCredential(uri.Fragment);
        }
        static bool HasCredential(string component) {
            foreach(var field in component.Split('?','#','&')) {
                int separator=field.IndexOf('=');
                if(separator<=0)continue;
                var name=Uri.UnescapeDataString(field.Substring(0,separator));
                switch(name.ToLowerInvariant()) {
                    case "x-vercel-protection-bypass":
                    case "access_token":
                    case "id_token":
                    case "refresh_token": return true;
                }
            }
            return false;
        }
    }
    public sealed class Store {
        public readonly string Root;
        public string LastError;
        readonly string mutexName;
        public Store(string root) {
            Root=Path.GetFullPath(root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WhatThePort"));
            using(var sha=SHA256.Create())mutexName="Local\\WhatThePort.Store."+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Root.TrimEnd('\\','/').ToUpperInvariant()))).Replace("-","");
        }
        void Save(Action action) {
            using(var mutex=new Mutex(false,mutexName)) {
                bool owned=false;
                try {
                    try {owned=mutex.WaitOne(5000);}catch(AbandonedMutexException){owned=true;}
                    if(!owned)throw new IOException("Project data is busy. Try saving again.");
                    action();
                }finally{if(owned)mutex.ReleaseMutex();}
            }
        }
        const int MaxFileBytes = 1024 * 1024;
        const string SettingsFile="settings.json";
        Settings ReadSettings(){
            var settings=Read<Settings>(SettingsFile) ?? new Settings();
            settings.Validate();
            return settings;
        }
        public Settings LoadSettings() {
            try { return ReadSettings(); }
            catch { LastError="Settings could not be read. Safe defaults are active; save Settings to repair."; return new Settings(); }
        }
        List<ProjectLink> ReadLinkRecords(){
            if(!File.Exists(Path.Combine(Root,"links.json")))return new List<ProjectLink>();
            var links=Read<List<ProjectLink>>("links.json");
            if(links==null)throw new InvalidDataException();
            return links;
        }
        public List<ProjectLink> LoadLinks() {return LoadLinks(out LastError);}
        List<ProjectLink> LoadLinks(out string error) {
            error=null;
            try {
                var stored=ReadLinkRecords();
                var valid=stored.Where(l=>l!=null&&l.IsValidStored()).ToList();
                if(valid.Count!=stored.Count)error="Some links are invalid. Repair links.json and reopen project links.";
                return valid;
            }
            catch { error="Cannot read links.json. Repair the file and reopen project links."; return new List<ProjectLink>(); }
        }
        public void SaveSettings(Settings s,bool repair=false) {
            s.Validate();
            Save(delegate {
                string backup=null;
                try { ReadSettings(); }
                catch(Exception error) {
                    if(!repair)throw new IOException("Settings could not be read. Safe defaults are active; save Settings to repair.",error);
                    backup=Path.Combine(Root,SettingsFile+".recovery-"+Guid.NewGuid().ToString("N")+".bak");
                }
                Write(SettingsFile,s,backup);
            });
        }
        public void SaveLink(ProjectLink link) { SaveLink(link, preserveOmitted:false); }
        public void SaveLink(ProjectLink link, bool preserveOmitted, Action verifyTarget=null) {
            link.Validate();
            Save(delegate {
                List<ProjectLink> links;
                try {links=ReadLinkRecords();}
                catch(Exception e){throw new IOException("Project links could not be read. The existing file was not changed.",e);}
                if(links.Any(l=>l==null||!l.IsValidStored()))throw new IOException("Project links contain invalid records. Repair the file before saving.");
                Predicate<ProjectLink> matches=l=>l.Port==link.Port && ProjectLink.SameFolder(l.Folder,link.Folder);
                var previous=links.Find(matches);
                if(preserveOmitted && previous!=null){
                    // A missing CLI option keeps its value. An explicit empty argument clears it.
                    if(link.Preview==null && !String.IsNullOrEmpty(previous.Preview)) previous.RequireSafePreview();
                    link=new ProjectLink {
                        Port=link.Port, Folder=link.Folder,
                        Agent=link.Session==null ? previous.Agent : link.Agent,
                        Session=link.Session ?? previous.Session,
                        Preview=link.Preview ?? previous.Preview
                    };
                }
                if(verifyTarget!=null)verifyTarget();
                links.RemoveAll(matches);
                links.Add(link);Write("links.json",links);
            });
        }
        public ProjectLink LinkFor(Server server) {return LinkFor(server,out LastError);}
        public ProjectLink LinkFor(Server server,out string error) {
            var links=LoadLinks(out error);
            // Port alone is not a durable project identity. Unknown folders never inherit old links.
            if (String.IsNullOrEmpty(server.Folder)) return null;
            return links.FirstOrDefault(l => l.Port == server.Port && ProjectLink.SameFolder(l.Folder,server.Folder));
        }
        T Read<T>(string name) where T:class {
            string path=Path.Combine(Root,name); if (!File.Exists(path)) return null;
            using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) { if (file.Length > MaxFileBytes) throw new InvalidDataException(); return new DataContractJsonSerializer(typeof(T)).ReadObject(file) as T; }
        }
        void Write<T>(string name, T data,string backup=null) {
            Directory.CreateDirectory(Root); string target=Path.Combine(Root,name), temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using (var file=File.Create(temp)) {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(file,data);
                    if (file.Length > MaxFileBytes)
                        throw new IOException("The file exceeds the 1 MB limit. Shorten the entry and try again.");
                }
                if (File.Exists(target)) File.Replace(temp,target,backup); else File.Move(temp,target);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static string Json<T>(T data) { using (var stream=new MemoryStream()) { new DataContractJsonSerializer(typeof(T)).WriteObject(stream,data); return Encoding.UTF8.GetString(stream.ToArray()); } }
    }
}
