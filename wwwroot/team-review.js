/* Input review only. No generation, queue writes, legality claims or silent corrections. */
(function(root){
'use strict';
const key=s=>String(s||'').trim().toLowerCase();
const STAT=['HP','Atk','Def','SpA','SpD','Spe'];
function buildCatalog(data){
 const maps={};for(const type of ['items','moves','abilities','natures','types','speciesNames']){maps[type]=new Map();for(const x of data[type]){if(x.id===0 && type!=='natures' && type!=='types')continue;maps[type].set(key(x.name),x);maps[type].set(key(x.zh),x);}}
 maps.species=new Map(data.species.map(x=>[key(x.name),x]));maps.balls=new Map(data.balls.filter(x=>x!=='None').map(x=>[key(x),x]));return maps;
}
function parseTeam(text,options,data){
 const c=buildCatalog(data),teams=[],all=[];text=String(text||'');let offset=0;
 const issue=(team,severity,message,line)=>{const i={severity,message,line:line||team.line};team.issues.push(i);all.push(i);};
 const chunks=text.trim()?text.split(/\r?\n\s*\r?\n/):[];
 for(const chunk of chunks){const start=text.indexOf(chunk,offset);offset=start+chunk.length;const line=text.slice(0,start).split('\n').length;const lines=chunk.split('\n').map((s,i)=>({text:s.trim(),line:line+i})).filter(x=>x.text);if(!lines.length)continue;
 const t={index:teams.length+1,line,issues:[],moves:[],fields:[],name:'未识别物种',raw:chunk,gender:'未指定（后端优先雌性，如可用）'};teams.push(t);
 const add=(sev,msg,l)=>issue(t,sev,msg,l);const row=(label,value)=>t.fields.push([label,String(value)]);
 const seen=new Set();let game=options.container||'',mode=options.mode||'HighestHonor';
 const content=[];for(const l of lines){const m=l.text.match(/^\/\/ (Game|Mode):\s*(.*)$/i);if(m){const k=key(m[1]);if(seen.has(k))add('error','重复的 // '+m[1]+' 指令，后端只移除第一条。',l.line);seen.add(k);if(k==='game'){const v=m[2].toUpperCase();if(v!=='AUTO')game=v;if(!['AUTO','PK8','PK7','PK9','SWSH','USUM','SV'].includes(v))add('error','无法确认容器指令：'+m[2]+'。请用 AUTO / PK8 / PK7 / PK9。',l.line);}else{mode=m[2];if(!['highesthonor','forceshiny'].includes(key(mode)))add('warning','荣誉模式未识别，将可能按最高荣誉处理。',l.line);}}else content.push(l);}
 if(!content.length){add('error','此空行分段只有注释，没有物种。请把 // Game / // Mode 与对应精灵放在同一段。');continue;}
 let head=content[0].text;const at=head.indexOf('@');let item=at<0?'':head.slice(at+1).trim();let sp=at<0?head:head.slice(0,at).trim();
 const g=sp.match(/\s*\((M|F)\)$/i);if(g){t.gender=g[1].toUpperCase()==='F'?'雌性 ♀':'雄性 ♂';sp=sp.slice(0,g.index).trim();}
 sp=sp.replace('Nidoran♂','Nidoran-M').replace('Nidoran♀','Nidoran-F');let species=c.species.get(key(sp));
 if(!species){const nick=sp.match(/^.+\(([^()]+)\)$/);if(nick){const n=c.species.get(key(nick[1]));if(n)species=n;else if(c.speciesNames.has(key(nick[1])))add('warning','中文物种建议直接写在首行，不放在昵称括号内。',content[0].line);}}
 if(!species){const n=c.speciesNames.get(key(sp));if(n)species={...n,form:0};}
 if(species){t.name=species.zh+' / '+species.name;t.speciesId=species.id;t.speciesName=species.name;if([678,876,902,916].includes(species.id)){const female=species.form===1||g&&g[1].toUpperCase()==='F';if(g&&species.form===1&&g[1].toUpperCase()==='M')add('error','雌性形态与 (M) 性别标记冲突，请统一。',content[0].line);t.gender=female?'雌性 ♀（形态决定）':'雄性 ♂（形态决定）';}}else{t.name=sp||'缺少物种';const base=data.speciesNames.find(x=>key(sp).startsWith(key(x.name)+'-'));add(base?'warning':'error',base?'物种形态未在当前词表中确认，请核对英文形态后缀：'+sp:'无法识别首行物种：'+sp+'。检查名称、拼写与空行分隔。',content[0].line);}
 if(!head||/^[-#`]|^(Ability|EVs|IVs|Level|Shiny|Ball)\s*[:：]/i.test(head)||/Nature$/i.test(head))add('error','此段首行不像物种；可能把同一只精灵的参数用空行拆开了。',content[0].line);
 const lookup=(type,value,l)=>{const hp=type==='moves'&&value.match(/^Hidden Power \[([A-Za-z]+)\]$/i);const x=c[type].get(key(hp?'Hidden Power':value));if(hp&&!c.types.has(key(hp[1])))add('error','觉醒力量属性未识别：'+hp[1],l);if(!x){add('error','未识别'+({items:'道具',moves:'招式',abilities:'特性',natures:'性格',types:'太晶属性'}[type])+'：'+value+'。请检查拼写。',l);return value;}if(!hp&&key(value)!==key(x.name)&&!['natures'].includes(type))add('warning','“'+value+'”建议使用英文关键词值：'+x.name+'；预览不会自动改写原文。',l);return x.zh+' / '+x.name+(hp?' ['+hp[1]+']':'');};
 if(item){let actual=item;if(/进化石|Mega/i.test(item)||(/ite(\s+[XY])?$/i.test(item)&&!['eviolite','cell battery'].includes(key(item)))){actual=/Gengar|耿鬼/i.test(item)?'Black Sludge':'Leftovers';add('warning','后端会把 '+item+' 转成 '+actual+'，不会保留 Mega 石。',content[0].line);}t.item=lookup('items',actual,content[0].line);row('道具',item===actual?t.item:item+' → '+t.item);}else{row('道具','未指定');add('warning','未写 @ 道具；如果构筑需要携带道具，请补上。',content[0].line);}
 const fields={};const allowed=new Set(['ability','level','shiny','ball','tera type','evs','champions evs','32-evs','sp','ivs','happiness','friendship','gigantamax','dynamax level','ot','tid','sid','language']);
 for(const l of content.slice(1)){
 const s=l.text;if(s.startsWith('- ')){const val=s.slice(2).trim();t.moves.push({raw:val,label:lookup('moves',val,l.line),line:l.line});continue;}
 const prefix=s.match(/^(?:Nature|性格)\s*[:：]\s*(.+)$/i),suffix=s.match(/^([A-Za-z\u4e00-\u9fa5]+)(?:\s*[·(（].*)?\s*(?:Nature|性格)$/i);
 if(prefix||suffix){const n=prefix?prefix[1].trim().split(/[\s·(（]+/)[0]:suffix[1];if(fields.nature)add('error','重复性格，无法确定你的意图。',l.line);fields.nature={value:n,line:l.line};continue;}
 const m=s.match(/^([^:：]+)([:：])\s*(.*)$/);if(!m){const possible=s.split('@')[0].trim().replace(/\s*\((M|F)\)$/i,'');if(c.species.has(key(possible))||c.speciesNames.has(key(possible)))add('error','这里可能是下一只精灵，请在它前面加一个空行。',l.line);else add('warning','无法确认这一行是否会被后端采用：'+s,l.line);continue;}
 const k=key(m[1]);if(m[2]==='：')add('error','使用了中文冒号，请改为英文冒号 :。',l.line);
 if(!allowed.has(k))add('warning','未确认关键词 “'+m[1]+'”。常用写法：Ability: / EVs: / IVs: / Shiny: / Ball:。',l.line);
 const group=['evs','champions evs','32-evs','sp'].includes(k)?'ev':k;
 if(fields[group])add('error','重复或冲突的参数：'+m[1]+'。请仅保留一行。',l.line);fields[group]={value:m[3],line:l.line,kind:k};if(!m[3])add('error','关键词 '+m[1]+' 缺少值。',l.line);
 }
 const f=k=>fields[k]?.value;
 if(fields.nature){row('请求性格',lookup('natures',f('nature'),fields.nature.line));t.nature=c.natures.get(key(f('nature')))?.name;}else{row('请求性格','未指定／可能使用来源性格');add('warning','缺少性格，例如 Modest Nature（内敛）。');}
 if(fields.ability)row('特性',lookup('abilities',f('ability'),fields.ability.line));else{row('特性','未指定／交由后端选择');add('warning','缺少 Ability: 特性；可能得到与构筑不同的特性。');}
 row('性别',t.gender);row('等级',f('level')||'100（Showdown 默认）');if(fields.level&&(!/^\d+$/.test(f('level'))||+f('level')<1||+f('level')>100))add('error','Level 必须是 1–100 的整数。',fields.level.line);
 const cherish=fields.ball&&/cherish/i.test(f('ball'));let shiny;
 if(fields.shiny){if(!/^(Yes|No)$/i.test(f('shiny')))add('error','Shiny 值请用 Yes 或 No。',fields.shiny.line);shiny=/^Yes$/i.test(f('shiny'))?'请求闪光（显式）':'请求非闪光（显式）';}else if(cherish){shiny='未写 Shiny；贵重球不套用整队默认闪光';add('info','贵重球配信未写 Shiny:，最终闪光由合法来源决定。');}else{shiny=options.defaultShiny||key(mode)==='forceshiny'?'请求闪光（整队默认／强制闪光模式）':'未请求闪光';add('info','未写 Shiny:，将采用当前整队策略。');}
 row('闪光',shiny);if(key(mode)!=='forceshiny'&&/请求闪光/.test(shiny))add('info','最高荣誉模式在锁闪等无可用来源时，后端可能回退为非闪光。');
 if(fields.ball){const ball=f('ball').replace(/Ball/ig,'').trim();row('球种',f('ball'));if(!c.balls.has(key(ball)))add('error','球种未识别。请用英文 Ball 枚举，例如 Ball: Cherish / Moon / Luxury。',fields.ball.line);}else row('球种','自动匹配合法来源（尚未确定）');
 if(fields['tera type'])row('太晶属性',lookup('types',f('tera type'),fields['tera type'].line));
 row('导出容器',game||'智能路由（尚未确定）');row('荣誉策略',mode);t.game=game;
 const statParse=(field,iv)=>{const result={};let valid=true;for(const part of field.value.split('/')){const m=part.trim().match(/^(\d+)\s+(HP|Atk|Def|SpA|SpD|Spe)$/i);if(!m){add('error',(iv?'IVs':'EVs')+' 格式有误：'+part.trim()+'。例：252 SpA / 4 SpD / 252 Spe。',field.line);valid=false;continue;}const stat=STAT.find(x=>key(x)===key(m[2]));if(stat in result)add('error','能力值 '+stat+' 重复。',field.line);result[stat]=+m[1];}return {values:result,valid};};
 let ev={};if(fields.ev){const parsed=statParse(fields.ev,false);ev=parsed.values;const nums=Object.values(ev),sum=nums.reduce((a,b)=>a+b,0),max=Math.max(0,...nums),explicit=fields.ev.kind!=='evs',scale32=explicit||(max<=32&&sum<=66&&(nums.some(n=>n%4!==0)||max>=8));const limit=scale32?32:252;
 if(nums.some(n=>n>limit)||sum>(scale32?66:510))add('error',scale32?'32 制点数：单项不能超过 32，总和不能超过 66。':'EV：单项不能超过 252，总和不能超过 510。',fields.ev.line);
 if(scale32){const converted=Object.entries(ev).map(([stat,n])=>[stat,n<=0?0:Math.min(252,8*n-4)]);const pre=converted.reduce((a,x)=>a+x[1],0);while(converted.reduce((a,x)=>a+x[1],0)>510){const eligible=converted.filter(x=>x[1]>=4).sort((a,b)=>a[1]-b[1]);if(!eligible.length)break;eligible[0][1]-=4;}ev=Object.fromEntries(converted);row('努力值（32 制 → EV）',Object.entries(ev).map(([s,v])=>v+' '+s).join(' / '));if(!explicit)add('warning','这行 EVs 会被后端自动判成 32 制。建议明确写 Champions EVs:，避免误解。',fields.ev.line);if(pre>510)add('warning','换算后总 EV 超过 510，后端会从最小非零项开始扣减至合法总和。',fields.ev.line);}else row('努力值（标准 EV）',fields.ev.value);
 }else{row('努力值','未指定');add('warning','缺少 EVs: 或 Champions EVs:，无法核对拉点。');}
 if(fields.ivs){const parsed=statParse(fields.ivs,true);if(Object.values(parsed.values).some(n=>n>31))add('error','IVs 单项必须为 0–31。',fields.ivs.line);row('个体值',fields.ivs.value+'（未写项默认 31）');}else{const atk=ev.Atk||0,spa=ev.SpA||0,special=spa>atk||(spa===atk&&['Modest','Timid','Bold','Calm','Quiet'].includes(t.nature)),physical=atk>spa||(atk===spa&&['Adamant','Jolly','Impish','Careful','Brave'].includes(t.nature));row('个体值',special&&!physical?'智能策略：请求 0 Atk，其余默认 31':physical&&!special?'智能策略：请求 0 SpA，其余默认 31':'未显式指定，采用后端默认');add('info','未写 IVs:，后端会根据拉点及性格选择智能个体值。');}
 if(t.moves.length===0)add('error','没有招式。每个招式单独一行，格式为 - Shadow Ball。');else if(t.moves.length<4)add('warning','仅写了 '+t.moves.length+' 个招式；如果需要完整四招，请补齐。');
 if(t.moves.length>4)add('error','招式超过 4 个，或两只精灵之间缺少空行。');if(new Set(t.moves.map(x=>key(x.raw))).size<t.moves.length)add('error','存在重复招式。');
 if(t.speciesId&&t.speciesId>809&&key(game)==='pk7')add('warning','该物种超出第七世代图鉴，PK7 容器可能不支持；请核对或改为智能路由。');
 }
 if(!teams.length)all.push({severity:'error',message:'请先粘贴一只或多只精灵配置。',line:1});
 return {teams,issues:all,errors:all.filter(x=>x.severity==='error').length,warnings:all.filter(x=>x.severity==='warning').length,version:data.version};
}
root.TeamInputReview={parseTeam};
if(typeof module!=='undefined')module.exports={parseTeam};
if(typeof document==='undefined')return;
const input=document.getElementById('inputSet'),raw=document.getElementById('rawPanel');if(!input||!raw)return;
const el=(tag,cls,text)=>{const n=document.createElement(tag);if(cls)n.className=cls;if(text)n.textContent=text;return n;};
let catalog=null,model=null,loadError='',timer,busy=false;
const button=el('button','secondary','👀 检查并预览队伍');button.id='teamReviewOpen';button.type='button';raw.querySelector('.section-title>div')?.prepend(button);
const box=el('section','team-review-inline');box.setAttribute('aria-label','整队输入检查');const heading=el('div','section-title','生成前，先看一眼队伍');const summary=el('p','team-review-summary','正在载入名称词表…');summary.setAttribute('role','status');summary.setAttribute('aria-live','polite');const cards=el('div','team-review-cards');box.append(heading,summary,cards);input.after(box);
const dialog=el('dialog','team-review-dialog');dialog.id='teamReviewDialog';dialog.setAttribute('aria-labelledby','teamReviewTitle');const form=el('div','team-review-dialog-inner'),header=el('div','team-review-dialog-head'),title=el('h2','','生成前核对队伍');title.id='teamReviewTitle';const close=el('button','secondary','返回修改');close.type='button';close.onclick=()=>{dialog.close();input.focus();};header.append(title,close);
const note=el('p','team-review-note','这是输入检查，不会生成文件。卡片显示请求参数及已知默认处理；起源、球种、奖章、最终性格与合法性仍需生成后检查。当前引擎的天生性格／薄荷差异尚未修复。');
const modalSummary=el('p','team-review-summary'),modalCards=el('div','team-review-cards'),footer=el('div','team-review-dialog-actions'),download=el('button','primary','确认生成并下载'),send=el('button','secondary','确认生成并发送到交换台');download.type=send.type='button';footer.append(download,send);form.append(header,note,modalSummary,modalCards,footer);dialog.append(form);document.body.append(dialog);
const options=()=>({container:document.getElementById('rawForceContainer').value,mode:document.getElementById('rawHonorMode').value,defaultShiny:document.getElementById('rawDefaultShiny').checked});
function jump(line){dialog.close();const lines=input.value.split('\n');const start=lines.slice(0,line-1).reduce((a,s)=>a+s.length+1,0);input.focus();input.setSelectionRange(start,start+(lines[line-1]||'').length);input.scrollIntoView({block:'center',behavior:'smooth'});}
function render(target,full){target.replaceChildren();if(!model)return;
 for(const t of model.teams){const card=el('article','team-review-card'),head=el('div','team-review-card-head'),name=el('strong','','#'+t.index+' '+t.name),count=t.issues.filter(i=>i.severity==='error').length,badge=el('span','team-review-badge '+(count?'error':'neutral'),count?count+' 项待修正':'输入已列出');head.append(name,badge);card.append(head);
 const dl=el('dl','team-review-fields');for(const [k,v]of t.fields){if(!full&&!['请求性格','特性','道具','闪光','努力值（32 制 → EV）','努力值（标准 EV）','导出容器'].includes(k))continue;dl.append(el('dt','',k),el('dd','',v));}card.append(dl);
 const moves=el('div','team-review-moves');for(const m of t.moves)moves.append(el('span','',m.label));card.append(moves);
 const list=el('ul','team-review-issues');for(const i of t.issues.filter(i=>full||i.severity!=='info')){const li=el('li',i.severity),link=el('button','team-review-issue-link',({error:'需修正',warning:'请核对',info:'默认处理'}[i.severity])+' · 第 '+i.line+' 行：'+i.message);link.type='button';link.onclick=()=>jump(i.line);li.append(link);list.append(li);}card.append(list);target.append(card);}
 if(!model.teams.length)target.append(el('p','team-review-note','粘贴配置后会在这里列出队伍。每只精灵之间空一行。'));
}
function update(){if(!catalog){summary.textContent=loadError||'名称词表加载中，暂不能完成输入检查。';download.disabled=send.disabled=true;return;}
 model=parseTeam(input.value,options(),catalog);const text=model.teams.length+' 只配置 · '+model.errors+' 项需修正 · '+model.warnings+' 项请核对';summary.textContent=modalSummary.textContent=text;render(cards,false);if(dialog.open)render(modalCards,true);download.disabled=send.disabled=busy||model.errors>0;
 const batch=document.querySelector('.preview-batch-count');if(batch){batch.textContent=model.teams.length+' 只待核对';const p=batch.nextElementSibling;if(p)p.textContent='输入检查：'+model.errors+' 项需修正，'+model.warnings+' 项请核对。点击“检查并预览队伍”查看完整参数、默认处理和对应行号。';}
}
function open(){update();render(modalCards,true);modalSummary.textContent=loadError||summary.textContent;dialog.showModal();}
button.onclick=open;
document.addEventListener('click',event=>{const b=event.target.closest('button');if(!b||raw.classList.contains('hidden')||dialog.contains(b))return;const handler=b.getAttribute('onclick')||'';if(handler.includes('generatePk(')){event.preventDefault();event.stopImmediatePropagation();open();}},true);
async function generate(toLan){update();if(!model||model.errors||busy)return;busy=true;download.disabled=send.disabled=true;dialog.close();try{await root.generatePk(toLan?{toLan:true}:undefined);}finally{busy=false;update();}}
download.onclick=()=>generate(false);send.onclick=()=>generate(true);
document.addEventListener('input',e=>{if(e.target===input||['rawDefaultShiny','rawHonorMode','rawForceContainer'].includes(e.target.id)){clearTimeout(timer);timer=setTimeout(update,220);}});
document.addEventListener('change',e=>{if(['rawDefaultShiny','rawHonorMode','rawForceContainer'].includes(e.target.id))update();});
// Programmatic imports and visual-to-raw sync change .value without input events.
new MutationObserver(()=>{if(!raw.classList.contains('hidden'))update();}).observe(raw,{attributes:true,attributeFilter:['class']});
document.addEventListener('click',e=>{const h=e.target.closest('button')?.getAttribute('onclick')||'';if(h.includes('syncVisualToRaw'))setTimeout(update,0);});
const script=document.currentScript;const catalogUrl=new URL('./team-catalog.json?v=26.12.2',script.src);
fetch(catalogUrl).then(r=>{if(!r.ok)throw new Error('HTTP '+r.status);return r.json();}).then(data=>{catalog=data;update();}).catch(()=>{loadError='名称词表加载失败，请刷新重试；未进行输入检查。';update();});
})(typeof window!=='undefined'?window:globalThis);
