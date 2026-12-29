using System;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WhatThePort;

public static class CoreTests {
    static int passed,failed;
    static string temp;
    public static int Main(string[] args) {
        if(args.Length==1&&args[0]=="--changing-listener")return ChangingListener();
        if(args.Length>0&&args[0]=="--fixture")return Fixture(args.Length>1?Int32.Parse(args[1]):0);
        if(args.Length>0&&args[0]=="--client-fixture")return ClientFixture(Int32.Parse(args[1]));
        if(args.Length>0&&args[0]=="--store-writer")return StoreWriter(args);
        temp=Path.Combine(Path.GetTempPath(),"wtp-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{ResourceTests();Units();TreeProperties();ConnectionTests();CleanupProperties();StartupTests();StorageRegressions();SecurityLogTests();ConcurrentLinks();TerminalFlow();Integration();ChildConnectionIntegration();ForceIntegration();}catch(Exception e){failed++;Console.WriteLine("FAIL unexpected: "+e);}
        finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
        Console.WriteLine("\n"+passed+" passed, "+failed+" failed");return failed==0?0:1;
    }
    static void ResourceTests(){
        string root=Directory.GetCurrentDirectory();
        string folder=Path.Combine(temp,"verified-fonts");Directory.CreateDirectory(folder);
        foreach(var file in Directory.GetFiles(Path.Combine(root,"assets","fonts"),"*.ttf"))File.Copy(file,Path.Combine(folder,Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(folder,"OFL.txt"),"Presence-only fixture; the build verifies the actual OFL bytes.");
        ResourceIntegrity.VerifyFontDirectory(folder);Check("approved fonts pass the embedded hash manifest",true);
        string font=Path.Combine(folder,"Geist-Regular.ttf");byte[] approved=File.ReadAllBytes(font);
        using(var stream=new MemoryStream(approved)){ResourceIntegrity.Verify("assets/fonts/Geist-Regular.ttf",stream);Check("verified bytes remain readable from the start",stream.Position==0);}
        var changed=(byte[])approved.Clone();changed[changed.Length-1]^=1;
        using(var stream=new MemoryStream(changed))ThrowsIo("same-size modified font rejected before parsing",()=>ResourceIntegrity.Verify("assets/fonts/Geist-Regular.ttf",stream));
        using(var stream=new MemoryStream(approved.Take(approved.Length-1).ToArray()))ThrowsIo("truncated font rejected",()=>ResourceIntegrity.Verify("assets/fonts/Geist-Regular.ttf",stream));
        using(var stream=new MemoryStream(approved))ThrowsIo("unrecorded resource rejected",()=>ResourceIntegrity.Verify("assets/fonts/unknown.ttf",stream));
        File.WriteAllBytes(font,changed);ThrowsIo("loose font tampering rejected",()=>ResourceIntegrity.VerifyFontDirectory(folder));
        File.Delete(font);ThrowsIo("missing font rejected",()=>ResourceIntegrity.VerifyFontDirectory(folder));
        File.WriteAllBytes(font,approved);File.WriteAllText(Path.Combine(folder,"unrecorded.ttf"),"fixture");
        ThrowsIo("extra font rejected",()=>ResourceIntegrity.VerifyFontDirectory(folder));
    }
    static void Check(string name,bool condition){if(condition){passed++;Console.WriteLine("PASS "+name);}else{failed++;Console.WriteLine("FAIL "+name);}}
    [System.Runtime.InteropServices.DllImport("advapi32.dll",EntryPoint="RegQueryInfoKeyW")]
    static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key,IntPtr cls,IntPtr clsLength,IntPtr reserved,IntPtr subKeys,IntPtr maxSubKey,IntPtr maxClass,IntPtr values,IntPtr maxValueName,IntPtr maxValueLength,IntPtr security,out long written);
    static long RegistryWriteTime(string path){
        using(var key=Registry.CurrentUser.OpenSubKey(path)){long written;if(key==null||RegQueryInfoKey(key.Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,out written)!=0)throw new IOException("Cannot read test registry timestamp.");return written;}
    }
    static void StartupTests(){
        string folder=Path.Combine(temp,"startup"),executable=Path.Combine(temp,"portable app.exe"),registryPath=@"Software\WhatThePort.StartupTests."+Guid.NewGuid().ToString("N");File.WriteAllText(executable,"fixture");
        string legacyShortcut=Path.Combine(folder,"What the Port.lnk"),command="\""+executable+"\" --background";
        try{
            StartupRegistration.Set(false,executable,folder,registryPath);
            using(var absent=Registry.CurrentUser.OpenSubKey(registryPath))Check("startup defaults off without creating registry keys or folders",absent==null&&!Directory.Exists(folder)&&!StartupRegistration.IsEnabled(folder,registryPath));
            StartupRegistration.Set(true,executable,folder,registryPath);
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("startup stores a quoted REG_SZ background command",(string)key.GetValue("What the Port")==command&&key.GetValueKind("What the Port")==RegistryValueKind.String);
            Check("[SHORTCUT] startup registration must not create an lnk file",StartupRegistration.IsEnabled(folder,registryPath)&&!Directory.Exists(folder));
            long written=RegistryWriteTime(registryPath);Thread.Sleep(30);StartupRegistration.Set(true,executable,folder,registryPath);
            Check("[IDEMPOTENT] unchanged startup does not rewrite its registry value",RegistryWriteTime(registryPath)==written);
            StartupRegistration.Set(true,executable.ToUpperInvariant(),folder,registryPath);Check("Windows path casing alone does not rewrite startup",RegistryWriteTime(registryPath)==written);
            string moved=Path.Combine(temp,"moved app.exe");File.WriteAllText(moved,"fixture");
            Check("startup distinguishes the old download from the current executable",StartupRegistration.UsesExecutable(executable,registryPath)&&!StartupRegistration.UsesExecutable(moved,registryPath));
            StartupRegistration.Set(true,moved,folder,registryPath);
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("moving the executable updates its startup target",(string)key.GetValue("What the Port")=="\""+moved+"\" --background");
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath,true)){key.SetValue("What the Port","\""+executable+"\" --BACKGROUND");key.SetValue("Unrelated app","keep");}
            StartupRegistration.Set(true,executable,folder,registryPath);
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("changed startup arguments are restored to background launch",(string)key.GetValue("What the Port")==command);
            Throws("startup rejects nonexistent executable",()=>StartupRegistration.Set(true,Path.Combine(temp,"missing.exe"),folder,registryPath));
            string longExecutable=Path.Combine(temp,new string('x',247-temp.Length-5)+".exe");File.WriteAllText(longExecutable,"fixture");
            Throws("startup rejects a command beyond the Windows Run limit",()=>StartupRegistration.Set(true,longExecutable,folder,registryPath));
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("invalid startup requests preserve the registered command",(string)key.GetValue("What the Port")==command);
            StartupRegistration.Set(false,executable,folder,registryPath);
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("startup off removes only the app registry value",!StartupRegistration.IsEnabled(folder,registryPath)&&key.GetValue("What the Port")==null&&(string)key.GetValue("Unrelated app")=="keep");
            Directory.CreateDirectory(folder);File.WriteAllText(legacyShortcut,"legacy fixture");File.WriteAllText(Path.Combine(folder,"other.lnk"),"keep");
            Check("legacy shortcut remains visible as enabled until preferences are saved",StartupRegistration.IsEnabled(folder,registryPath));StartupRegistration.Set(true,executable,folder,registryPath);
            Check("saving legacy startup migrates to registry without recreating shortcuts",!File.Exists(legacyShortcut)&&File.Exists(Path.Combine(folder,"other.lnk"))&&StartupRegistration.IsEnabled(folder,registryPath));
            File.WriteAllText(legacyShortcut,"legacy fixture");
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath,true))key.SetValue("What the Port",77,RegistryValueKind.DWord);
            using(var locked=File.Open(legacyShortcut,FileMode.Open,FileAccess.Read,FileShare.Read)){
                ThrowsIo("failed legacy cleanup aborts startup enable",()=>StartupRegistration.Set(true,moved,folder,registryPath));
                using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("failed migration restores the previous registry type and value",key.GetValueKind("What the Port")==RegistryValueKind.DWord&&(int)key.GetValue("What the Port")==77);
                ThrowsIo("failed legacy cleanup aborts startup disable",()=>StartupRegistration.Set(false,executable,folder,registryPath));
                using(var key=Registry.CurrentUser.OpenSubKey(registryPath))Check("failed disable restores the previous registry entry",(int)key.GetValue("What the Port")==77);
            }
            StartupRegistration.Set(false,executable,folder,registryPath);Check("startup off removes legacy and registry registrations together",!File.Exists(legacyShortcut)&&!StartupRegistration.IsEnabled(folder,registryPath)&&File.Exists(Path.Combine(folder,"other.lnk")));
            Check("missing or quarantined startup is not automatically recreated",!StartupRegistration.IsEnabled(folder,registryPath)&&!File.Exists(legacyShortcut));
        }finally{Registry.CurrentUser.DeleteSubKey(registryPath,false);}
        Throws("invalid opacity rejected",()=>new Settings{PanelOpacity=0}.Validate());Throws("invalid panel size rejected",()=>new Settings{PanelSize=4}.Validate());
        foreach(int percentage in new[]{79,126})Throws("invalid font percentage rejected: "+percentage,()=>new Settings{FontScale=percentage}.Validate());
        foreach(double width in new[]{Double.NaN,Double.PositiveInfinity,343.0})Throws("invalid resized dimensions rejected: "+width,()=>new Settings{PanelWidth=width,PanelHeight=594}.Validate());
        Throws("incomplete resized dimensions rejected",()=>new Settings{PanelWidth=440}.Validate());
        for(int i=0;i<4;i++){var legacy=new Settings{PanelSize=i};legacy.Validate();Check("legacy panel size migrates: "+i,legacy.PanelWidth==new double[]{344,440,500,560}[i]&&legacy.PanelHeight==new double[]{460,594,660,720}[i]&&!legacy.PanelSize.HasValue&&!legacy.FontScale.HasValue);}
    }
    static void ConnectionTests(){
        string[,] addresses={
            {"127.0.0.1","127.0.0.2","127.0.0.2","127.0.0.3"},
            {"127.0.0.1","127.0.0.2","::ffff:127.0.0.2","::ffff:127.0.0.3"},
            {"::1","::1","::1","::2"},
            {"fe80::1%3","fe80::2%3","fe80::2%3","fe80::2%4"}
        };
        int failure=-1;
        for(int family=0;family<addresses.GetLength(0)&&failure<0;family++){
            for(int mask=0;mask<256;mask++){
                int root=(mask&1)==0?10:11;
                int inboundPort=(mask&2)==0?8000:8001;
                int inboundState=(mask&4)==0?5:2, outboundState=(mask&8)==0?5:2;
                int outboundPort=(mask&16)==0?52000:52001;
                int selectedPort=(mask&32)==0?8000:8001;
                string clientAddress=addresses[family,(mask&64)==0?2:3];
                var inbound=new SocketRow{Pid=root,State=inboundState,Address=addresses[family,0],Port=inboundPort,RemoteAddress=addresses[family,1],RemotePort=52000};
                var outbound=new SocketRow{Pid=20,State=outboundState,Address=clientAddress,Port=outboundPort,RemoteAddress=addresses[family,0],RemotePort=(mask&128)==0?inboundPort:9000};
                var rows=new[]{inbound,outbound,outbound,inbound};
                var server=new Server{Ports=new List<int>{65535,selectedPort,selectedPort}};
                var connections=new Connections(rows);
                bool empty=connections.ClientPids(server).Count==0;
                server.Processes.Add(new ProcessNode{Pid=10});
                var clients=connections.ClientPids(server);
                const int mismatchedEndpointOrState=1|4|8|16|64|128;
                bool valid=(mask&mismatchedEndpointOrState)==0&&selectedPort==inboundPort;
                if(!empty||!(valid?clients.Count==1&&clients.ContainsKey(20)&&clients[20]==2:clients.Count==0)){
                    failure=256*family+mask;
                    break;
                }
            }
        }
        Check("TCP attribution across 1,024 combinations; first failing case "+failure,failure<0);
    }
    static void TreeProperties(){
        var time=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        int failure=-1;
        for(int graph=0;graph<625&&failure<0;graph++){
            var all=new Dictionary<int,ProcessNode>();
            int parents=graph;
            for(int pid=4;pid>=1;pid--){
                all.Add(pid,new ProcessNode{Pid=pid,Parent=parents%5,Name=(graph+pid)%7==0?"redis-server":"node",Started=time.AddSeconds((graph>>pid)&3)});
                parents/=5;
            }
            for(int mask=0;mask<16;mask++){
                var listeners=new HashSet<int>(all.Keys.Where(pid=>(mask&(1<<(pid-1)))!=0));
                var paths=new Dictionary<int,string>();
                foreach(var node in all.Values){
                    var cursor=node;string path="";
                    while(cursor.Pid!=1&&path.Length<all.Count){
                        ProcessNode parent;
                        if(listeners.Contains(cursor.Pid)||cursor.Name=="redis-server"||!all.TryGetValue(cursor.Parent,out parent)||cursor.Started<parent.Started)break;
                        path=(5-cursor.Pid)+path;
                        cursor=parent;
                    }
                    if(cursor.Pid==1)paths.Add(node.Pid,path);
                }
                var expected=paths.OrderBy(pair=>pair.Value,StringComparer.Ordinal).Select(pair=>pair.Key+":"+pair.Value.Length);
                var actual=Policy.Tree(1,all,listeners).Select(node=>node.Pid+":"+node.Depth);
                if(!actual.SequenceEqual(expected)){
                    failure=16*graph+mask;
                    break;
                }
            }
        }
        Check("tree membership, depth and order across 10,000 snapshots; first failing case "+failure,failure<0);
        var chain=Enumerable.Range(1,70).ToDictionary(pid=>pid,pid=>new ProcessNode{Pid=pid,Parent=pid-1,Name="node"});
        Check("tree includes depth 64 and excludes deeper nodes",Policy.Tree(1,chain,new HashSet<int>()).Select(p=>p.Depth).SequenceEqual(Enumerable.Range(0,65)));
    }
    static void CleanupProperties(){
        var now=DateTime.UtcNow;
        int failure=-1;
        foreach(int scanSeconds in new[]{1,5,30}){
            var settings=new Settings{ScanSeconds=scanSeconds};
            int limit=Math.Max(15,scanSeconds*3);
            for(int mask=0;mask<256&&failure<0;mask++){
                foreach(int age in new[]{-1,0,1,limit,limit+1}){
                    var server=Idle(now);
                    server.ObservationComplete=(mask&1)==0;
                    server.HasEstablishedConnections=(mask&2)!=0;
                    server.Protected=(mask&4)!=0;
                    server.Warning=(mask&8)==0?null:"warning";
                    server.Connections=(mask&16)==0?0:1;
                    server.Cpu=(mask&32)==0?1.99:2;
                    server.Observed=now.AddHours(-4).AddTicks((mask&64)==0?0:1);
                    server.LastActive=now.AddHours(-4).AddTicks((mask&128)==0?0:1);
                    server.SampledAt=now.AddSeconds(-age);
                    if(Policy.CleanupCandidate(server,settings,now)!=(mask==0&&age>=0&&age<=limit)){
                        failure=scanSeconds*10000+mask*100+age+1;
                        break;
                    }
                }
            }
        }
        Check("cleanup eligibility across 3,840 input combinations; first failing case "+failure,failure<0);
        var future=Idle(now.AddMinutes(1));
        future.Processes.Add(new ProcessNode{Pid=10,Name="node"});
        ProcessControl.StopNode unexpected=delegate(ProcessNode node,out string error){error=null;throw new InvalidOperationException("Future scan passed the stop gate.");};
        foreach(bool force in new[]{false,true}){
            future.Protected=future.CanForceStop=force;
            future.Processes[0].Name=force?"redis-server":"node";
            bool rejected;
            try{rejected=(force?ProcessControl.ForceStopDetailed(future,unexpected):ProcessControl.StopDetailed(future,unexpected)).Errors.Count==1;}
            catch(InvalidOperationException){rejected=false;}
            Check("[CLOCK] "+(force?"forced":"normal")+" stop rejects a future scan",rejected);
        }
    }
    static void ThrowsIo(string name,Action action){try{action();Check(name,false);}catch(IOException){Check(name,true);}}
    static void Throws(string name,Action action){try{action();Check(name,false);}catch(ArgumentException){Check(name,true);}}
    static Server Idle(DateTime now){return new Server{ObservationComplete=true,Observed=now.AddHours(-5),LastActive=now.AddHours(-5),SampledAt=now,Memory=100*Format.MB};}
    static void Units(){
        var settings=new Settings();DateTime now=DateTime.UtcNow;
        StopOutcomes(now);
        Check("Korean is the default language",settings.Language=="ko");
        var oldSettings=new Settings{Language=null};oldSettings.Validate();Check("legacy settings migrate to Korean",oldSettings.Language=="ko");
        Throws("unsupported language rejected",()=>new Settings{Language="xx"}.Validate());
        Check("automatic cleanup defaults to Off",settings.Cleanup=="Off");
        foreach(var name in new[]{"postgres","redis-server.exe","mongod","mysqld","sqlservr","powershell","codex","claude","wtp"})Check("protected: "+name,Policy.IsProtectedName(name));
        Check("development runtime can be stopped",!Policy.IsProtectedName("node"));
        string[] infrastructure={"wmux","cagent","docker","dockerd","docker desktop","com.docker.backend","com.docker.proxy","containerd","boiler-ops-agent"};
        var variants=from name in infrastructure from suffix in new[]{"",".exe",".EXE"} from casing in new[]{name,name.ToUpperInvariant()} select casing+suffix;
        var unprotected=variants.Where(name=>!Policy.IsProtectedName(name)||Policy.IsCriticalName(name)).ToArray();
        Check("[INFRA] [DOCKER] infrastructure protection survives casing and executable suffix; mismatches "+String.Join(", ",unprotected),unprotected.Length==0);
        var all=new Dictionary<int,ProcessNode>{{1,new ProcessNode{Pid=1,Name="powershell"}},{2,new ProcessNode{Pid=2,Parent=1,Name="node"}},{3,new ProcessNode{Pid=3,Parent=2,Name="worker"}},{4,new ProcessNode{Pid=4,Parent=2,Name="python"}},{5,new ProcessNode{Pid=5,Parent=4,Name="worker"}},{6,new ProcessNode{Pid=6,Parent=2,Name="postgres"}}};
        var tree=Policy.Tree(2,all,new HashSet<int>{2,4});
        Check("tree excludes shell, separate listener and protected database",tree.Select(p=>p.Pid).SequenceEqual(new[]{2,3}));
        Check("ancestor cycle terminates",Policy.Ancestors(2,all).SetEquals(new[]{1,2}));
        all[1].Parent=2;Check("cyclic snapshots are bounded",Policy.Ancestors(2,all).Count==2);
        Check("matching PID start accepted",Native.SameStart(now,now));Check("PID reuse rejected",!Native.SameStart(now,now.AddMilliseconds(1)));
        var high=new Server{Memory=3*Format.GB,SampledAt=now};Check("absolute memory warning",Policy.Warning(high,settings).StartsWith("High memory"));
        high.Memory=900*Format.MB;high.History.Add(new Sample{At=now.AddMinutes(-3),Memory=200*Format.MB});high.History.Add(new Sample{At=now,Memory=high.Memory});Check("growth warning",Policy.Warning(high,settings).StartsWith("+700 MB"));
        high.History[0].At=now.AddSeconds(-20);Check("no growth warning from brief startup",Policy.Warning(high,settings)==null);
        high.History=new List<Sample>{new Sample{At=now.AddSeconds(-6),Memory=high.Memory,Cpu=99},new Sample{At=now.AddSeconds(-3),Memory=high.Memory,Cpu=99},new Sample{At=now,Memory=high.Memory,Cpu=99}};high.Cpu=99;Check("sustained CPU warning",Policy.Warning(high,settings).StartsWith("High CPU"));
        var history=Enumerable.Range(0,800).Select(i=>new Sample{At=now.AddSeconds(-i)}).ToList();Policy.PruneHistory(history,now);Check("bounded 10 minute history",history.Count==601&&history.All(h=>(now-h.At).TotalMinutes<=10));
        Check("stable port identity color",Format.PortColor(3000)==Format.PortColor(3000));
        Check("valid Vercel preview",ProjectLink.ValidPreview("https://my-app.vercel.app/path?q=1"));
        foreach(var url in new[]{"http://my-app.vercel.app","https://vercel.app.evil.com","https://x.vercel.app.evil.com","file:///C:/Windows","javascript:alert(1)","https://user@x.vercel.app","https://x.vercel.app:8443","https://vercel.app"})Check("unsafe preview rejected: "+url,!ProjectLink.ValidPreview(url));
        var link=new ProjectLink{Folder=temp,Port=3000,Agent="Codex",Session="abc-123"};link.Validate();
        Check("Codex resume is exact session",Launchers.SessionScript(link).EndsWith("& codex resume 'abc-123'"));
        link.Agent="Claude Code";Check("Claude resume is exact session",Launchers.SessionScript(link).EndsWith("& claude --resume 'abc-123'"));
        link.Session="x'; exit; '";Throws("session shell injection rejected",()=>link.Validate());link.Session="--help";Throws("session flag injection rejected",()=>link.Validate());link.Session="abc-123";
        Check("PowerShell apostrophe safely quoted",Launchers.QuotePowerShell("C:\\dev\\it's $(test)")=="'C:\\dev\\it''s $(test)'");
        var store=new Store(temp);store.SaveSettings(settings);Check("settings round-trip",store.LoadSettings().IdleHours==4&&store.LoadSettings().Notifications);
        settings.Language="en";store.SaveSettings(settings);Check("English preference survives restart",new Store(temp).LoadSettings().Language=="en");
        settings.Language="ko";store.SaveSettings(settings);Check("Korean preference survives restart",new Store(temp).LoadSettings().Language=="ko");
        settings.PanelWidth=473;settings.PanelHeight=617;settings.FontScale=115;store.SaveSettings(settings);var resized=store.LoadSettings();Check("free dimensions and font percentage persist independently",resized.PanelWidth==473&&resized.PanelHeight==617&&resized.FontScale==115);
        settings.PanelLeft=-1500;settings.PanelBottom=920;store.SaveSettings(settings);var positioned=store.LoadSettings();Check("panel position persists across restart with negative monitor origin",positioned.PanelLeft==-1500&&positioned.PanelBottom==920);
        settings.PanelLeft=null;settings.PanelBottom=null;store.SaveSettings(settings);Check("panel position reset persists",!store.LoadSettings().PanelLeft.HasValue&&!store.LoadSettings().PanelBottom.HasValue);
        settings.Cleanup="Ask";store.SaveSettings(settings);Check("atomic settings replacement",store.LoadSettings().Cleanup=="Ask");
        int invalidSample=0;
        foreach(string damaged in new[]{"{bad","{","{\"Language\":\"xx\"}","{\"ScanSeconds\":0}"}){
            var damagedStore=new Store(Path.Combine(temp,"damaged-settings-"+invalidSample++));
            Directory.CreateDirectory(damagedStore.Root);
            string settingsFile=Path.Combine(damagedStore.Root,"settings.json");
            File.WriteAllText(settingsFile,damaged);
            Check("unreadable or invalid settings use safe defaults",damagedStore.LoadSettings().Cleanup=="Off"&&damagedStore.LastError!=null);
            ThrowsIo("automatic settings save refuses to replace damaged input",()=>damagedStore.SaveSettings(settings));
            Check("[PREFERENCES] damaged settings survive automatic save",File.ReadAllText(settingsFile)==damaged);
            damagedStore.SaveSettings(settings,repair:true);
            Check("explicit repair saves settings and keeps original bytes",damagedStore.LoadSettings().Cleanup==settings.Cleanup&&File.ReadAllText(Directory.GetFiles(damagedStore.Root,"settings.json.recovery-*.bak").Single())==damaged);
        }
        settings.IdleHours=Double.NaN;Throws("NaN threshold rejected",()=>settings.Validate());settings.IdleHours=4;settings.ScanSeconds=0;Throws("invalid sampling interval rejected",()=>settings.Validate());
        store.SaveLink(link);Check("project link round-trip",store.LinkFor(new Server{Port=3000,Folder=temp}).Session=="abc-123");
        Check("port reuse cannot inherit another project session",store.LinkFor(new Server{Port=3000,Folder=temp+"-different"})==null);
        Check("unknown folder cannot inherit old session",store.LinkFor(new Server{Port=3000})==null);
    }
    static void StopOutcomes(DateTime now){
        var server=new Server{Port=3000,SampledAt=now,Processes=new List<ProcessNode>{new ProcessNode{Pid=10,Name="node",Depth=0},new ProcessNode{Pid=11,Name="worker",Depth=1}}};
        var called=new List<int>();
        ProcessControl.StopNode partial=delegate(ProcessNode node,out string error){called.Add(node.Pid);error=node.Pid==11?"Access denied":null;return error==null;};
        var result=ProcessControl.StopDetailed(server,partial);
        Check("[PARTIAL] partial stop retains root success and child error",result.ListenerStopped&&result.Stopped==1&&result.Errors.Count==1&&result.Errors[0].Contains("worker (11)"));
        called.Clear();result=ProcessControl.StopDetailed(server,delegate(ProcessNode node,out string error){called.Add(node.Pid);error="Denied";return false;});
        Check("[OUTCOME] root failure never attempts descendants",!result.ListenerStopped&&result.Stopped==0&&called.SequenceEqual(new[]{10}));
        server.Processes[1].Name="docker";called.Clear();result=ProcessControl.StopDetailed(server,partial);
        Check("protected child is skipped with a recorded reason count",result.ListenerStopped&&result.Skipped==1&&result.Errors.Count==0&&called.SequenceEqual(new[]{10}));
        server.Processes[0].Name="wmux";called.Clear();result=ProcessControl.StopDetailed(server,partial);
        Check("protected root is refused even with incorrect server flag",!result.ListenerStopped&&result.Errors.Count==1&&called.Count==0);
        server.Protected=true;server.CanForceStop=true;server.Processes[0].Name="redis-server";
        called.Clear();result=ProcessControl.StopDetailed(server,partial);Check("manual permission never unlocks ordinary cleanup",!result.ListenerStopped&&called.Count==0);
        result=ProcessControl.ForceStopDetailed(server,partial);Check("explicit force stop targets only the protected listener",result.ListenerStopped&&result.Stopped==1&&called.SequenceEqual(new[]{10}));
        server.CanForceStop=false;called.Clear();result=ProcessControl.ForceStopDetailed(server,partial);Check("force stop requires freshly granted eligibility",!result.ListenerStopped&&called.Count==0);server.CanForceStop=true;
        foreach(var name in new[]{"system","svchost.exe","explorer","WhatThePort","wtp"}){server.Processes[0].Name=name;result=ProcessControl.ForceStopDetailed(server,partial);Check("force stop never overrides critical name: "+name,!result.ListenerStopped&&called.Count==0);}
        server.Processes[0].Name="redis-server";server.SampledAt=now.AddMinutes(-1);result=ProcessControl.ForceStopDetailed(server,partial);Check("force stop rejects stale identities",!result.ListenerStopped&&called.Count==0);
        server.SampledAt=now;result=ProcessControl.ForceStopDetailed(server,delegate(ProcessNode node,out string error){called.Add(node.Pid);error="Denied";return false;});Check("force stop failure never attempts children",!result.ListenerStopped&&result.Errors.Count==1&&called.SequenceEqual(new[]{10}));
    }
    static int StoreWriter(string[] args){
        try{
            using(var gate=EventWaitHandle.OpenExisting(args[6])){
                Console.WriteLine("ready");Console.Out.Flush();if(!gate.WaitOne(10000))return 2;
                var store=new Store(args[1]);for(int i=0;i<Int32.Parse(args[5]);i++)store.SaveLink(new ProjectLink{Folder=args[2],Port=Int32.Parse(args[3])+i,Session="",Agent=""});
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
    static Process LinkWriter(string root,string gate,int port){
        string args="--store-writer \""+root+"\" \""+temp+"\" "+port+" unused 20 \""+gate+"\"";
        return Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});
    }
    static void ConcurrentLinks(){
        string root=Path.Combine(temp,"parallel-store"),name="Local\\WhatThePort.StoreTest."+Guid.NewGuid().ToString("N");var store=new Store(root);store.SaveLink(new ProjectLink{Folder=temp,Port=3000});
        using(var gate=new EventWaitHandle(false,EventResetMode.ManualReset,name))using(var first=LinkWriter(root,name,4000))using(var second=LinkWriter(root.ToUpperInvariant()+"\\.",name,5000)){
            try{
                Ready(first);Ready(second);gate.Set();bool ended=first.WaitForExit(15000)&&second.WaitForExit(15000);
                Check("two processes complete link saves without I/O failures",ended&&first.ExitCode==0&&second.ExitCode==0);
                var links=store.LoadLinks();Check("[CONCURRENT] two processes preserve every independent link update",links.Count==41&&Enumerable.Range(4000,20).Concat(Enumerable.Range(5000,20)).All(port=>links.Any(l=>l.Port==port)));
            }finally{foreach(var process in new[]{first,second})if(!process.HasExited){process.Kill();process.WaitForExit(3000);}}
        }
    }
    static void StorageRegressions(){
        string root=Path.Combine(temp,"invalid-links");Directory.CreateDirectory(root);string file=Path.Combine(root,"links.json");
        File.WriteAllText(file,"[{\"Port\":3000,\"Folder\":null}]");var store=new Store(root);
        Check("invalid stored links are ignored without discarding validation errors",store.LoadLinks().Count==0&&store.LastError!=null);
        bool safe=false;try{safe=store.LinkFor(new Server{Port=3000,Folder=temp})==null;}catch(NullReferenceException){}Check("null stored folder cannot crash link lookup",safe);
        string before=File.ReadAllText(file);ThrowsIo("saving refuses to overwrite invalid stored records",()=>store.SaveLink(new ProjectLink{Folder=temp,Port=3001}));Check("invalid link file survives a refused save",File.ReadAllText(file)==before);
        File.WriteAllText(file,"{broken");ThrowsIo("saving refuses to replace unreadable link JSON",()=>store.SaveLink(new ProjectLink{Folder=temp,Port=3001}));Check("[BROKENLINK] unreadable link JSON is preserved",File.ReadAllText(file)=="{broken");
    }
    static void SecurityLogTests(){
        string root=Path.Combine(temp,"security-log"),file=Path.Combine(root,"security.log");
        SecurityLog.Write(root,SecurityEvent.ActionFailed);
        string first=File.ReadAllText(file);
        Check("security log records UTC and event codes without user data",System.Text.RegularExpressions.Regex.IsMatch(first,@"\A\d{4}-\d\d-\d\dT[^\r\n]+Z\tActionFailed\r?\n\z")&&!first.Contains(temp));
        File.WriteAllText(file,new String('x',128*1024));SecurityLog.Write(root,SecurityEvent.ServerStopFailed);
        Check("security log keeps only one bounded previous file",new FileInfo(file+".1").Length==128*1024&&new FileInfo(file).Length<256&&File.ReadAllText(file).Contains("ServerStopFailed"));
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))SecurityLog.Write(root,SecurityEvent.ActionFailed);
        Check("locked security log does not interrupt an app action",File.ReadAllText(file).Contains("ServerStopFailed")&&!File.ReadAllText(file).Contains("ActionFailed"));
        string blocked=Path.Combine(temp,"blocked-log-root");File.WriteAllText(blocked,"preserve");SecurityLog.Write(blocked,SecurityEvent.ActionFailed);
        Check("security logging failure preserves existing data",File.ReadAllText(blocked)=="preserve");
    }
    static Process StartFixture(){
        var p=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--fixture"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=temp});
        return p;
    }
    static string Ready(Process p){Task<string> read=p.StandardOutput.ReadLineAsync();if(!read.Wait(8000))throw new Exception("Fixture timed out.");if(String.IsNullOrEmpty(read.Result))throw new Exception("Fixture failed: "+p.StandardError.ReadToEnd());return read.Result;}
    static void Integration(){
        using(var first=StartFixture())using(var second=StartFixture()){
            try {
                int[] ports=Ready(first).Split(',').Select(Int32.Parse).ToArray();Ready(second);
                Check("fixtures created independently",first.Id!=second.Id);
                Check("same-user ownership verified",Native.IsOwned(first.Id));
                DateTime sampledStart;double sampledCpu;long sampledMemory;
                Check("query-only native sampling succeeds",Native.SampleProcess(first.Id,out sampledStart,out sampledCpu,out sampledMemory));
                first.Refresh();
                Check("native metrics agree with Framework for the owned fixture",sampledStart.Kind==DateTimeKind.Utc&&Native.SameStart(sampledStart,first.StartTime.ToUniversalTime())&&sampledMemory>=16*1024*1024&&Math.Abs(sampledMemory-first.WorkingSet64)<4*1024*1024&&Math.Abs(sampledCpu-first.TotalProcessorTime.TotalMilliseconds)<100);
                Check("unavailable process cannot provide a valid sample",!Native.SampleProcess(0,out sampledStart,out sampledCpu,out sampledMemory)&&sampledMemory==0&&sampledCpu==0&&sampledStart==default(DateTime));
                Check("[DIRECTORY] cwd resolves without reading environment",Native.CurrentDirectory(first.Id,first.StartTime.ToUniversalTime().AddTicks(1))==null && String.Equals(Native.CurrentDirectory(first.Id,first.StartTime.ToUniversalTime()).TrimEnd('\\'),temp.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase));
                var sockets=Native.Sockets();Check("native IPv4 listener detected",sockets.Any(s=>s.Pid==first.Id&&s.Port==ports[0]&&s.State==2));
                Check("native IPv6 listener detected",sockets.Any(s=>s.Pid==first.Id&&s.Port==ports[1]&&s.State==2&&s.Address=="::1"));
                var scanner=new Scanner();var config=new Settings();var snap=scanner.Scan(config);var server=snap.Servers.Single(s=>s.Processes[0].Pid==first.Id);
                Check("multiple ports group into one service",server.Ports.Count==2&&snap.Servers.Count(s=>s.Processes[0].Pid==first.Id)==1);
                Check("scanner marks a fully sampled fixture complete",server.ObservationComplete);
                server.ObservationComplete=false;server.Observed=server.LastActive=DateTime.UtcNow.AddHours(-5);
                server=scanner.Scan(config).Servers.Single(s=>s.Processes[0].Pid==first.Id);Check("incomplete prior observation resets idle continuity",server.ObservationComplete&&DateTime.UtcNow-server.Observed<TimeSpan.FromSeconds(5)&&DateTime.UtcNow-server.LastActive<TimeSpan.FromSeconds(5));
                Check("working set and total RAM measured",server.Memory>0&&snap.TotalMemory>snap.FreeMemory&&snap.FreeMemory>0);
                Check("live uptime from process creation",server.Started<=DateTime.UtcNow&&DateTime.UtcNow-server.Started<TimeSpan.FromMinutes(1));
                int historyCount=server.History.Count;Thread.Sleep(300);snap=scanner.Scan(config);server=snap.Servers.Single(s=>s.Processes[0].Pid==first.Id);Check("CPU/history samples collected",server.History.Count==historyCount+1&&server.Cpu>=0&&server.Cpu<=100);
                using(var client=new TcpClient()) {
                    client.Connect(IPAddress.Loopback,ports[0]);Thread.Sleep(100);snap=scanner.Scan(config);server=snap.Servers.Single(s=>s.Processes[0].Pid==first.Id);Check("established inbound connection measured",server.Connections>=1);
                    int selfPid=Process.GetCurrentProcess().Id;
                    Check("live TCP client identifies current process without adding stop targets",server.Clients.Any(c=>c.Pid==selfPid&&c.Started!=default(DateTime)&&c.Connections>=1)&&!server.Processes.Any(p=>p.Pid==selfPid));
                }
                using(var client=new TcpClient(AddressFamily.InterNetworkV6)){
                    client.Connect(IPAddress.IPv6Loopback,ports[1]);Thread.Sleep(100);snap=scanner.Scan(config);server=snap.Servers.Single(s=>s.Processes[0].Pid==first.Id);
                    Check("live IPv6 endpoints identify the local client",server.Clients.Any(c=>c.Pid==Process.GetCurrentProcess().Id));
                }
                var node=server.Processes[0];var stale=new ProcessNode{Pid=node.Pid,Name=node.Name,Started=node.Started.AddSeconds(-1)};string error;
                Check("real process PID mismatch refuses termination",!Native.Stop(stale,out error)&&!first.HasExited);
                var self=new ProcessNode{Pid=Process.GetCurrentProcess().Id,Name="wtp-tests",Started=Process.GetCurrentProcess().StartTime.ToUniversalTime()};Check("own process cannot be stopped",!Native.Stop(self,out error));
                server.Protected=true;Check("protected server stop refused",ProcessControl.StopDetailed(server,Native.Stop).Errors.Count>0&&!first.HasExited);server.Protected=false;
                server.SampledAt=DateTime.UtcNow.AddMinutes(-1);Check("stale process stop refused",ProcessControl.StopDetailed(server,Native.Stop).Errors.Count>0&&!first.HasExited);server.SampledAt=DateTime.UtcNow;
                Check("owned test server stops",ProcessControl.StopDetailed(server,Native.Stop).Errors.Count==0);
                Check("[EXIT] stop waits for exit before immediate refresh",first.HasExited && !scanner.Scan(config).Servers.Any(s=>s.Key==server.Key));
                first.WaitForExit(3000);Check("fixture actually exited",first.HasExited);
                Check("unselected fixture preserved",!second.HasExited);Check("stopped listener disappeared",!Native.Sockets().Any(s=>s.State==2&&s.Pid==first.Id));
                Check("scanner removes exited server",!scanner.Scan(config).Servers.Any(s=>s.Key==server.Key));
                var timer=Stopwatch.StartNew();for(int i=0;i<5;i++)scanner.Scan(config);timer.Stop();Console.WriteLine("INFO 5 native scans: "+timer.ElapsedMilliseconds+" ms");Check("native scan cycle under 3 seconds",timer.ElapsedMilliseconds<3000);
            }finally{foreach(var p in new[]{first,second})if(!p.HasExited){p.Kill();p.WaitForExit(3000);}}
        }
    }
    static void ChildConnectionIntegration(){
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var start=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--fixture "+port){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=temp};
        using(var fixture=Process.Start(start)){
            List<ProcessNode> children=new List<ProcessNode>();
            try{
                Ready(fixture);var accept=listener.AcceptTcpClientAsync();if(!accept.Wait(5000))throw new Exception("Child connection fixture timed out.");
                using(var connection=accept.Result){
                    var server=new Scanner().Scan(new Settings()).Servers.Single(s=>s.Processes[0].Pid==fixture.Id);
                    children=server.Processes.Skip(1).ToList();
                    Check("scanner includes the outbound-only child in its measured tree",server.ObservationComplete&&children.Count==1);
                    Check("child connection is activity without an inbound listener connection",server.Connections==0&&server.HasEstablishedConnections);
                    var now=DateTime.UtcNow;server.Observed=server.LastActive=now.AddHours(-5);server.Cpu=0;
                    Check("outbound child activity prevents automatic cleanup",!Policy.CleanupCandidate(server,new Settings(),now));
                }
            }finally{
                if(!fixture.HasExited){fixture.Kill();fixture.WaitForExit(3000);}
                foreach(var child in children){string error;Native.Stop(child,out error);}
                listener.Stop();
            }
        }
    }
    static int ClientFixture(int port){
        using(var client=new TcpClient()){
            client.Connect(IPAddress.Loopback,port);Console.WriteLine("ready");Console.Out.Flush();
            DateTime end=DateTime.UtcNow.AddSeconds(40);while(DateTime.UtcNow<end)Thread.Sleep(100);
        }
        return 0;
    }
    static void ForceIntegration(){
        string folder=Path.Combine(temp,"manual-force-fixture");Directory.CreateDirectory(folder);
        string executable=Path.Combine(folder,"redis-server.exe");File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,executable);
        string core=typeof(Server).Assembly.Location;File.Copy(core,Path.Combine(folder,Path.GetFileName(core)));
        using(var fixture=Process.Start(new ProcessStartInfo(executable,"--fixture"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=folder}))using(var other=StartFixture()){
            try{
                Ready(fixture);Ready(other);var scanner=new Scanner();var server=scanner.Scan(new Settings{AllListeners=true}).Servers.Single(s=>s.Processes[0].Pid==fixture.Id);
                Check("named protected fixture offers manual force stop",server.Protected&&server.CanForceStop);
                var node=server.Processes[0];string error;
                Check("ordinary stop still refuses the protected fixture",!Native.Stop(node,out error)&&!fixture.HasExited);
                var spoof=new ProcessNode{Pid=node.Pid,Name="node",Started=node.Started};Check("stop checks the executable name from its handle",!Native.Stop(spoof,out error)&&!fixture.HasExited);
                var stale=new ProcessNode{Pid=node.Pid,Name=node.Name,Started=node.Started.AddTicks(-1)};Check("force stop refuses a reused or mismatched PID",!Native.ForceStop(stale,out error)&&!fixture.HasExited);
                var self=new ProcessNode{Pid=Process.GetCurrentProcess().Id,Name="redis-server",Started=Process.GetCurrentProcess().StartTime.ToUniversalTime()};Check("force stop cannot terminate its own caller",!Native.ForceStop(self,out error));
                server.Processes.Add(new ProcessNode{Pid=other.Id,Name="worker",Started=other.StartTime.ToUniversalTime(),Depth=1});
                var result=ProcessControl.ForceStopDetailed(server,Native.ForceStop);fixture.WaitForExit(3000);
                Check("manual force releases the protected fixture listener",result.ListenerStopped&&result.Stopped==1&&fixture.HasExited&&!Native.Sockets().Any(s=>s.State==2&&s.Pid==fixture.Id));
                Check("manual force leaves descendants and other fixtures running",!other.HasExited);
            }finally{foreach(var process in new[]{fixture,other})if(!process.HasExited){process.Kill();process.WaitForExit(3000);}}
        }
    }
    static void TerminalFlow(){
        string folder=Path.Combine(temp,"Local project [A] & O'Brien");
        Directory.CreateDirectory(folder);
        var start=Launchers.TerminalStartInfo(folder,"PowerShell",null);
        if(start.UseShellExecute || start.Arguments.Contains(folder) || !Path.IsPathRooted(start.FileName))
            throw new InvalidOperationException("Terminal launch did not separate the project path from the command.");
        start.CreateNoWindow=true;
        start.EnvironmentVariables["WTP_TEST_PROJECT"]=folder;
        start.RedirectStandardInput=start.RedirectStandardOutput=start.RedirectStandardError=true;
        if(start.Arguments.IndexOf("-NoProfile",StringComparison.OrdinalIgnoreCase)<0)start.Arguments="-NoProfile "+start.Arguments;
        using(var child=Process.Start(start)){
            var output=child.StandardOutput.ReadToEndAsync();
            var errors=child.StandardError.ReadToEndAsync();
            try{
                child.StandardInput.WriteLine("[Console]::WriteLine('WTP_MATCH=' + ((Get-Location).ProviderPath -eq $env:WTP_TEST_PROJECT))");
                child.StandardInput.WriteLine("exit");
                child.StandardInput.Close();
                if(!child.WaitForExit(10000))throw new TimeoutException("PowerShell did not finish.");
                Check("[TERM] terminal opens the literal project directory",
                    ProjectLink.SameFolder(folder,start.WorkingDirectory) && child.ExitCode==0 &&
                    String.IsNullOrWhiteSpace(errors.Result) && output.Result.Contains("WTP_MATCH=True"));
            } finally {if(!child.HasExited){child.Kill();child.WaitForExit(3000);}}
        }
    }
    static int ChangingListener(){
        TcpListener listener=null;
        try{
            do{
                var next=new TcpListener(IPAddress.Loopback,0);
                next.Start();
                if(listener!=null)listener.Stop();
                listener=next;
                Console.WriteLine(((IPEndPoint)listener.LocalEndpoint).Port);
                Console.Out.Flush();
            }while(Console.ReadLine()=="change");
        }finally{if(listener!=null)listener.Stop();}
        return 0;
    }
    static int Fixture(int outboundPort){
        var ipv4=new TcpListener(IPAddress.Loopback,0);var ipv6=new TcpListener(IPAddress.IPv6Loopback,0);ipv6.Server.DualMode=false;
        ipv4.Start();ipv6.Start();byte[] memory=new byte[16*1024*1024];for(int i=0;i<memory.Length;i+=4096)memory[i]=1;
        Process child=null;
        if(outboundPort>0){
            child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--client-fixture "+outboundPort){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});Ready(child);
        }
        Console.WriteLine(((IPEndPoint)ipv4.LocalEndpoint).Port+","+((IPEndPoint)ipv6.LocalEndpoint).Port);Console.Out.Flush();
        // Bounded lifetime also protects test hosts if their parent test runner is interrupted.
        DateTime end=DateTime.UtcNow.AddSeconds(40);while(DateTime.UtcNow<end)Thread.Sleep(100);GC.KeepAlive(memory);ipv4.Stop();ipv6.Stop();if(child!=null){if(!child.HasExited){child.Kill();child.WaitForExit(3000);}child.Dispose();}return 0;
    }
}
