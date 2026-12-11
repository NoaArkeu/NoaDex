(()=>{'use strict';const objects=new Map(),original=URL.createObjectURL.bind(URL),revoke=URL.revokeObjectURL.bind(URL);URL.createObjectURL=blob=>{const url=original(blob);objects.set(url,blob);return url};URL.revokeObjectURL=url=>{objects.delete(url);return revoke(url)};
    const save=(name,blob)=>{const reader=new FileReader();reader.onload=()=>NoaDexAndroid.save(name,String(reader.result).split(',')[1]);reader.readAsDataURL(blob)};
    const click=HTMLAnchorElement.prototype.click;HTMLAnchorElement.prototype.click=function(){if(objects.has(this.href)){save(this.download||'NoaDex.bin',objects.get(this.href));return}return click.call(this)};
    addEventListener('DOMContentLoaded',()=>{
    const tabKey='noadex-mobile-tab',modes=['visual','raw','vault','lan'];
    const switchTab=window.switchMode;let current='visual',trail=[];
    if(typeof switchTab==='function'){
      const saved=sessionStorage.getItem(tabKey);if(modes.includes(saved)){current=saved;switchTab(saved);if(saved!=='visual')trail=['visual'];}
      window.switchMode=function(mode){if(!modes.includes(mode))return;if(mode!==current){trail.push(current);if(trail.length>40)trail.shift();current=mode;}sessionStorage.setItem(tabKey,current);return switchTab.apply(this,arguments)};
    }
    window.noadexBack=()=>{
      const dialog=document.querySelector('dialog[open]');if(dialog){dialog.close();return true;}
      const picker=document.querySelector('[role="combobox"][aria-expanded="true"]');
      if(picker){picker.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));picker.blur();return true;}
      if(typeof switchTab==='function'&&trail.length){current=trail.pop();sessionStorage.setItem(tabKey,current);switchTab(current);return true;}
      return false;
    };
    // The library's existing return link must traverse history rather than add
    // another homepage entry which would send the next Back into the library.
    if(typeof switchTab!=='function'){
      const back=e=>{e.preventDefault();if(document.referrer&&new URL(document.referrer).origin===location.origin)history.back();else location.replace('/');};
      document.querySelectorAll('a[href="./index.html"]').forEach(a=>a.onclick=back);
      // A child screen uses an Up arrow in its existing header. Root tabs use
      // Android Back only; there is no extra native toolbar or floating control.
      if(document.body.classList.contains('library-page')){
        const brand=document.querySelector('.studio-brand'),mark=brand?.querySelector('.studio-mark');
        if(brand&&mark){
          brand.id='mobileLibraryBack';brand.setAttribute('aria-label','返回上一页');brand.title='返回上一页';
          const icon=window.NoaDexIcons.create('arrow-left');icon.classList.add('mobile-back-icon');mark.replaceWith(icon);
          document.querySelector('.studio-tools>a[href="./index.html"]')?.remove();
          const style=document.createElement('style');style.textContent='.library-page .studio-brand .mobile-back-icon{box-sizing:border-box;width:44px;height:44px;min-width:44px;padding:9px;border-radius:50%;background:#fff5d929;filter:none}.library-page .studio-brand:active .mobile-back-icon{background:#fff5d966}.library-page .studio-brand:focus-visible{outline:2px solid var(--accent);outline-offset:4px;border-radius:8px}';document.head.append(style);
        }
      }
    }
    // Keep slow status reads from accumulating when a user reopens the LAN tab
    // or a polling interval fires before the previous request has completed.
    for(const name of ['swshRefresh','swshRefreshReceived','swshInit']){
      const original=window[name];if(typeof original!=='function')continue;let pending=null;
      window[name]=function(...args){if(pending)return pending;pending=Promise.resolve().then(()=>original.apply(this,args)).finally(()=>{pending=null});return pending};
    }
    const toggle=window.swshToggleAuto;
    const lanVisible=()=>!document.hidden&&!!document.getElementById('lanPanel')&&!document.getElementById('lanPanel').classList.contains('hidden');
    if(typeof toggle==='function')window.swshToggleAuto=function(){
      if(!lanVisible()){if(swshState.timer){clearInterval(swshState.timer);swshState.timer=null}return}
      return toggle.apply(this,arguments);
    };
    document.addEventListener('visibilitychange',()=>{if(lanVisible())window.swshInit?.();else window.swshToggleAuto?.()});
    const auditDesktop=document.querySelector('button[onclick="runAudit()"]');if(auditDesktop){auditDesktop.disabled=true;auditDesktop.textContent='桌面版45项回归（手机请使用随机抽测）'}
    for(const id of ['lanStartBtn','lanStopBtn']){const control=document.getElementById(id);if(control){control.disabled=true;control.title='Android实验版使用上方局域网直连；不提供Docker公网中继'}}
    const ipInput=document.getElementById('swshOurIp');if(ipInput?.parentElement?.parentElement?.firstChild?.nodeType===3)ipInput.parentElement.parentElement.firstChild.textContent='手机Wi-Fi或热点IP（留空自动探测）';const player=document.getElementById('swshPlayerName');if(player)player.value='NoaDex';
    const panel=document.createElement('div');panel.className='panel';const button=document.createElement('button'),output=document.createElement('pre'),select=document.createElement('select');output.style.whiteSpace='pre-wrap';output.style.overflowWrap='anywhere';select.style.maxWidth='100%';select.setAttribute('aria-label','选择Wi-Fi或热点网卡');select.onchange=()=>{const input=document.querySelector('#swshOurIp');if(input)input.value=select.value};
    button.textContent='刷新手机网络与UDP诊断';button.onclick=async()=>{output.textContent='诊断中…';try{const [net,udp]=await Promise.all([fetch('/api/mobile/networks').then(r=>r.json()),fetch('/api/mobile/udp-test').then(r=>r.json())]);select.replaceChildren();for(const n of net.interfaces){const option=document.createElement('option');option.value=n.ip;option.textContent=n.name+' · '+n.ip+' /'+n.prefixLength;select.append(option)}output.textContent=(udp.passed?'UDP内部回环正常':'UDP异常')+'\n选择手机Wi-Fi或热点网卡。热点/实体Switch仍需实测。';}catch(e){output.textContent=String(e)}};panel.append(select,button,output);document.querySelector('#lanPanel')?.prepend(panel);
    const details=document.createElement('details'),heading=document.createElement('summary'),help=document.createElement('p');
    details.id='mobileTroubleshooting';heading.textContent='故障排查（可选）';help.className='preview-note';
    help.textContent='仅在本地生成异常时使用：检查 3 个固定样例并抽查本地库，不保存精灵或加入交换队列。检查当前配置，请在构筑页点击“合法性检测”。';
    const audit=document.createElement('button'),result=document.createElement('div');audit.id='mobileSelftest';result.id='mobileSelftestResult';result.setAttribute('role','status');result.style.overflowWrap='anywhere';
    audit.textContent='检查本地引擎与数据库';
    const row=(parent,text)=>{const p=document.createElement('p');p.textContent=text;parent.append(p);};
    const names={'Indeedee-F (F)':'爱管侍（雌性）','Ninetales-Alola':'九尾（阿罗拉）','Gholdengo':'赛富豪'};
    audit.onclick=async()=>{
      if(audit.disabled)return;audit.disabled=true;result.replaceChildren();result.setAttribute('aria-busy','true');row(result,'正在检查本地引擎与数据库，请稍候…');
      try{
        const response=await fetch('/api/mobile/selftest',{method:'POST'}),data=await response.json();
        if(!response.ok||data.error)throw new Error(data.error||'检查未完成，请稍后重试');
        if(!Array.isArray(data.reports)||!data.audit||!Array.isArray(data.audit.items))throw new Error('检查结果不完整，请重试');
        result.replaceChildren();row(result,data.allPassed?'检查通过':'检查发现异常');
        row(result,'固定样例：'+data.reports.filter(x=>x.passed).length+' / '+data.reports.length+' 通过');
        for(const r of data.reports){row(result,(names[r.name]||r.name)+'：'+(r.passed?'通过':'未通过')+(r.container?' · '+r.container:''));if(!r.passed)row(result,r.error||(r.summary||[]).join('；')||'样例配置或合法性不符合预期');}
        row(result,'数据库抽查：'+data.audit.passed+' / '+data.audit.total+' 通过，'+data.audit.failed+' 项异常');
        for(const item of data.audit.items.filter(x=>!x.passed))row(result,(item.nameZh||item.fileName||'库文件')+'：'+((item.summary||[]).join('；')||'文件或索引检查未通过'));
        row(result,'抽查结果仅覆盖本次样本。');
      }catch(e){result.replaceChildren();row(result,'检查未完成：'+e.message);}
      finally{audit.disabled=false;result.setAttribute('aria-busy','false');}
    };
    details.append(heading,help,audit,result);panel.append(details);});})();
