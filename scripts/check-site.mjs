import fs from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawn,execFileSync} from 'node:child_process';
import {loadIntegrity} from './verify-resources.mjs';
const project = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
loadIntegrity(project).verify();
// Reproduce GitHub project Pages, including nested 404 URLs.
const origin = `http://127.0.0.1:${process.argv[2] || 4173}`;
const base = origin + '/what-the-port-win';
const output = process.argv[3] || path.join(project, 'artifacts');
const screenshots = path.join(output, 'site-screenshots');
const secretReport=JSON.parse(execFileSync(process.execPath,[path.join(project,'scripts/check-secrets.mjs')],{cwd:project,windowsHide:true,encoding:'utf8',maxBuffer:1024*1024}));
await fs.mkdir(path.join(project,'artifacts'),{recursive:true});
const profile=await fs.mkdtemp(path.join(project,'artifacts/site-browser-qa-'));
const browser=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--no-sandbox','--disable-gpu','--disable-software-rasterizer','--no-first-run','--no-default-browser-check','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{windowsHide:true,stdio:'ignore'});
let devtools;
for(let i=0;i<60;i++){try{const port=(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0].trim();devtools='http://127.0.0.1:'+port;await fetch(devtools+'/json/version');break;}catch{await new Promise(r=>setTimeout(r,250));}}
if(!devtools){browser.kill();throw new Error('Test browser did not start.');}
const target=await (await fetch(devtools+'/json/new?about:blank',{method:'PUT'})).json();
const socket=new WebSocket(target.webSocketDebuggerUrl);
await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
let sequence=0;const pending=new Map();
socket.addEventListener('message',event=>{const value=JSON.parse(event.data);if(!value.id)return;const item=pending.get(value.id);if(!item)return;pending.delete(value.id);value.error?item.reject(new Error(value.error.message)):item.resolve(value.result);});
function call(method,params={}){return new Promise((resolve,reject)=>{const id=++sequence;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});}
async function evaluate(expression){const r=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw new Error(JSON.stringify(r.exceptionDetails));return r.result.value;}
async function navigate(route,width,height){await call('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<=430});await call('Emulation.setTouchEmulationEnabled',{enabled:width<=430});await call('Page.navigate',{url:base+route});for(let i=0;i<30;i++){await new Promise(r=>setTimeout(r,100));if(await evaluate('document.readyState === "complete" && !!document.querySelector("main")'))break;}await evaluate('window.resourcesReady ?? true');await evaluate('document.fonts.ready');await evaluate('Promise.all([...document.images].filter(i=>i.hasAttribute("src")).map(i=>{i.loading="eager";return i.decode().catch(()=>{});})).then(()=>true)');}
async function key(key,code,vk){await call('Input.dispatchKeyEvent',{type:'keyDown',key,code,windowsVirtualKeyCode:vk,text:key==='Enter'?'\r':undefined});await call('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode:vk});}
async function captureViewport(name){const screenshot=await call('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});await fs.mkdir(screenshots,{recursive:true});await fs.writeFile(path.join(screenshots,name+'.png'),Buffer.from(screenshot.data,'base64'));}
async function downloadedFile(selector,filename){
 const folder=path.join(profile,'downloads');await fs.mkdir(folder,{recursive:true});
 await call('Page.setDownloadBehavior',{behavior:'allow',downloadPath:folder});
 await evaluate(`document.querySelector(${JSON.stringify(selector)}).focus()`);await key('Enter','Enter',13);
 for(let attempt=0;attempt<50;attempt++){
  try{return await fs.readFile(path.join(folder,filename));}catch(error){if(error.code!=='ENOENT')throw error;}
  await new Promise(resolve=>setTimeout(resolve,100));
 }
 throw new Error('Expected download '+filename+'; found '+(await fs.readdir(folder)).join(', '));
}
let passed=0;const results=[];
function check(name,ok){results.push({name,passed:!!ok});if(!ok)throw new Error('FAIL '+name);passed++;console.log('PASS '+name);}
try{
check('repository secret scan has no detected credentials',secretReport.findings.length===0);
await call('Page.enable');await call('Runtime.enable');await call('Accessibility.enable');
const publicBase='https://seo-gali.github.io/what-the-port-win/';
await call('Emulation.setScriptExecutionDisabled',{value:true});
for(const route of ['/','/guide.html','/license.html']){
 const response=await fetch(base+route,{redirect:'manual'}),html=await response.text();
 check(route+' returns complete HTML without redirects or index-blocking headers',response.status===200&&/<main\b/.test(html)&&/<h1\b/.test(html)&&!/(?:noindex|none)/i.test(response.headers.get('x-robots-tag')||''));
 await navigate(route,390,844);
 check(route+' is readable without JavaScript',await evaluate('document.querySelector("main").innerText.trim().length>300 && document.querySelectorAll("h1").length===1 && !!document.querySelector("main a[href]")'));
 const expected=publicBase+(route==='/'?'':route.slice(1));
 check('[CANONICAL] '+route+' has one canonical URL',await evaluate(`[...document.querySelectorAll('link[rel="canonical"]')].length===1 && document.querySelector('link[rel="canonical"]').href===${JSON.stringify(expected)}`));
 check(route+' permits indexing and link following',await evaluate(`![...document.querySelectorAll('meta[name]')].some(m=>/^(robots|googlebot)$/i.test(m.name)&&/(?:noindex|nofollow|none)/i.test(m.content))`));
}
await call('Emulation.setScriptExecutionDisabled',{value:false});
const sitemapResponse=await fetch(base+'/sitemap.xml',{redirect:'manual'}),sitemap=await sitemapResponse.text();
check('sitemap returns XML without redirects',sitemapResponse.status===200&&sitemapResponse.headers.get('content-type')?.includes('xml'));
const sitemapUrls=await evaluate(`(()=>{const xml=new DOMParser().parseFromString(${JSON.stringify(sitemap)},'application/xml');if(xml.querySelector('parsererror'))throw new Error('Invalid sitemap XML');return [...xml.querySelectorAll('url > loc')].map(n=>n.textContent);})()`);
check('sitemap contains exactly the canonical public pages',JSON.stringify(sitemapUrls.slice().sort())===JSON.stringify([publicBase,publicBase+'guide.html',publicBase+'license.html'].sort()));
for(const file of (await fs.readdir(path.join(project,'docs'),{recursive:true})).filter(file=>file.endsWith('.html'))){
 const html=await fs.readFile(path.join(project,'docs',file),'utf8');
 check(file+' has no accidental noindex',file==='404.html'||!/<meta\b[^>]*\bcontent=["'][^"']*\b(?:noindex|none)\b/i.test(html));
}
const missingResponse=await fetch(base+'/missing/deep/page',{redirect:'manual'}),missingHtml=await missingResponse.text();
check('nested 404 keeps status, noindex and working recovery links',missingResponse.status===404&&missingHtml.includes('content="noindex"')&&missingHtml.includes('/what-the-port-win/index.html#download')&&!/http-equiv=["']refresh/i.test(missingHtml));
await navigate('/',390,1000);
check('approved browser resources pass integrity checks',await evaluate('window.resourcesReady'));
const hero=await evaluate('(()=>{const i=document.querySelector(".server-art");return {src:new URL(i.dataset.resourceSrc,document.baseURI).href,width:i.naturalWidth,height:i.naturalHeight,loading:i.loading,priority:i.fetchPriority};})()');
const heroResponse=await fetch(hero.src);const heroBytes=(await heroResponse.arrayBuffer()).byteLength;
check('hero image stays within 1 MiB with an image MIME',heroResponse.ok&&heroResponse.headers.get('content-type')?.startsWith('image/')&&heroBytes<=1024*1024);
check('hero keeps its dimensions and loads with first-screen priority',hero.width===1448&&hero.height===1086&&hero.loading!=='lazy'&&hero.priority==='high');
await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
for(const width of [1440,1024,768,430,390,360,320])for(const route of ['/','/guide.html','/license.html','/missing/deep/page']){
  await navigate(route,width,1000);
  const info=await evaluate(`({width:innerWidth,scroll:document.documentElement.scrollWidth,body:document.body.scrollWidth,title:document.title,lang:document.documentElement.lang,main:!!document.querySelector('main'),h1:document.querySelectorAll('h1').length,description:!!document.querySelector('meta[name=description]')?.content,images:[...document.images].filter(i=>i.hasAttribute('src')).every(i=>i.hasAttribute('alt')&&i.complete&&i.naturalWidth>0)})`);
  check(route+' no horizontal overflow at '+width,info.scroll<=width&&info.body<=width);
  check(route+' semantic page and loaded alt images at '+width,info.lang==='ko'&&info.main&&info.h1===1&&info.description&&info.images&&info.title.includes('Windows'));
  if(route==='/'){
    check('tab orientation matches visible layout at '+width,await evaluate(`(()=>{
      const tabs=document.querySelector('[role=tablist]');
      const horizontal=getComputedStyle(tabs).flexDirection==='row';
      return tabs.getAttribute('aria-orientation')===(horizontal?'horizontal':'vertical');
    })()`));
  }
  if(route==='/guide.html'){
    check('keyboard shortcuts stay on one line at '+width,await evaluate(`
      [...document.querySelectorAll('#keyboard kbd')].every(key =>
        key.getClientRects().length===1 && key.getBoundingClientRect().right<=key.closest('td').getBoundingClientRect().right)
    `));
  }
  await evaluate('window.scrollTo({top:600,behavior:"instant"})');
  check(route+' header follows scroll at '+width,await evaluate('Math.abs(document.querySelector(".site-header").getBoundingClientRect().top)<1'));
  await evaluate('window.scrollTo({top:0,behavior:"instant"})');
  if(width===1440||width===390){
    if(route==='/guide.html'){
      const images=await evaluate(`(async () => {
        const visible=[...document.querySelectorAll('img[data-resource-src]')].filter(img=>
          !img.closest('details:not([open])') && img.getClientRects().length);
        for (const img of visible) {
          img.scrollIntoView({block:'center',behavior:'instant'});
          for(let retry=0;retry<100&&!img.src;retry++)await new Promise(resolve=>setTimeout(resolve,20));
          if(!img.src)throw Error('Scrolling did not load '+img.dataset.resourceSrc);
          await img.decode();
        }
        window.scrollTo({top:0,behavior:'instant'});
        await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
        return visible.length>=5&&visible.every(img=>img.naturalWidth>0);
      })()`);
      check('visible guide images load as the user scrolls at '+width,images);
    }
    const layout=await call('Page.getLayoutMetrics');
    const screenshot=await call('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:{x:0,y:0,width,height:layout.cssContentSize.height,scale:1}});
    await fs.mkdir(screenshots,{recursive:true});
    const page=route==='/'?'home':route.includes('missing')?'404':path.basename(route,'.html');
    await fs.writeFile(path.join(screenshots,`${page}-${width}.png`),Buffer.from(screenshot.data,'base64'));
    await captureViewport(`${page}-${width}-top`);
  }
}
for (const width of [1440,390]) {
  await navigate('/',width,900);
  check('hero has no falsely selected navigation at '+width,await evaluate('!document.querySelector("#main-nav [aria-current]")'));
  for (const id of ['preview','features','download','features','preview']) {
    await evaluate(`window.scrollTo({top:document.getElementById('${id}').getBoundingClientRect().top+scrollY-document.querySelector('.site-header').offsetHeight-24,behavior:'instant'})`);
    await evaluate('new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))');
    check('scroll follows '+id+' at '+width,await evaluate(`document.querySelectorAll('#main-nav [aria-current]').length===1 && document.querySelector('#main-nav [aria-current]')?.hash==='#${id}'`));
    check('scroll keeps URL and focus at '+width,await evaluate('location.hash === "" && document.activeElement.tagName === "BODY"'));
  }
  if(width===1440)await captureViewport('home-current-section-desktop');
  if(width===390){
    await evaluate('document.querySelector(".menu-toggle").click()');
    await evaluate('new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))');
    check('mobile menu exposes current section',await evaluate('document.querySelector("#main-nav").classList.contains("is-open") && document.querySelector("#main-nav [aria-current]")?.hash==="#preview"'));
    await captureViewport('home-current-section-mobile');
    await evaluate('document.querySelector("#main-nav a[href=\\"#download\\"]").click()');
    await evaluate('new Promise(resolve=>setTimeout(resolve,150))');
    check('mobile anchor closes menu and updates current section',await evaluate('!document.querySelector("#main-nav").classList.contains("is-open") && document.querySelector("#main-nav [aria-current]")?.hash==="#download" && document.getElementById("download").getBoundingClientRect().top>=document.querySelector(".site-header").getBoundingClientRect().bottom'));
  }
  await evaluate('window.scrollTo({top:0,behavior:"instant"})');
  await evaluate('new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))');
  check('returning to hero clears selected navigation at '+width,await evaluate('!document.querySelector("#main-nav [aria-current]")'));
}
await navigate('/#features',1440,900);
await evaluate('new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))');
check('[NAV] direct anchor URL selects matching navigation',await evaluate('document.querySelector("#main-nav [aria-current]")?.hash==="#features"'));
await navigate('/',390,844);
await key('Tab','Tab',9);check('first keyboard stop is skip link',await evaluate('document.activeElement.classList.contains("skip-link")'));
await key('Enter','Enter',13);check('skip link moves to main',await evaluate('document.activeElement.id === "main"'));
await evaluate('document.querySelector(".menu-toggle").focus()');await key('Enter','Enter',13);
check('mobile menu opens with Enter',await evaluate('document.querySelector(".menu-toggle").getAttribute("aria-expanded")==="true" && getComputedStyle(document.getElementById("main-nav")).display!=="none"'));
await key('Tab','Tab',9);check('mobile nav is keyboard reachable',await evaluate('document.getElementById("main-nav").contains(document.activeElement)'));
await key('Escape','Escape',27);check('Escape closes menu and restores focus',await evaluate('document.activeElement.classList.contains("menu-toggle") && document.activeElement.getAttribute("aria-expanded")==="false"'));
await evaluate('document.getElementById("tab-list").focus()');await key('ArrowDown','ArrowDown',40);
check('arrow key selects next preview tab and panel',await evaluate('document.activeElement.id==="tab-detail" && document.getElementById("tab-detail").getAttribute("aria-selected")==="true" && !document.getElementById("panel-detail").hidden && document.getElementById("panel-list").hidden'));
await key('End','End',35);check('End selects last preview tab',await evaluate('document.activeElement.id==="tab-settings"'));
await call('Emulation.setEmulatedMedia',{features:[{name:'forced-colors',value:'active'}]});
try{
 check('high contrast keeps the homepage heading readable',await evaluate('getComputedStyle(document.querySelector(".hero h1 span")).color===getComputedStyle(document.body).color'));
 check('high contrast distinguishes the selected tab using system colors',await evaluate('(()=>{const a=getComputedStyle(document.querySelector(".view-tabs [aria-selected=true]")),b=getComputedStyle(document.querySelector(".view-tabs [aria-selected=false]"));return parseFloat(a.borderLeftWidth)>0&&a.borderLeftStyle==="solid"&&a.backgroundColor!==b.backgroundColor&&a.color!==a.backgroundColor;})()'));
 await captureViewport('home-forced-colors');
}finally{await call('Emulation.setEmulatedMedia',{features:[]});}
const tree=await call('Accessibility.getFullAXTree');
check('screen reader tree exposes menu and screenshot text',tree.nodes.some(n=>n.role?.value==='button'&&n.name?.value.includes('메뉴'))&&tree.nodes.some(n=>n.role?.value==='image'&&n.name?.value.includes('설정 화면')));
await navigate('/guide.html',390,844);
check('guide serves readable Korean UTF-8 instructions',await evaluate('document.querySelector("main h1").textContent === "사용 가이드" && document.querySelector("#start").textContent.includes("앱 종료") && !document.querySelector("main").textContent.includes("??") && !document.querySelector("main").textContent.includes("\uFFFD")'));
const lazyShot='img[data-resource-src$="/settings-en.png"]';
check('collapsed guide screenshot stays unfetched on first view',await evaluate('!document.querySelector('+JSON.stringify(lazyShot)+').hasAttribute("src")&&!performance.getEntriesByType("resource").some(r=>r.name.endsWith("/settings-en.png"))'));
await evaluate('(()=>{const image=document.querySelector('+JSON.stringify(lazyShot)+');image.closest("details").open=true;image.scrollIntoView({behavior:"instant"});})()');
for(let i=0;i<30&&!await evaluate('document.querySelector('+JSON.stringify(lazyShot)+').src.startsWith("blob:")');i++)await new Promise(r=>setTimeout(r,50));
check('opening a collapsed screenshot loads verified bytes only when visible',await evaluate('document.querySelector('+JSON.stringify(lazyShot)+').decode().then(()=>true,()=>false)'));
await evaluate('document.querySelector('+JSON.stringify(lazyShot)+').closest("details").open=false;window.scrollTo({top:0,behavior:"instant"});');
check('guide keeps its page navigation selected',await evaluate('document.querySelector("#main-nav [aria-current=page]")?.getAttribute("href")==="guide.html"'));
await evaluate('document.querySelector(".guide-toc a[href$=links]").click()');
await new Promise(r=>setTimeout(r,650));
check('guide anchors clear the sticky header',await evaluate('document.getElementById("links").getBoundingClientRect().top >= document.querySelector(".site-header").getBoundingClientRect().bottom'));
await captureViewport('guide-links-mobile');
check('guide selection survives scrolling',await evaluate('document.querySelector("#main-nav [aria-current=page]")?.getAttribute("href")==="guide.html"'));
await evaluate('document.querySelector("#links [data-lightbox]").focus()');await key('Enter','Enter',13);
check('mobile screenshot opens at full size with contained horizontal scrolling',await evaluate('document.querySelector("dialog").open && document.activeElement.classList.contains("lightbox-close") && document.documentElement.scrollWidth<=innerWidth'));
await evaluate('document.querySelector("dialog img").decode()');
check('enlarged screenshot keeps its readable native width',await evaluate('document.querySelector("dialog img").getBoundingClientRect().width===document.querySelector("dialog img").naturalWidth'));
await captureViewport('guide-image-mobile');
await key('Escape','Escape',27);
check('screenshot Escape restores focus to its link',await evaluate('!document.querySelector("dialog").open && document.activeElement.matches("#links [data-lightbox]")'));
await navigate('/license.html',390,844);
const legal=await fs.readFile(path.join(project,'LICENSE'),'utf8');
check('styled license preserves the complete original text',(await evaluate('document.querySelector(".license-copy").textContent')).replace(/\r\n/g,'\n').trim()===legal.replace(/\r\n/g,'\n').trim());
await navigate('/license.html',390,844);
check('font license link uses only verified bytes',await evaluate('document.querySelector(\'a[download="OFL.txt"]\').href.startsWith("blob:")'));
check('Chrome saves the pinned font license unchanged',(await downloadedFile('a[download="OFL.txt"]','OFL.txt')).equals(loadIntegrity(project).read('docs/assets/fonts/OFL.txt')));
for(const route of ['/','/guide.html','/license.html','/404.html']){
 const response=await fetch(base+route);const html=await response.text();
 const policy=html.match(/<meta\b[^>]*http-equiv="Content-Security-Policy"[^>]*content="([^"]+)"/i)?.[1];
 check(route+" includes a portable CSP without unsafe script execution",!!policy&&policy.includes("script-src 'self'")&&policy.includes("connect-src 'self'")&&policy.includes("form-action 'none'")&&!/unsafe-inline|unsafe-eval|frame-ancestors/.test(policy));
 for(const tag of html.match(/<(?:script|link)\b[^>]*>/g)||[]){
  if((tag.startsWith('<script')&&/\bsrc=/.test(tag))||/rel="stylesheet"/.test(tag))check(route+' has pinned SRI for '+tag.match(/(?:src|href)="([^"]+)"/)[1],/\bintegrity="sha256-[A-Za-z0-9+/]{43}="/.test(tag));
 }
 check(route+" includes no-referrer metadata",/<meta\b[^>]*name="referrer"[^>]*content="no-referrer"/i.test(html));
 check(route+' restrictive preview headers',response.headers.get('content-security-policy')?.includes("object-src 'none'")&&response.headers.get('x-content-type-options')==='nosniff');
 const references=[...html.matchAll(/(?:href|src)="([^"]+)"/g)].map(m=>m[1]);
 for(const reference of [...new Set(references)]){
  const url=new URL(reference,base+route);if(url.origin!==new URL(base).origin)continue;
  const checkResponse=await fetch(url,{method:'HEAD'});check('local link '+route+' → '+reference,checkResponse.ok);
  if(url.hash){const body=await(await fetch(url)).text();check('anchor '+reference,body.includes('id="'+decodeURIComponent(url.hash.slice(1))+'"'));}
 }
}
// Use a separate server without CSP headers to prove that the shipped meta policy is effective.
const {createServer}=await import('node:http');
const sourcePolicy=(await fs.readFile(path.join(project,'docs/index.html'),'utf8')).match(/<meta\b[^>]*http-equiv="Content-Security-Policy"[^>]*content="([^"]+)"/i)[1];
let forbiddenRequests=0;
const policyFixture=createServer((req,res)=>{
 if(req.url.startsWith('/blocked'))forbiddenRequests++;
 res.setHeader('Content-Type','text/html; charset=utf-8');
 res.end('<!doctype html><html><head>'+(req.url==='/protected'?'<meta http-equiv="Content-Security-Policy" content="'+sourcePolicy+'">':'')+'</head><body><script>window.inlineProbe=true</script><form action="/blocked-form"><button>Submit</button></form></body></html>');
});
await new Promise(resolve=>policyFixture.listen(0,'127.0.0.1',resolve));
const probeOrigin='http://127.0.0.1:'+policyFixture.address().port;
async function visitPolicyProbe(route){await call('Page.navigate',{url:probeOrigin+route});for(let attempt=0;attempt<30;attempt++){await new Promise(r=>setTimeout(r,50));if(await evaluate('location.pathname==='+JSON.stringify(route)+' && document.readyState === "complete"'))return;}throw Error('Policy probe navigation timed out');}
try{
 await visitPolicyProbe('/control');check('CSP control permits the harmless inline probe',await evaluate('window.inlineProbe===true'));
 await visitPolicyProbe('/protected');check('[CSP] shipped meta CSP blocks inline script without preview headers',await evaluate('window.inlineProbe!==true'));
 const rejected=await evaluate("fetch('http://localhost:"+policyFixture.address().port+"/blocked-fetch').then(()=>false,()=>true)");check('shipped meta CSP prevents cross-origin network requests',rejected&&forbiddenRequests===0);
 await evaluate('document.forms[0].requestSubmit()');await new Promise(r=>setTimeout(r,100));check('shipped meta CSP blocks form submission',forbiddenRequests===0&&await evaluate('location.pathname==="/protected"'));
}finally{await call('Page.navigate',{url:'about:blank'});await new Promise(resolve=>{policyFixture.close(resolve);policyFixture.closeAllConnections();});}
// Serve corrupted copies only; never change the approved files or parse a corrupted font.
let altered='';
const resourceFixture=createServer(async(req,res)=>{
 try{
  const name=decodeURIComponent(new URL(req.url,'http://localhost').pathname).slice(1)||'index.html';
  const file=path.resolve(project,'docs',name);
  if(!file.startsWith(path.join(project,'docs')+path.sep)){res.writeHead(403);res.end();return;}
  let bytes=await fs.readFile(file);
  if(name==='index.html'&&altered==='missing-manifest-hash')bytes=Buffer.from(bytes.toString('utf8').replace(/\sdata-manifest-integrity="[^"]+"/,''));
  if(name==='index.html'&&altered==='unrecorded-image')bytes=Buffer.from(bytes.toString('utf8').replace('data-resource-src="assets/images/hero-servers.webp"','data-resource-src="assets/images/unrecorded.webp"'));
  if(name===altered)bytes=Buffer.concat([bytes,Buffer.from(name.endsWith('.js')?'\nwindow.unverifiedScriptRan=true;':name.endsWith('.css')?'\n:root{--unverified-css:loaded}':' ')]);
  res.setHeader('Content-Type',({'.js':'text/javascript','.css':'text/css','.json':'application/json','.ttf':'font/ttf','.webp':'image/webp','.png':'image/png','.html':'text/html; charset=utf-8'})[path.extname(name)]||'text/plain');
  res.end(bytes);
 }catch{res.writeHead(404);res.end();}
});
await new Promise(resolve=>resourceFixture.listen(0,'127.0.0.1',resolve));
try{
 const origin='http://127.0.0.1:'+resourceFixture.address().port;
 for(const name of ['assets/images/hero-servers.webp','assets/fonts/Geist-Regular.ttf','assets/resource-integrity.json','assets/site.js','assets/site.css','missing-manifest-hash','unrecorded-image']){
  altered=name;
  await call('Page.navigate',{url:origin+'/?case='+encodeURIComponent(name)});
  for(let i=0;i<50;i++){await new Promise(r=>setTimeout(r,50));if(await evaluate('location.search==='+JSON.stringify('?case='+encodeURIComponent(name))+' && document.readyState==="complete"'))break;}
  const ready=await evaluate('window.resourcesReady');
  if(name==='missing-manifest-hash'||name==='unrecorded-image')check('browser refuses '+name,ready===false&&await evaluate('!document.querySelector(".server-art").hasAttribute("src")&&!!document.querySelector("[role=alert]")'));
  else if(name.includes('/images/'))check('browser refuses modified image before assigning src',ready===false&&await evaluate('!document.querySelector(".server-art").hasAttribute("src")&&!!document.querySelector("[role=alert]")'));
  else if(name.endsWith('.ttf'))check('browser refuses modified font before FontFace parsing',ready===false&&await evaluate('![...document.fonts].some(f=>f.family==="WtpGeist"&&f.weight==="400")'));
  else if(name.endsWith('.json'))check('browser refuses a manifest with changed bytes',ready===false&&await evaluate('![...document.querySelectorAll("[data-resource-src]")].some(i=>i.hasAttribute("src"))'));
  else if(name.endsWith('.js'))check('[RESOURCE] SRI refuses modified JavaScript',ready===true&&await evaluate('window.unverifiedScriptRan!==true&&!document.documentElement.classList.contains("js")'));
  else check('SRI refuses modified CSS',ready===true&&await evaluate('getComputedStyle(document.documentElement).getPropertyValue("--unverified-css").trim()===""&&getComputedStyle(document.body).fontFamily!=="WtpGeist"'));
 }
}finally{await call('Page.navigate',{url:'about:blank'});await new Promise(resolve=>{resourceFixture.close(resolve);resourceFixture.closeAllConnections();});}
check('custom error page returns HTTP 404',(await fetch(base+'/missing/page')).status===404);
for(const route of ['/.env','/.git/HEAD','/settings.json','/links.json','/admin','/debug']){
 check('private or nonexistent endpoint stays unavailable '+route,(await fetch(base+route,{redirect:'manual'})).status===404);
}
check('preview rejects mutation methods',(await fetch(base+'/',{method:'POST'})).status===405);
check('encoded path traversal is blocked',(await fetch(base+'/%2e%2e%2fREADME.md')).status===403);
check('backslash traversal is blocked',(await fetch(base+'/%2e%2e%5cREADME.md')).status===403);
check('ZIP endpoint returns an attachment',(await fetch(base+'/downloads/WhatThePort-Windows-x64.zip',{method:'HEAD'})).headers.get('content-disposition')?.includes('attachment'));
const {createHash}=await import('node:crypto');
const archive=Buffer.from(await(await fetch(base+'/downloads/WhatThePort-Windows-x64.zip')).arrayBuffer());
const checksum=await(await fetch(base+'/downloads/SHA256SUMS.txt')).text();
check('[CHECKSUM] download matches published SHA-256',checksum.startsWith(createHash('sha256').update(archive).digest('hex')));
const exeResponse=await fetch(base+'/downloads/WhatThePort.exe');
const executable=Buffer.from(await exeResponse.arrayBuffer());
const exeInfo=await(await fetch(base+'/downloads/EXE-INFO.json')).json();
const exeDownloadName=`WhatThePort-v${exeInfo.executable.version}.exe`,zipDownloadName=`WhatThePort-v${exeInfo.executable.version}-Windows-x64.zip`;
check('EXE endpoint returns an executable attachment',exeResponse.ok&&exeResponse.headers.get('content-disposition')?.includes('attachment')&&exeResponse.headers.get('content-type')==='application/octet-stream'&&executable.subarray(0,2).toString()==='MZ');
check('standalone EXE matches checksum and published information',exeInfo.executable.sha256===createHash('sha256').update(executable).digest('hex')&&exeInfo.executable.bytes===executable.length&&checksum.includes(exeInfo.executable.sha256+'  '+exeDownloadName));
await navigate('/',390,844);
check('homepage primary downloads use standalone EXE',await evaluate('[...document.querySelectorAll("main a.button[download]")].length===2 && [...document.querySelectorAll("main a.button[download]")].every(a=>a.getAttribute("href")==="downloads/WhatThePort.exe")'));
check('[FILENAME] homepage EXE download names include the release version',await evaluate(`[...document.querySelectorAll('main a.button[download]')].every(a=>a.download===${JSON.stringify(exeDownloadName)})`));
check('ZIP checksum uses the saved release filename',checksum.includes(createHash('sha256').update(archive).digest('hex')+'  '+zipDownloadName));
check('Chrome saves the release-named EXE with unchanged bytes',(await downloadedFile('main a.button[download]',exeDownloadName)).equals(executable));
await navigate('/guide.html',390,844);
check('guide separates standalone GUI from optional CLI ZIP',await evaluate('document.querySelector("#start ol a").getAttribute("href")==="downloads/WhatThePort.exe" && !!document.querySelector("#cli a[download]")'));
check('guide download names include the release version',await evaluate(`document.querySelector('#start a[download]').download===${JSON.stringify(exeDownloadName)}&&document.querySelector('#cli a[download]').download===${JSON.stringify(zipDownloadName)}`));
check('Chrome saves the release-named ZIP with unchanged bytes',(await downloadedFile('#cli a[download]',zipDownloadName)).equals(archive));
const packageInfo=await(await fetch(base+'/downloads/PACKAGE-INFO.json')).json();
check('published package information matches ZIP',packageInfo.archive.sha256===createHash('sha256').update(archive).digest('hex')&&packageInfo.archive.bytes===archive.length);
const antivirusInfo=await(await fetch(base+'/downloads/ANTIVIRUS-INFO.json')).json();
const expectedAntivirus=new Map([['WhatThePort.exe',exeInfo.executable.sha256],['WhatThePort-Windows-x64.zip',packageInfo.archive.sha256],...packageInfo.binaries.map(binary=>['zip/'+binary.name,binary.sha256])]);
check('published antivirus record matches all five released artifacts',antivirusInfo.releaseVersion===exeInfo.executable.version&&antivirusInfo.files.length===expectedAntivirus.size&&antivirusInfo.files.every(f=>f.sha256===expectedAntivirus.get(f.name)&&expectedAntivirus.delete(f.name))&&expectedAntivirus.size===0);
check('package information uses JSON content type',(await fetch(base+'/downloads/PACKAGE-INFO.json',{method:'HEAD'})).headers.get('content-type')?.includes('application/json'));
for(const file of (await fs.readdir(path.join(project,'docs'))).filter(file=>/^google[0-9a-f]+\.html$/.test(file))){
 const verification=await fetch(base+'/'+file);
 check('Google ownership file remains exact '+file,verification.ok&&(await verification.text()).trim()==='google-site-verification: '+file);
}
check('Pages .nojekyll marker exists',(await fetch(base+'/.nojekyll')).ok);
check('local root remains previewable',(await fetch(origin+'/')).ok);
const routes=[['/',200],['/guide.html',200],['/missing/child',404],['/%ZZ',400]];
const concurrency=32, rounds=8;
const started=performance.now();
let completed=0;
for(let round=0;round<rounds;round++){
  await Promise.all(Array.from({length:concurrency},async (_,index)=>{
    const [route,status]=routes[index%routes.length];
    const response=await fetch(base+route,{signal:AbortSignal.timeout(10000)});
    const body=await response.text();
    if(response.status===status && (status===400 || body.includes('<main')))completed++;
  }));
}
const load={concurrency,rounds,completed,elapsedMs:Math.round(performance.now()-started)};
await fs.writeFile(path.join(output,'preview-load.json'),JSON.stringify(load,null,2)+'\n');
check('concurrent preview requests preserve success and error responses',completed===concurrency*rounds);
await fs.writeFile(path.join(output,'site-checks.json'),JSON.stringify({passed,results},null,2));
console.log(`${passed} site checks passed`);
}finally{socket.close();try{await fetch(devtools+'/json/close/'+target.id);}finally{
  browser.kill();
  const relative=path.relative(path.join(project,'artifacts'),await fs.realpath(profile));
  if(path.dirname(relative)!=='.'||!relative.startsWith('site-browser-qa-'))throw new Error('Unexpected browser profile path; cleanup refused.');
  await fs.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:100});
}}
