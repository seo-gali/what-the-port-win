using System;
using System.Diagnostics;
using System.IO;

namespace WhatThePort {
    public static class Launchers {
        public static string QuotePowerShell(string text) { return "'" + (text ?? "").Replace("'", "''") + "'"; }
        public static string SessionScript(ProjectLink link) {
            link.ValidateLocalProject();
            if (String.IsNullOrEmpty(link.Session)) throw new ArgumentException("Register the exact session ID first.");
            return "& " + (link.Agent == "Codex" ? "codex resume " : "claude --resume ") + QuotePowerShell(link.Session);
        }
        public static ProcessStartInfo TerminalStartInfo(string folder,string terminal,ProjectLink session) {
            if(!ProjectMetadata.IsLocalPath(folder)||!Directory.Exists(folder))throw new IOException("Choose an existing local project folder without links.");
            folder=Path.GetFullPath(folder);
            const string enterFolder="Set-Location -LiteralPath ([System.IO.Directory]::GetCurrentDirectory()) -ErrorAction Stop";
            string args="-NoLogo -NoExit";
            if(session!=null){
                if(!ProjectLink.SameFolder(folder,session.Folder))throw new ArgumentException("The folder must match this server's detected project folder.");
                args+=" -NoProfile -Command \"if ("+enterFolder+" -PassThru) { "+SessionScript(session)+" }\"";
            }else if(folder.IndexOfAny(new[]{'[',']','`'})>=0){
                args+=" -NoProfile -Command \""+enterFolder+"\"";
            }
            string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe");
            if(terminal=="Windows Terminal")return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\WindowsApps\wt.exe"),"new-tab --startingDirectory . \""+powershell+"\" "+args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder};
            if(terminal!="PowerShell")throw new ArgumentException("Invalid terminal.");
            return new ProcessStartInfo(powershell,args){UseShellExecute=false,WorkingDirectory=folder};
        }
        static void Launch(ProcessStartInfo start) {
            var process=Process.Start(start);
            if(process!=null)process.Dispose();
        }
        public static void Terminal(string folder,string terminal,ProjectLink session) {
            var start=TerminalStartInfo(folder,terminal,session);
            try {Launch(start);}
            catch(System.ComponentModel.Win32Exception){if(terminal=="Windows Terminal")throw new IOException("Windows Terminal was not found. Choose PowerShell in Settings.");throw;}
        }
        public static void OpenLocal(Server server) { Launch(new ProcessStartInfo(server.Url) { UseShellExecute=true }); }
        public static void OpenPreview(ProjectLink link) {
            if (link == null || String.IsNullOrEmpty(link.Preview)) throw new ArgumentException("Register a Vercel preview URL first.");
            link.RequireSafePreview();
            Launch(new ProcessStartInfo(link.Preview) { UseShellExecute=true });
        }
    }
}
