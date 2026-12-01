import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {loadIntegrity} from './verify-resources.mjs';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const fixture=fs.mkdtempSync(path.join(root,'artifacts/resource-tests-'));
const approved=loadIntegrity(root);
let passed=0;
try{
 for(const folder of approved.manifest.managedDirectories)fs.cpSync(path.join(root,folder),path.join(fixture,folder),{recursive:true});
 const manifest=path.join(fixture,'assets/resource-integrity.json');
 fs.writeFileSync(manifest,JSON.stringify(approved.manifest));
 function verifyPS(){execFileSync('powershell',['-NoProfile','-ExecutionPolicy','Bypass','-File',path.join(root,'scripts/verify-resources.ps1'),'-RootDirectory',fixture],{windowsHide:true,stdio:'pipe'});}
 function test(name,mutate,restore){
  mutate();
  try{assert.throws(()=>loadIntegrity(fixture).verify());assert.throws(verifyPS);passed+=2;console.log('PASS Node/PowerShell: '+name);}
  finally{restore();}
 }
 assert.equal(loadIntegrity(fixture).verify(),34);verifyPS();passed+=2;
 for(const name of ['assets/fonts/Geist-Regular.ttf','docs/assets/images/hero-servers.webp']){
  const file=path.join(fixture,name),bytes=fs.readFileSync(file),changed=Buffer.from(bytes);changed[changed.length-1]^=1;
  test('modified '+name,()=>fs.writeFileSync(file,changed),()=>fs.writeFileSync(file,bytes));
 }
 const font=path.join(fixture,'assets/fonts/Geist-Regular.ttf'),bytes=fs.readFileSync(font);
 test('missing font',()=>fs.unlinkSync(font),()=>fs.writeFileSync(font,bytes));
 const extra=path.join(fixture,'assets/fonts/unrecorded.ttf');
 test('unrecorded font',()=>fs.writeFileSync(extra,'fixture'),()=>fs.unlinkSync(extra));
 test('missing hash',()=>{const m=structuredClone(approved.manifest);delete m.files[0].sha256;fs.writeFileSync(manifest,JSON.stringify(m));},()=>fs.writeFileSync(manifest,JSON.stringify(approved.manifest)));
 test('unsafe path',()=>{const m=structuredClone(approved.manifest);m.files[0].path='../outside.ttf';fs.writeFileSync(manifest,JSON.stringify(m));},()=>fs.writeFileSync(manifest,JSON.stringify(approved.manifest)));
 assert(loadIntegrity(fixture).read('assets/fonts/Geist-Regular.ttf').equals(bytes));passed++;
 console.log(passed+' resource checks passed');
}finally{
 const resolved=fs.realpathSync(fixture),parent=fs.realpathSync(path.join(root,'artifacts'));
 if(path.dirname(resolved)!==parent||!path.basename(resolved).startsWith('resource-tests-'))throw Error('Unexpected fixture path');
 fs.rmSync(resolved,{recursive:true});
}