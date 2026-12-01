import fs from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';

export function loadIntegrity(root){
 const manifest=JSON.parse(fs.readFileSync(path.join(root,'assets/resource-integrity.json'),'utf8'));
 if(manifest.schema!==1||!Array.isArray(manifest.files)||!manifest.files.length)throw Error('Invalid resource integrity manifest');
 const entries=new Map(),names=new Set();
 function local(name){
  if(typeof name!=='string'||name.includes('\\')||name.split('/').some(p=>!p||p==='.'||p==='..')||path.isAbsolute(name))throw Error('Invalid resource path');
  let current=root;
  for(const part of name.split('/')){current=path.join(current,part);if(fs.lstatSync(current).isSymbolicLink())throw Error('Resource link is not allowed: '+name);}
  return current;
 }
 for(const e of manifest.files){
  if(typeof e.path!=='string'||names.has(e.path.toLowerCase())||!/^[a-f0-9]{64}$/.test(e.sha256)||!Number.isSafeInteger(e.bytes)||e.bytes<=0||!e.source||!e.revision)throw Error('Invalid resource integrity record');
  names.add(e.path.toLowerCase());entries.set(e.path,e);
 }
 function read(name){
  const e=entries.get(name);if(!e)throw Error('Unrecorded resource: '+name);
  const file=local(name);if(!fs.statSync(file).isFile()||fs.statSync(file).size!==e.bytes)throw Error('Resource size mismatch: '+name);
  const bytes=fs.readFileSync(file);
  if(createHash('sha256').update(bytes).digest('hex')!==e.sha256)throw Error('Resource hash mismatch: '+name);
  return bytes;
 }
 function verify(){
  for(const name of entries.keys())read(name);
  for(const dir of manifest.managedDirectories){
   for(const name of fs.readdirSync(local(dir))){const relative=dir+'/'+name;if(!entries.has(relative))throw Error('Unrecorded resource: '+relative);local(relative);}
  }
  return entries.size;
 }
 return {manifest,entries,read,verify};
}
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
if(process.argv[1]&&path.resolve(process.argv[1])===fileURLToPath(import.meta.url))console.log('Verified '+loadIntegrity(root).verify()+' pinned resources.');