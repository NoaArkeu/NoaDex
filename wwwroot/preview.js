/* Presentation adapter: existing controls, handlers and API calls remain authoritative. */
(() => {
'use strict';
const $ = id => document.getElementById(id);
const ids = ['visualPanel','rawPanel','vaultPanel','lanPanel','showdownPreview','generateActionPanel','speciesInput','natureSelect','inputSet','swshLogBox'];
if (ids.some(id => !$(id))) { console.warn('NoaDex layout skipped: required controls missing.'); return; }
const make = (tag, cls, text) => { const n=document.createElement(tag);if(cls)n.className=cls;if(text)n.textContent=text;return n; };
const icons = {
 build:'<path d="m12 3 2.8 5.7L21 12l-6.2 3.3L12 21l-2.8-5.7L3 12l6.2-3.3Z"/><path d="m12 8 2 4-2 4-2-4Z"/>',
 team:'<rect x="3" y="3" width="7" height="7" rx="2"/><rect x="14" y="3" width="7" height="7" rx="2"/><rect x="3" y="14" width="7" height="7" rx="2"/><rect x="14" y="14" width="7" height="7" rx="2"/>',
 vault:'<path d="M4 5h16v15H4zM3 5l2-3h14l2 3M8 10h8M9 15h6"/>',
 link:'<path d="M8 7h12l-4-4M20 7l-4 4M16 17H4l4-4M4 17l4 4"/>',
 moon:'<path d="M20.8 13A9 9 0 0 1 11 3.2 9 9 0 1 0 20.8 13Z"/>',
 sun:'<circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5"/>'
};
const icon = name => '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">'+icons[name]+'</svg>';
const container=document.querySelector('.container');
const originalHeading=container.querySelector('h1'),originalSub=container.querySelector('p.sub'),settingsPanel=container.querySelector('.panel'),tabs=container.querySelector('.tabs');
const header=make('header','studio-header');
header.innerHTML='<a class="studio-brand" href="./index.html" aria-label="NoaDex 首页"><span class="studio-mark" aria-hidden="true"></span><span class="studio-name">NoaDex<span>诺亚图鉴</span></span></a><div class="studio-tools"><a href="./library.html#forms">专题收藏 ↗</a><a class="legacy-link" href="./legacy.html">经典版</a></div>';
const nav=make('nav','studio-nav');nav.setAttribute('aria-label','主要功能');
const navData=[['tabVisual','精灵构筑','build'],['tabRaw','整队导入','team'],['tabVault','母版图鉴','vault'],['tabLan','局域网交换','link']];
navData.forEach(([id,text,name])=>{const b=$(id);b.innerHTML=icon(name)+'<span>'+text+'</span>';b.setAttribute('aria-label',text);nav.append(b);});
header.insertBefore(nav,header.lastChild);
const theme=make('button','theme-toggle');theme.type='button';theme.setAttribute('aria-label','切换深色与浅色主题');
function setTheme(value){document.documentElement.dataset.theme=value;theme.innerHTML=icon(value==='dark'?'sun':'moon');theme.title=value==='dark'?'使用浅色外观':'使用深色外观';theme.setAttribute('aria-pressed',String(value==='dark'));try{localStorage.setItem('collector-preview-home-theme',value);}catch(_){}}
let preference='light';try{preference=localStorage.getItem('collector-preview-home-theme')||'light';}catch(_){}
setTheme(preference==='dark'?'dark':'light');theme.onclick=()=>setTheme(document.documentElement.dataset.theme==='dark'?'light':'dark');header.lastChild.append(theme);container.prepend(header);
const intro=make('section','studio-intro');intro.innerHTML='<div><h1>构筑你的下一位伙伴<span class="title-dot">.</span></h1><p>从一只精灵到整支队伍，把每一项配置准备好。</p></div><img class="island-companion" src="./assets/island/garden-companion-matted.webp" width="372" height="380" alt="" aria-hidden="true"><div class="studio-page-actions"></div>';
const prompt=tabs.querySelector(':scope > button');if(prompt){prompt.classList.add('prompt-button');prompt.textContent='复制 AI 组队提示词';intro.lastChild.append(prompt);}
originalHeading.replaceWith(intro);originalSub.remove();tabs.remove();
const settings=make('details','preview-settings'),summary=make('summary');summary.innerHTML='<span class="settings-label">母版库与接收存档设置</span><span class="settings-hint">展开设置</span>';
const vaultInfo=$('vaultInfo');if(vaultInfo)summary.insertBefore(vaultInfo,summary.lastChild);settings.append(summary);settingsPanel.before(settings);settings.append(settingsPanel);
const titles=$('visualPanel').querySelectorAll('.section-title>span:first-child');['精灵与生成策略','能力分配','招式与养成'].forEach((t,i)=>{if(titles[i])titles[i].textContent=t;});
const layout=make('div','preview-workspace'),main=make('main','preview-main'),side=make('aside','preview-side');side.setAttribute('aria-label','配置预览与生成操作');
$('visualPanel').before(layout);layout.append(main,side);['visualPanel','rawPanel','vaultPanel','lanPanel'].forEach(id=>main.append($(id)));
const preview=make('section','panel preview-card');
preview.innerHTML='<div class="preview-card-top"><h2>配置预览</h2><span class="preview-shiny"></span></div><div class="preview-identity"><div class="preview-orbit" aria-hidden="true"><div class="preview-ball"><span></span></div></div><div class="preview-species"></div><div class="preview-meta"></div></div><div class="preview-facts"><div><span>等级</span><strong class="preview-level"></strong></div><div><span>性格</span><strong class="preview-nature"></strong></div><div><span>性别</span><strong class="preview-gender"></strong></div></div>';
const label=make('div','section-title','Showdown 配置'),copy=make('button','chip preview-copy','复制配置');copy.type='button';label.append(copy);preview.append(label);
const showdown=$('showdownPreview'),oldWrap=showdown.parentElement;preview.append(showdown);oldWrap.remove();preview.append(make('p','preview-note','最终来源与参数以生成结果及精灵文件为准。'));side.append(preview);
const batch=make('section','panel preview-batch');batch.innerHTML='<h2>队伍输入概览</h2><div class="preview-batch-count"></div><p class="preview-note">按空行统计输入段数。生成前可检查整队配置。</p>';side.append(batch);
const actions=$('generateActionPanel');side.prepend(actions);actions.querySelector('.action-bar>div').textContent='准备好，就出发';actions.querySelector('.primary').textContent='生成并下载文件 ↗';
const controls=actions.querySelector('.action-bar'),send=make('button','secondary','生成并加入交换队列');send.type='button';send.onclick=()=>window.generatePk({toLan:true});controls.append(send);
copy.onclick=async()=>{try{await navigator.clipboard.writeText(showdown.textContent);copy.textContent='已复制';}catch(_){const sel=getSelection(),range=document.createRange();range.selectNodeContents(showdown);sel.removeAllRanges();sel.addRange(range);copy.textContent='已选中，请复制';}setTimeout(()=>copy.textContent='复制配置',2000);};
function updateIdentity(){
 const name=$('speciesInput').value.trim();preview.querySelector('.preview-species').textContent=name||'选择宝可梦';
 const option=Array.from($('speciesDatalist')?.options||[]).find(o=>o.value.toLowerCase()===name.toLowerCase());preview.querySelector('.preview-meta').textContent=option?.textContent||'精灵配置';
 preview.querySelector('.preview-level').textContent=$('levelInput').value||'100';
 preview.querySelector('.preview-nature').textContent=($('natureSelect').selectedOptions[0]?.textContent||'未指定').split(' ')[0];
 preview.querySelector('.preview-gender').textContent={AUTO:'自动',F:'雌性 ♀',M:'雄性 ♂'}[$('genderSelect').value]||'自动';
 preview.querySelector('.preview-shiny').textContent=$('shinyCheck').checked?'✦ 请求闪光':'非闪光';
 preview.classList.toggle('is-shiny',$('shinyCheck').checked);
 const text=$('inputSet').value.trim();batch.querySelector('.preview-batch-count').textContent=(text?text.split(/\n\s*\n/).filter(s=>s.trim()).length:0)+' 段配置';
}
document.addEventListener('input',updateIdentity);document.addEventListener('change',updateIdentity);
const headings={visual:['构筑你的下一位伙伴','从一只精灵到整支队伍，把每一项配置准备好。'],raw:['让整支队伍，一起就绪','粘贴 Showdown 配置，检查参数后批量生成。'],vault:['每一份收藏，都有来处','查询母版、核对来源，找到值得留下的伙伴。'],lan:['下一站，你的冒险','管理交换队列，与同一局域网内的 Switch 交换精灵。']};
function syncLayout(){const visual=!$('visualPanel').classList.contains('hidden'),raw=!$('rawPanel').classList.contains('hidden'),mode=visual?'visual':raw?'raw':!$('vaultPanel').classList.contains('hidden')?'vault':'lan';side.hidden=!(visual||raw);layout.classList.toggle('full',!(visual||raw));preview.hidden=!visual;batch.hidden=!raw;send.hidden=!visual;intro.querySelector('h1').firstChild.textContent=headings[mode][0];intro.querySelector('p').textContent=headings[mode][1];navData.forEach(([id])=>$(id).setAttribute('aria-current',$(id).classList.contains('active')?'page':'false'));document.body.dataset.mode=mode;updateIdentity();}
const observer=new MutationObserver(syncLayout);['visualPanel','rawPanel','vaultPanel','lanPanel'].forEach(id=>observer.observe($(id),{attributes:true,attributeFilter:['class']}));
const lan=$('lanPanel'),lanCard=lan.querySelector(':scope > .panel'),log=$('swshLogBox');
if(lanCard&&log){const grid=make('div','preview-lan-grid'),logCard=make('section','panel preview-lan-log'),logTitle=log.previousElementSibling;lanCard.before(grid);grid.append(lanCard,logCard);if(logTitle)logCard.append(logTitle);logCard.append(log);}
const help=Array.from(lan.children).find(n=>n.classList.contains('panel')&&!n.querySelector('details'));
if(help){const details=make('details','panel preview-lan-guide');details.append(make('summary','','Switch 操作步骤与连接帮助'));help.before(details);details.append(help);}
// Wood signs decorate existing section headings without replacing their nodes.
document.querySelectorAll('.panel>.section-title:first-child>span:first-child').forEach(title=>title.classList.add('wood-label'));
const footer=make('footer','studio-footer');footer.innerHTML='<span>NoaDex · 你的宝可梦收藏与构筑空间</span><nav aria-label="更多页面"><a href="./library.html#forms">浏览专题收藏 ↗</a><a href="./legacy.html">经典版</a></nav>';container.append(footer);
syncLayout();document.documentElement.dataset.previewReady='true';
})();
