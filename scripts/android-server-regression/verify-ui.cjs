// Load the actual packaged page and Android bridge, with delayed read-only APIs.
const {chromium}=require(process.env.PLAYWRIGHT_MODULE || 'C:/Users/19508/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/playwright');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'../..'),out=process.argv[2]||path.join(root,'work/android-responsiveness/ui-results.json');
const activity=fs.readFileSync(path.join(root,'android/NoaDex.Android/MainActivity.cs'),'utf8');
const bridge=activity.match(/private const string BridgeScript\s*=\s*"""([\s\S]*?)""";/)[1];
(async()=>{
 const browser=await chromium.launch({channel:'msedge',headless:true});
 const errors=[],writes=[],active={},max={},counts={};
 try{
  const page=await browser.newPage({viewport:{width:390,height:844}});page.on('pageerror',e=>errors.push(e.message));
  await page.addInitScript(bridge);
  await page.route('**/*',async route=>{
   const req=route.request(),url=new URL(req.url()),p=url.pathname;
   if(url.origin!=='http://noadex.test')throw new Error('Unexpected external request '+req.url());
   if(p.startsWith('/api/')){
    if(req.method()!=='GET'&&p!=='/api/visual/options')writes.push(p);
    counts[p]=(counts[p]||0)+1;active[p]=(active[p]||0)+1;max[p]=Math.max(max[p]||0,active[p]);
    try{
     let data={};
     if(p==='/api/templates')data={vaultCount:2494,prebuild:{running:false,status:'Idle'}};
     if(p==='/api/visual/options')data={available:false,legalMoves:[],recommendedItems:[],message:'Isolated test'};
     if(p==='/api/vault'){
      const offset=+(url.searchParams.get('offset')||0);
      data={totalVaultFiles:2494,totalMatched:2494,offset,limit:50,items:Array.from({length:50},(_,i)=>({fileName:`${String(i+offset+1).padStart(4,'0')}_00_PK8_TEST.pk8`,species:i+offset+1,speciesName:'Test '+(i+offset+1),speciesNameEn:'Test',originGame:'SW',originGen:8,gen:8,ballZh:'Test Ball',isShiny:false,ribbonsCount:0}))};
     }
     if(p==='/api/swsh/netinfo')data={ip:'192.168.1.2',iface:'wlan0',source:'test'};
     if(p==='/api/swsh/status'){
      await new Promise(r=>setTimeout(r,700));data={success:true,available:true,data:{running:false,queue:[],index:0,logs:[],idleSeconds:600}};
     }
     if(p==='/api/swsh/received/list'){await new Promise(r=>setTimeout(r,700));data={success:true,items:[]};}
     if(p==='/api/lan/presets')data=[];
     if(p==='/api/lan/status')data={available:false,running:false,logs:[]};
     await route.fulfill({contentType:'application/json',body:JSON.stringify(data)});
    }finally{active[p]--;}
    return;
   }
   const filename=path.resolve(root,'wwwroot','.'+(p==='/'?'/index.html':p));
   assert(filename.startsWith(path.join(root,'wwwroot')+path.sep));
   const ext=path.extname(filename),types={'.js':'text/javascript','.css':'text/css','.html':'text/html','.json':'application/json','.webp':'image/webp','.png':'image/png','.svg':'image/svg+xml'};
   if(!fs.existsSync(filename))return route.fulfill({status:404,body:''});
   return route.fulfill({contentType:types[ext]||'application/octet-stream',body:fs.readFileSync(filename)});
  });
  await page.goto('http://noadex.test/');await page.waitForSelector('html[data-preview-ready="true"]');
  await page.locator('#tabVault').click();await page.waitForFunction(()=>document.querySelectorAll('#vaultTbody tr').length===50);
  await page.evaluate(()=>vaultNextPage());await page.waitForFunction(()=>document.querySelector('#vaultTbody').textContent.includes('Test 51'));
  await page.locator('#tabLan').click();
  await page.evaluate(()=>{for(let i=0;i<15;i++){swshInit();swshRefresh();swshRefreshReceived();}});
  await page.locator('#tabVisual').click();
  await page.waitForFunction(()=>document.body.dataset.mode==='visual');
  await page.waitForTimeout(1000);
  assert.equal(await page.evaluate(()=>swshState.timer),null,'Late initialization restarted polling outside LAN');
  assert.equal(max['/api/swsh/status'],1);assert.equal(max['/api/swsh/received/list'],1);
  assert.equal(counts['/api/swsh/status'],1);assert.equal(counts['/api/swsh/received/list'],1);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),true);
  await page.locator('#tabLan').click();await page.waitForTimeout(950);
  assert.equal(await page.evaluate(()=>!!swshState.timer),true,'Visible LAN did not restart polling');
  await page.locator('#tabVault').click();await page.waitForTimeout(100);
  assert.equal(await page.evaluate(()=>swshState.timer),null);
  assert.deepEqual(errors,[]);assert.deepEqual(writes,[]);
  fs.writeFileSync(out,JSON.stringify({errors,writes,maxConcurrent:max,requestCounts:counts,checks:['vault pagination','15 repeated LAN reads coalesced','tab navigation during slow status','late initialization leaves polling stopped outside LAN','visible LAN polling resumes','390px no overflow']},null,2));
  console.log('Android bridge and tab responsiveness UI checks passed.');
 }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
