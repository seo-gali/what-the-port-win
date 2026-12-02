using System;
using System.IO;
using Microsoft.Win32;

namespace WhatThePort {
    public static class StartupRegistration {
        public const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="What the Port";
        static string ReadCommand(string registryPath){
            using(var key=Registry.CurrentUser.OpenSubKey(registryPath)){
                return key==null?null:key.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            }
        }
        static string Command(string executable){return "\""+Path.GetFullPath(executable)+"\" --background";}
        static bool Matches(string existing,string command){
            return existing!=null&&existing.EndsWith(" --background",StringComparison.Ordinal)&&String.Equals(existing,command,StringComparison.OrdinalIgnoreCase);
        }
        public static string RegisteredFileName(string registryPath=RunKey){
            const string suffix="\" --background";
            string command=ReadCommand(registryPath);
            if(command==null||command.Length<=suffix.Length+1||command[0]!='"'||!command.EndsWith(suffix,StringComparison.Ordinal))return null;
            try { return Path.GetFileName(command.Substring(1,command.Length-suffix.Length-1)); }
            catch(ArgumentException){return null;}
        }
        public static bool UsesExecutable(string executable,string registryPath=RunKey){
            return Matches(ReadCommand(registryPath),Command(executable));
        }
        public static bool IsEnabled(string folder,string registryPath=RunKey){
            if(File.Exists(Path.Combine(folder,Name+".lnk")))return true;
            return !String.IsNullOrWhiteSpace(ReadCommand(registryPath));
        }
        public static void Set(bool enabled,string executable,string folder,string registryPath=RunKey){
            string legacy=Path.Combine(folder,Name+".lnk"),command=null;
            if(enabled){
                if(!Path.IsPathRooted(executable)||!File.Exists(executable))throw new ArgumentException("Choose an existing executable for startup.");
                command=Command(executable);
                if(command.Length>260)throw new ArgumentException("The Windows startup command is longer than 260 characters.");
                if(Directory.Exists(legacy))throw new IOException("The old startup entry is a directory and cannot be replaced.");
            }
            using(var key=enabled?Registry.CurrentUser.CreateSubKey(registryPath):Registry.CurrentUser.OpenSubKey(registryPath,true)){
                if(key==null){if(File.Exists(legacy))File.Delete(legacy);return;}
                object previous=key.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                var kind=previous==null?RegistryValueKind.String:key.GetValueKind(Name);
                string existing=previous as string;
                bool same=kind==RegistryValueKind.String&&Matches(existing,command);
                bool changed=enabled?!same:previous!=null;
                if(changed){if(enabled)key.SetValue(Name,command,RegistryValueKind.String);else key.DeleteValue(Name,false);}
                try {if(File.Exists(legacy))File.Delete(legacy);}
                catch(Exception failure){
                    if(changed)try{if(previous==null)key.DeleteValue(Name,false);else key.SetValue(Name,previous,kind);}
                    catch(Exception rollback){throw new IOException("Startup cleanup and registry rollback failed.",new AggregateException(failure,rollback));}
                    throw;
                }
            }
        }
    }
}
