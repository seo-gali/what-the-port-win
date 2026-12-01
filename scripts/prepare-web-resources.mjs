import fs from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import {loadIntegrity} from './verify-resources.mjs';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const integrity=loadIntegrity(root);
integrity.verify();
const write=(file,text)=>fs.writeFileSync(path.join(root,file),text.replace(/\r\n/g,'\n'));
const manifest=fs.readFileSync(path.join(root,'assets/resource-integrity.json'),'utf8');
write('assets/resource-integrity.json',manifest);
write('docs/assets/resource-integrity.json',manifest);
for(const file of ['site.js','resource-loader.js','site.css','home.css'])write('docs/assets/'+file,fs.readFileSync(path.join(root,'docs/assets',file),'utf8'));
const hash=file=>'sha256-'+createHash('sha256').update(fs.readFileSync(path.join(root,'docs',file))).digest('base64');
for(const name of ['index.html','guide.html','license.html','404.html']){
 let html=fs.readFileSync(path.join(root,'docs',name),'utf8');
 html=html.replace(/<(script|link)\b[^>]*>/g,tag=>{
  const reference=tag.match(/(?:src|href)="([^"]+)"/)?.[1];
  if(!reference||(!tag.startsWith('<script')&&!/rel="stylesheet"/.test(tag)))return tag;
  const asset=reference.replace(/^\/what-the-port-win\//,'').split('?')[0];
  if(!['assets/site.js','assets/resource-loader.js','assets/site.css','assets/home.css'].includes(asset))throw Error('Unrecorded web code: '+asset);
  tag=tag.replace(/\s(?:integrity|crossorigin|data-manifest-integrity)="[^"]*"/g,'');
  const loader=asset.endsWith('/resource-loader.js')?' data-manifest-integrity="'+hash('assets/resource-integrity.json')+'"':'';
  return tag.slice(0,-1)+' integrity="'+hash(asset)+'" crossorigin="anonymous"'+loader+'>';
 });
 write('docs/'+name,html);
}
console.log('Prepared verified web assets and SRI metadata.');