using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;

namespace WhatThePort {
    public static class ResourceIntegrity {
        [DataContract] sealed class Manifest {
            [DataMember(Name="files")] public Entry[] Files {get;set;}
        }
        [DataContract] sealed class Entry {
            [DataMember(Name="path")] public string Path {get;set;}
            [DataMember(Name="bytes")] public long Bytes {get;set;}
            [DataMember(Name="sha256")] public string Hash {get;set;}
        }
        static readonly Dictionary<string,Entry> entries=Load();
        static Dictionary<string,Entry> Load(){
            using(var stream=typeof(ResourceIntegrity).Assembly.GetManifestResourceStream("WhatThePort.ResourceIntegrity.json")){
                if(stream==null)throw new IOException("Missing resource integrity manifest.");
                var manifest=(Manifest)new DataContractJsonSerializer(typeof(Manifest)).ReadObject(stream);
                var result=new Dictionary<string,Entry>(StringComparer.Ordinal);
                foreach(var e in manifest.Files){
                    if(String.IsNullOrEmpty(e.Path)||e.Bytes<=0||e.Hash==null||e.Hash.Length!=64||e.Hash.Any(c=>!"0123456789abcdef".Contains(c)))throw new IOException("Invalid resource integrity record.");
                    result.Add(e.Path,e);
                }
                return result;
            }
        }
        public static string[] FontFiles {
            get{return entries.Keys.Where(p=>p.StartsWith("assets/fonts/",StringComparison.Ordinal)&&p.EndsWith(".ttf",StringComparison.Ordinal)).Select(Path.GetFileName).ToArray();}
        }
        public static void Verify(string resource,Stream stream){
            Entry entry;
            if(!entries.TryGetValue(resource,out entry)||stream==null||!stream.CanSeek)throw new IOException("Unrecorded or unreadable resource.");
            if(stream.Length!=entry.Bytes)throw new IOException("Resource size mismatch: "+resource);
            stream.Position=0;
            string hash;
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
            stream.Position=0;
            if(hash!=entry.Hash)throw new IOException("Resource hash mismatch: "+resource);
        }
        public static void VerifyFontDirectory(string directory){
            if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("Resource directory links are not allowed.");
            var expected=entries.Keys.Where(p=>p.StartsWith("assets/fonts/",StringComparison.Ordinal)).Select(Path.GetFileName).ToArray();
            var files=Directory.GetFileSystemEntries(directory);
            if(files.Length!=expected.Length)throw new IOException("Missing or unrecorded font resource.");
            foreach(var file in files){
                var name=Path.GetFileName(file);
                if(!expected.Contains(name,StringComparer.Ordinal)||(File.GetAttributes(file)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new IOException("Unrecorded font resource.");
                // OFL is distributed documentation; the app parses only TTF files.
                if(name.EndsWith(".ttf",StringComparison.Ordinal))using(var stream=File.OpenRead(file))Verify("assets/fonts/"+name,stream);
            }
        }
    }
}