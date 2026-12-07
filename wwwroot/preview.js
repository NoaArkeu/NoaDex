/* Layout adapter only: never duplicate parsing, generation, LAN state or API calls. */
(() => {
'use strict';
const $=id=>document.getElementById(id);
const required=['visualPanel','rawPanel','vaultPanel','lanPanel','showdownPreview','generateActionPanel','speciesInput','natureSelect','inputSet','swshLogBox'];
if(required.some(id=>!$(id))){console.warn('Preview skipped: index structure changed.');return;}
const make=(tag,cls,text)=>{const n=document.createElement(tag);if(cls)n.className=cls;if(text)n.textContent=text;return n;};
const container=document.querySelector('.container');
const originalHeading=container.querySelector('h1'),originalSub=container.querySelector('p.sub'),settingsPanel=container.querySelector('.panel');
const header=make('header','studio-header');
header.innerHTML='<div class="studio-brand"><span class="studio-mark" aria-hidden="true"></span><div><div class="studio-name">COLLECTOR <span style="font-weight:400">HOME</span><span class="studio-preview-badge">HOME STYLE</span></div><div class="studio-caption">你的宝可梦收藏与构筑空间</div></div></div><div class="studio-tools"><a href="./legacy.html" target="_top">经典版 ↗</a></div>';
const theme=make('button');theme.type='button';theme.setAttribute('aria-label','切换深色与浅色主题');
function setTheme(value){document.documentElement.dataset.theme=value;theme.textContent=value==='dark'?'☀ 浅色外观':'☾ 深色外观';theme.setAttribute('aria-pressed',String(value==='light'));try{localStorage.setItem('collector-preview-home-theme',value);}catch(_){}}
let preference='light';try{preference=localStorage.getItem('collector-preview-home-theme')||'light';}catch(_){}
setTheme(preference==='light'?'light':'dark');theme.onclick=()=>setTheme(document.documentElement.dataset.theme==='dark'?'light':'dark');header.lastChild.append(theme);container.prepend(header);
const intro=make('section','studio-intro');intro.innerHTML='<div class="studio-eyebrow">WELCOME TO YOUR COLLECTION</div><h1>收藏伙伴，也收藏每一份精彩。</h1><p>配好一队，珍藏一只，再把伙伴送到你的冒险旅程。</p><div class="home-hero-tags"><span>✦ 精灵构筑</span><span>▦ 母版收藏</span><span>↔ 剑盾交换</span></div>';
originalHeading.replaceWith(intro);originalSub.remove();
const settings=make('details','preview-settings'),summary=make('summary','','母版库与接收存档设置');
const vaultInfo=$('vaultInfo');if(vaultInfo)summary.append(vaultInfo);settings.append(summary);settingsPanel.before(settings);settings.append(settingsPanel);
const tabNames={tabVisual:'精灵构筑',tabRaw:'整队导入',tabVault:'母版图鉴',tabLan:'局域网交换'};
Object.entries(tabNames).forEach(([id,text])=>{if($(id))$(id).textContent=text;});
const titles=$('visualPanel').querySelectorAll('.section-title>span:first-child');['精灵与生成策略','六维能力与个体值','招式与养成'].forEach((t,i)=>{if(titles[i])titles[i].textContent=t;});
const layout=make('div','preview-workspace'),main=make('main','preview-main'),side=make('aside','preview-side');side.setAttribute('aria-label','配置预览与生成操作');
$('visualPanel').before(layout);layout.append(main,side);['visualPanel','rawPanel','vaultPanel','lanPanel'].forEach(id=>main.append($(id)));
const preview=make('section','panel'),identity=make('div','preview-identity');identity.innerHTML='<div class="preview-avatar" aria-hidden="true">◇</div><div><div class="preview-species"></div><div class="preview-meta"></div></div>';preview.append(identity);
const label=make('div','section-title','SHOWDOWN 配置'),copy=make('button','chip preview-copy','复制');copy.type='button';label.append(copy);preview.append(label);
const showdown=$('showdownPreview'),oldWrap=showdown.parentElement;preview.append(showdown);oldWrap.remove();preview.append(make('p','preview-note','此处为输入配置预览；起源、奖章与最终参数请核对生成战报及文件。'));side.append(preview);
const batch=make('section','panel');batch.innerHTML='<div class="studio-eyebrow">TEAM IMPORT</div><div class="section-title">把整队准备好，再出发。</div><div class="preview-batch-count"></div><p class="preview-note">按空行分隔的文本段数，仅供输入检查；最终识别数量以生成结果为准。可下载整队，或发送到局域网交换队列。</p>';side.append(batch);side.append($('generateActionPanel'));
const controls=$('generateActionPanel').querySelector('.action-bar'),send=make('button','secondary','生成并发送到交换台 →');send.type='button';send.onclick=()=>window.generatePk({toLan:true});controls.append(send);
copy.onclick=async()=>{try{await navigator.clipboard.writeText(showdown.textContent);copy.textContent='已复制';}catch(_){const sel=getSelection(),range=document.createRange();range.selectNodeContents(showdown);sel.removeAllRanges();sel.addRange(range);copy.textContent='已选中，请复制';}setTimeout(()=>{copy.textContent='复制';},2000);};
function updateIdentity(){identity.querySelector('.preview-species').textContent=$('speciesInput').value||'选择宝可梦';const nature=$('natureSelect');identity.querySelector('.preview-meta').textContent='Lv. '+($('levelInput')?.value||'100')+' · '+(nature.selectedOptions[0]?.textContent||'未指定性格')+($('shinyCheck')?.checked?' · ★ 闪光':'');const text=$('inputSet').value.trim();batch.querySelector('.preview-batch-count').textContent=(text?text.split(/\n\s*\n/).filter(s=>s.trim()).length:0)+' 段配置';}
document.addEventListener('input',updateIdentity);document.addEventListener('change',updateIdentity);
function syncLayout(){const visual=!$('visualPanel').classList.contains('hidden'),raw=!$('rawPanel').classList.contains('hidden');side.hidden=!(visual||raw);layout.classList.toggle('full',!(visual||raw));preview.hidden=!visual;batch.hidden=!raw;send.hidden=!visual;updateIdentity();}
const observer=new MutationObserver(syncLayout);['visualPanel','rawPanel','vaultPanel','lanPanel'].forEach(id=>observer.observe($(id),{attributes:true,attributeFilter:['class']}));
const lan=$('lanPanel'),lanCard=lan.querySelector(':scope > .panel'),log=$('swshLogBox');
if(lanCard&&log){const grid=make('div','preview-lan-grid'),logCard=make('section','panel preview-lan-log'),logTitle=log.previousElementSibling;lanCard.before(grid);grid.append(lanCard,logCard);if(logTitle)logCard.append(logTitle);logCard.append(log);}
const help=Array.from(lan.children).find(n=>n.classList.contains('panel')&&!n.querySelector('details'));
if(help){const details=make('details','panel preview-lan-guide');details.append(make('summary','','Switch 操作步骤与连接帮助'));help.before(details);details.append(help);}
syncLayout();document.documentElement.dataset.previewReady='true';
})();
