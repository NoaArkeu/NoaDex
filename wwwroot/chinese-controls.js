/* Chinese search/select controls; canonical English remains the transport format. */
(() => {
 'use strict';
 const $=id=>document.getElementById(id),key=s=>String(s||'').trim().toLocaleLowerCase();
 const blank={id:0,name:'',zh:'（无）'};
 const named=x=>x.id>0&&x.name&&x.zh&&!/^[?？\s]+$/.test(x.zh);
 let catalog,forms,selectedForm,ready=false;
 const pickers=new Map(),lookups={};
 const originalBuild=window.buildShowdownTextFromVisual;
 function element(tag,cls,text){const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;}
 function translated(group,value){const s=key(value);return lookups[group]?.get(s)||null;}
 function canonical(group,value){if(!value.trim())return '';const entry=translated(group,value);return entry?entry.name:value.trim();}
 function decorateIcon(button,name){if(window.NoaDexIcons)button.prepend(window.NoaDexIcons.create(name));}

 class Picker {
  constructor(input,entries,{allowEmpty=false,label='选项',onSelect,kind=null}={}){
   this.kind=kind;this.filter='all';
   this.input=input;this.entries=entries;this.allowEmpty=allowEmpty;this.label=label;this.onSelect=onSelect;this.active=-1;
   input.removeAttribute('list');input.autocomplete='off';input.spellcheck=false;input.placeholder='输入中文搜索，或展开选择';input.setAttribute('role','combobox');
   input.setAttribute('aria-autocomplete','list');input.setAttribute('aria-expanded','false');
   const wrap=element('div','cn-combobox');input.before(wrap);wrap.append(input);this.wrap=wrap;
   const toggle=element('button','cn-picker-toggle');toggle.type='button';toggle.setAttribute('aria-label','展开'+label+'列表');
   decorateIcon(toggle,'chevron');wrap.append(toggle);
   const popup=element('div','cn-options');popup.id=input.id+'Choices';popup.hidden=true;popup.setAttribute('role','listbox');popup.setAttribute('aria-label',label+'列表');
   input.setAttribute('aria-controls',popup.id);document.body.append(popup);this.popup=popup;
   const hint=element('div','cn-picker-count');hint.setAttribute('aria-live','polite');popup.append(hint);this.hint=hint;
   const context=element('div','cn-picker-context');popup.append(context);this.context=context;
   if(kind==='moves'){
    const filters=element('div','cn-choice-filters');filters.setAttribute('aria-label','招式合法性筛选');popup.append(filters);this.filters=filters;
    for(const [value,text] of [['all','全部'],['legal','合法'],['illegal','不合法']]){
     const b=element('button','',text);b.type='button';b.dataset.filter=value;b.setAttribute('aria-pressed',String(value==='all'));
     b.onclick=()=>{this.filter=value;this.limit=100;this.active=-1;this.render();};filters.append(b);
    }
   }
   const list=element('div','cn-options-list');popup.append(list);this.list=list;
   list.addEventListener('scroll',()=>{if(this.filtered?.length>this.limit&&list.scrollTop+list.clientHeight>=list.scrollHeight-60){const top=list.scrollTop;this.limit+=100;this.render();list.scrollTop=top;}});
   const more=element('button','cn-load-more','显示更多');more.type='button';popup.append(more);this.more=more;
   more.onclick=()=>{this.limit+=100;this.render();};
   toggle.addEventListener('pointerdown',e=>{e.preventDefault();input.focus({preventScroll:true});});
   toggle.onclick=()=>this.popup.hidden?this.open(true):this.close();
   input.addEventListener('input',e=>{if(!e.isComposing)this.open(false);input.setCustomValidity('');});
   input.addEventListener('compositionend',()=>this.open(false));
   input.addEventListener('keydown',e=>this.keyboard(e));
   input.addEventListener('change',()=>this.normalize());
   input.addEventListener('blur',e=>{if(!this.popup.contains(e.relatedTarget)&&!this.wrap.contains(e.relatedTarget))this.close();});
   document.addEventListener('pointerdown',e=>{if(!wrap.contains(e.target)&&!popup.contains(e.target))this.close();});
  }
  set(entries){this.entries=entries;this.close();}
  refresh(entries,message=''){
   this.entries=entries;this.message=message;
   if(!entries.some(x=>typeof x.legal==='boolean'))this.filter='all';
   if(!this.popup.hidden){this.active=-1;this.render();this.position();}
  }
  normalize(){
   const value=key(this.input.value);const entry=this.entries.find(x=>key(x.zh)===value||key(x.name)===value||key(x.display)===value);
   if(entry){this.input.value=entry.zh;this.input.dataset.canonical=entry.name;this.onSelect?.(entry);window.updatePreview();}
   else if(!value&&this.allowEmpty){this.input.dataset.canonical='';}
  }
  open(all){
   for(const picker of pickers.values())if(picker!==this)picker.close();
   this.query=all?'':key(this.input.value);this.limit=100;this.active=-1;this.popup.hidden=false;this.input.setAttribute('aria-expanded','true');
   this.render();this.position();
  }
  position(){
   if(this.popup.hidden)return;const r=this.wrap.getBoundingClientRect();
   const width=Math.min(Math.max(r.width,260),innerWidth-20),left=Math.max(10,Math.min(r.left,innerWidth-width-10));
   const below=innerHeight-r.bottom,above=r.top;const up=below<200&&above>below;
   Object.assign(this.popup.style,{width:width+'px',left:left+'px',maxHeight:Math.max(150,Math.min(this.kind==='moves'?480:370,(up?above:below)-15))+'px',top:up?'auto':r.bottom+5+'px',bottom:up?innerHeight-r.top+5+'px':'auto'});
  }
  render(){
   const q=this.query;this.filtered=this.entries.filter(x=>(this.filter==='all'||(this.filter==='legal'?x.legal===true:x.legal===false))&&(!q||key(x.zh).includes(q)||key(x.name).includes(q)||key(x.display).includes(q)||String(x.id)===q));
   if(this.kind)this.filtered.sort((a,b)=>(a.groupOrder??0)-(b.groupOrder??0)||(q?Number(key(b.zh)===q||key(b.name)===q)-Number(key(a.zh)===q||key(a.name)===q):0)||((a.rank??999)-(b.rank??999))||a.zh.localeCompare(b.zh,'zh-CN'));
   else if(q)this.filtered.sort((a,b)=>Number(key(b.zh)===q||key(b.name)===q)-Number(key(a.zh)===q||key(a.name)===q));
   this.list.replaceChildren();if(this.allowEmpty&&!q)this.row(blank);
   let group;
   for(const entry of this.filtered.slice(0,this.limit)){
    if(entry.group&&group!==entry.group){group=entry.group;const title=element('div','cn-option-group',group+'（'+this.filtered.filter(x=>x.group===group).length+'）');title.setAttribute('role','presentation');this.list.append(title);}
    this.row(entry);
   }
   this.context.textContent=this.message||'';this.context.hidden=!this.message;
   if(this.filters)for(const b of this.filters.children){b.setAttribute('aria-pressed',String(b.dataset.filter===this.filter));b.disabled=b.dataset.filter!=='all'&&!this.entries.some(x=>typeof x.legal==='boolean');}
   this.hint.textContent=this.filtered.length?'共 '+this.filtered.length+' 项 · 支持中文、英文或编号搜索':'没有匹配项';
   this.more.hidden=this.filtered.length<=this.limit;this.more.textContent='显示更多（已显示 '+Math.min(this.limit,this.filtered.length)+' / '+this.filtered.length+'）';
   this.rows=[...this.list.querySelectorAll('[role="option"]')];this.rows.forEach(n=>n.setAttribute('aria-selected','false'));
  }
  row(entry){
   const b=element('button','cn-option');b.type='button';b.setAttribute('role','option');b.id=this.input.id+'-choice-'+this.list.children.length;
   if(typeof entry.legal==='boolean')b.dataset.legality=entry.legal?'legal':'illegal';
   if(this.kind==='moves'&&entry.id){const type=element('span','cn-move-type cn-move-type-'+entry.moveType,(entry.typeZh||'？').slice(0,1));type.setAttribute('aria-hidden','true');b.append(type);}
   const status=this.kind==='moves'&&entry.id?(entry.legal===true?'合法':entry.legal===false?'不合法':'未核对'):entry.recommended?'推荐':'';
   b.append(element('span','cn-option-name',entry.display||entry.zh),element('span','cn-option-number',[entry.typeZh,status].filter(Boolean).join(' · ')|| (entry.id?'#'+String(entry.id).padStart(3,'0'):'')));
   b.addEventListener('pointerdown',e=>e.preventDefault());b.onclick=()=>this.choose(entry);this.list.append(b);
  }
  choose(entry){this.input.value=entry.name?entry.zh:'';this.input.dataset.canonical=entry.name;this.close();this.onSelect?.(entry);
   this.input.dispatchEvent(new Event('change',{bubbles:true}));this.input.dispatchEvent(new Event('input',{bubbles:true}));this.close();this.input.focus({preventScroll:true});}
  keyboard(e){
   if(e.isComposing)return;
   if(e.key==='Escape'||e.key==='Tab'){this.close();return;}
   if(!['ArrowDown','ArrowUp','Enter'].includes(e.key))return;
   if(this.popup.hidden){if(e.key==='Enter')return;e.preventDefault();this.open(!this.input.value.trim());this.active=0;this.rows[0]?.setAttribute('aria-selected','true');return;}
   e.preventDefault();
   if(e.key==='Enter'){this.rows[this.active]?.click();return;}
   this.active=Math.max(0,Math.min(this.rows.length-1,this.active+(e.key==='ArrowDown'?1:-1)));
   this.rows.forEach((n,i)=>n.setAttribute('aria-selected',String(i===this.active)));
   const row=this.rows[this.active];if(row){this.input.setAttribute('aria-activedescendant',row.id);row.scrollIntoView({block:'nearest'});}
  }
  close(){this.popup.hidden=true;this.input.setAttribute('aria-expanded','false');this.input.removeAttribute('aria-activedescendant');}
 }
 window.addEventListener('resize',()=>pickers.forEach(p=>p.position()));
 window.addEventListener('scroll',event=>{if(!event.target.closest?.('.cn-options'))pickers.forEach(p=>p.position());},true);
 // Preserve live values even for callers that assign an English name directly.
 window.buildShowdownTextFromVisual=function(){
  if(!ready)return originalBuild();
  const map={speciesInput:'speciesNames',itemInput:'items',abilityInput:'abilities',move1:'moves',move2:'moves',move3:'moves',move4:'moves'};
  const values={};
  for(const [id,group] of Object.entries(map))values[id]=canonical(group,$(id).value);
  const form=$('formInput');
  const matching=pickers.get('formInput')?.entries.find(x=>key(x.zh)===key(form.value)||key(x.name)===key(form.value));
  values.formInput=matching?matching.name:form.value;
  const text=originalBuild(values);return $('shinyCheck').checked?text:text.replace(/(Level: \d+)/,'$1\nShiny: No');
 };
 function updateSpecies(){
  const species=translated('speciesNames',$('speciesInput').value);if(!species)return;
  const entries=forms.filter(x=>x.id===species.id).map(x=>({id:x.form,name:x.suffix,zh:x.formZh.replace(/^♀$/,"雌性").replace(/^♂$/,"雄性"),source:x}));
  pickers.get('formInput').set(entries);
  if(!entries.some(x=>key(x.zh)===key($('formInput').value)||key(x.name)===key($('formInput').value))){$('formInput').value='';}
  updateAbilities();
 }
 function updateAbilities(){
  const species=translated('speciesNames',$('speciesInput').value);if(!species)return;
  const entry=pickers.get('formInput').entries.find(x=>key(x.zh)===key($('formInput').value)||key(x.name)===key($('formInput').value));
  selectedForm=entry?.source||forms.find(x=>x.id===species.id&&x.form===0);
  const slots=selectedForm?.abilities||[];
  const entries=slots.length?slots.map(x=>({...x,display:x.zh+'（'+x.slot+'）'})):catalog.abilities.filter(x=>x.id>0);
  pickers.get('abilityInput').set(entries);
  const previous=canonical('abilities',$('abilityInput').value);
  if(!entries.some(x=>x.name===previous))$('abilityInput').value='';
  if(species.id===876||species.id===678||species.id===902||species.id===916){if($('genderSelect').value!=='AUTO')$('genderSelect').value=selectedForm?.form===1?'F':'M';}
 }
 const moveIds=['move1','move2','move3','move4'],optionCache=new Map();
 let desiredOptions,optionsRunning=false,optionsTimer,sourceNote;
 function optionsRequest(){
  if(!ready||!translated('speciesNames',$('speciesInput').value))return null;
  const form=key($('formInput').value);
  if(form&&!pickers.get('formInput').entries.some(x=>key(x.zh)===form||key(x.name)===form))return null;
  return {header:window.buildShowdownTextFromVisual().split('\n')[0].split('@')[0].trim(),forceContainer:$('forceContainer').value,
   honorMode:$('honorMode').value,level:Math.max(1,Math.min(100,parseInt($('levelInput').value,10)||100)),shiny:$('shinyCheck').checked,ball:$('ballSelect').value};
 }
 function moveSelectionStatus(){
  for(const id of moveIds){
   const picker=pickers.get(id);if(!picker)continue;
   const known=translated('moves',$(id).value),entry=known&&picker.entries.find(x=>x.id===known.id);
   picker.selectionState.textContent=!$(id).value.trim()?'':entry?.legal===true?'合法招式（当前参考来源）':entry?.legal===false?'不合法招式（当前参考来源）':'招式合法性尚未核对';
   picker.selectionState.dataset.state=entry?.legal===true?'legal':entry?.legal===false?'illegal':'unknown';
  }
 }
 function displayOptions(data,message,shortMessage=message){
  const legal=data?.available?new Set(data.legalMoves):null;
  const recommended=data?.available?new Map(data.recommendedItems.map((id,i)=>[id,i])):new Map();
  for(const id of moveIds)pickers.get(id)?.refresh(catalog.moves.filter(named).map(x=>({...x,
   legal:legal?legal.has(x.id):null,group:legal?(legal.has(x.id)?'合法招式':'不合法招式'):'尚未核对的招式',groupOrder:legal?(legal.has(x.id)?0:1):0})),shortMessage);
  pickers.get('itemInput')?.refresh(catalog.items.filter(named).map(x=>({...x,recommended:recommended.has(x.id),
   group:recommended.has(x.id)?'推荐道具':'全部道具',groupOrder:recommended.has(x.id)?0:1,rank:recommended.get(x.id)??999})),
   data?.available?'推荐常用对战道具优先；也可搜索全部道具。':'推荐道具尚未核对，仍可搜索全部道具。');
  if(sourceNote)sourceNote.firstChild.textContent=message;
  moveSelectionStatus();
 }
 function scheduleOptions(force=false){
  const request=optionsRequest(),requestKey=request&&JSON.stringify(request);
  if(!force&&requestKey===desiredOptions?.key)return;
  desiredOptions=request?{key:requestKey,request}:null;clearTimeout(optionsTimer);
  if(force&&requestKey)optionCache.delete(requestKey);
  if(requestKey&&optionCache.has(requestKey)){applyOptions(optionCache.get(requestKey));return;}
  displayOptions(null,request?'正在按物种、形态与格式核对招式…':'选择有效物种与形态后，可区分合法与不合法招式。');
  if(request)optionsTimer=setTimeout(loadOptions,220);
 }
 function applyOptions(data){
  const origins={CXD:'竞技场／XD',E:'绿宝石',FR:'火红',LG:'叶绿',HG:'心金',SS:'魂银',SW:'剑',SH:'盾',SL:'朱',VL:'紫',US:'究极之日',UM:'究极之月'};
  const scope=`${data.container} · 来源：${origins[data.origin]||data.origin}`;
  displayOptions(data,data.available?`${scope}。绿色为合法招式，白底为不合法招式；四招组合仍需完整检测。`:data.message||'招式暂未核对，请稍后重试。',data.available?scope:data.message);
 }
 async function loadOptions(){
  if(optionsRunning||!desiredOptions)return;
  const current=desiredOptions;optionsRunning=true;
  try{
   let response;
   for(let attempt=0;attempt<6;attempt++){
    response=await fetch('/api/visual/options',{method:'POST',headers:{'Content-Type':'application/json'},body:current.key,signal:AbortSignal.timeout(120000)});
    if(response.status!==429||current.key!==desiredOptions?.key)break;
    await new Promise(resolve=>setTimeout(resolve,400*(attempt+1)));
   }
   const data=await response.json();if(typeof data.available!=='boolean')throw Error('招式分类服务暂不可用，请刷新或重新核对。');
   if(current.key!==desiredOptions?.key)return;
   if(data.available){if(optionCache.size>=64)optionCache.delete(optionCache.keys().next().value);optionCache.set(current.key,data);}
   applyOptions(data);
  }catch(error){if(current.key===desiredOptions?.key)displayOptions(null,'招式暂未核对：'+error.message);}
  finally{optionsRunning=false;if(desiredOptions&&current.key!==desiredOptions.key)loadOptions();}
 }
 function optionsUI(){
  sourceNote=element('div','cn-source-note');sourceNote.id='visualOptionsStatus';sourceNote.setAttribute('aria-live','polite');sourceNote.append(element('span'));
  const retry=element('button','cn-options-retry','重新核对');retry.type='button';retry.onclick=()=>scheduleOptions(true);sourceNote.append(retry);
  $('move4').closest('label').after(sourceNote);
  for(const id of moveIds){const note=element('span','cn-selected-move-state');$(id).closest('label').append(note);pickers.get(id).selectionState=note;}
  const sourceIds=new Set(['speciesInput','formInput','forceContainer','honorMode','levelInput','genderSelect','shinyCheck','ballSelect']);
  for(const event of ['input','change'])document.addEventListener(event,e=>{if(sourceIds.has(e.target.id))scheduleOptions();if(moveIds.includes(e.target.id))moveSelectionStatus();});
  scheduleOptions();
 }
 function localize(){
  for(const [id,group] of [['speciesInput','speciesNames'],['itemInput','items'],['abilityInput','abilities'],['move1','moves'],['move2','moves'],['move3','moves'],['move4','moves']]){
   const entry=translated(group,$(id).value);if(entry)$(id).value=entry.zh;
  }
  for(const opt of $('teraSelect').options){const entry=translated('types',opt.value);if(entry)opt.textContent=entry.zh;}
  for(const opt of $('natureSelect').options){const entry=translated('natures',opt.value);if(entry)opt.textContent=entry.zh;}
  for(const opt of $('ballSelect').options)opt.textContent=opt.textContent.replace(/\s+(Cherish|Sport|Safari|Beast|Dream|Luxury|Moon|Love|Premier|Poke)\b/g,'');
  for(const id of ['speciesInput','formInput','itemInput','abilityInput','move1','move2','move3','move4'])$(id).title='输入中文、英文或编号搜索，也可展开完整列表';
  const relabel=(id,text)=>{const n=$(id).closest('label').firstChild;if(n?.nodeType===3)n.textContent=text;};
  relabel('itemInput','携带道具');relabel('natureSelect','目标性格（允许薄荷）');
  for(let i=1;i<=4;i++)relabel('move'+i,'招式 '+i);
  document.querySelectorAll('#visualPanel .stat-label,#statsContainer strong,#statsContainer .stat-name').forEach(n=>{n.textContent=n.textContent.replace(/\s+(Atk|Def|SpA|SpD|Spe)\b/g,'').replace(/^HP$/,'体力');});
  for(const n of [...$('shinyCheck').closest('label').childNodes])if(n.nodeType===3)n.textContent='';
  $('shinyCheck').closest('label').append(document.createTextNode(' 请求闪光'));
  $('formInput').placeholder='选择形态（默认普通形态）';
  const abilityLabel=$('abilityInput').closest('label').firstChild;if(abilityLabel?.nodeType===3)abilityLabel.textContent='特性（留空自动）';
  $('speciesInput').closest('label').firstChild.textContent='宝可梦物种（中文搜索与选择）';
 }
 function validationUI(){
  const button=element('button','secondary cn-validate','检测合法性');button.id='visualLegalityCheck';button.type='button';decorateIcon(button,'shield');
  const report=element('section','cn-legality-report');report.id='visualLegalityReport';report.setAttribute('aria-live','polite');report.hidden=true;
  $('generateActionPanel').querySelector('.action-bar').append(button);$('generateActionPanel').append(report);
  const snapshot=()=>JSON.stringify({text:window.buildShowdownTextFromVisual(),forceContainer:$('forceContainer').value,honorMode:$('honorMode').value,targetTrainerName:$('targetTrainerName').value,targetLanguage:$('targetLanguage').value});
  let lastSnapshot;const stale=()=>{if(lastSnapshot&&lastSnapshot!==snapshot()&&!report.hidden){report.dataset.state='stale';report.replaceChildren(element('strong','','配置已更改，请重新检测。'));lastSnapshot=null;}};
  document.addEventListener('input',stale);document.addEventListener('change',stale);
  button.onclick=async()=>{
   for(const picker of pickers.values())picker.close();
   report.hidden=false;report.replaceChildren();
   const unknown=[];
   for(const [id,group] of [['speciesInput','speciesNames'],['itemInput','items'],['abilityInput','abilities'],['move1','moves'],['move2','moves'],['move3','moves'],['move4','moves']]){
    if($(id).value.trim()&&!translated(group,$(id).value))unknown.push($(id).closest('label')?.textContent.trim().split('\n')[0]||id);
   }
   if(!$('speciesInput').value.trim())unknown.push('物种');
   const formValue=key($('formInput').value);
   if(formValue&&!pickers.get('formInput').entries.some(x=>key(x.zh)===formValue||key(x.name)===formValue))unknown.push('当前物种的形态');
   const ability=canonical('abilities',$('abilityInput').value);
   if(ability&&!pickers.get('abilityInput').entries.some(x=>x.name===ability))unknown.push('当前物种的特性');
   const moves=['move1','move2','move3','move4'].map(id=>canonical('moves',$(id).value)).filter(Boolean);
   if(new Set(moves).size!==moves.length)unknown.push('招式重复，请选择不同招式');
   if(unknown.length){report.append(element('strong','','请从列表选择有效名称'),element('p','',unknown.join('、')));return;}
   const start=snapshot();lastSnapshot=null;report.dataset.state='pending';const controller=new AbortController();const timer=setTimeout(()=>controller.abort(),120000);
   button.disabled=true;report.append(element('p','','正在生成内存候选并进行合法性检测…'));
   try{
    const response=await fetch('/api/legality/check',{method:'POST',headers:{'Content-Type':'application/json'},signal:controller.signal,body:start});
    const data=await response.json();if(typeof data.valid!=='boolean')throw Error(data.error||'服务尚未提供合法性检测，请刷新后重试。');report.replaceChildren();
    if(start!==snapshot()){report.dataset.state='stale';report.append(element('strong','','检测期间配置已改变，请重新检测。'));return;}
    lastSnapshot=start;report.dataset.state=data.valid?'valid':'invalid';
    const checked=typeof data.candidateLegal==='boolean'&&typeof data.configurationMatches==='boolean'&&!!data.container;
    const title=data.valid?'检测通过：候选合法且满足目标配置':checked&&data.candidateLegal&&!data.configurationMatches?'检测未通过：候选合法，但未满足全部目标配置':checked&&!data.candidateLegal?'检测未通过：候选未通过 PKHeX 合法性分析':'检测未完成：未取得可核对的候选';
    report.append(element('strong','',title));
    if(checked){
     report.append(element('p','', 'PKHeX 本地合法性：'+(data.candidateLegal?'通过':'未通过')),
      element('p','', '目标配置检查：'+(data.configurationMatches?'通过':'未通过')));
    }
    if(data.container)report.append(element('p','','候选格式：'+data.container.toUpperCase()));
    for(const reason of data.summary||[data.error||'未返回检测结果'])report.append(element('p','',reason));
    const lines=[title,...(checked?['PKHeX 本地合法性：'+(data.candidateLegal?'通过':'未通过'),'目标配置检查：'+(data.configurationMatches?'通过':'未通过')]:[]),'',...(data.summary||[])];
    if(data.legalityReport){
     lines.push('',checked?'PKHeX 原始合法性报告（仅判断候选本身）：':'生成过程返回的 PKHeX 原始信息（未取得可核对候选）：',data.legalityReport,'',checked?'Legal! 仅表示候选通过 PKHeX 本地合法性分析，不表示满足请求配置。':'生成过程中的 Legal! 不能据此认定本次检测通过。');
     if(data.candidateLegal&&!data.configurationMatches)report.append(element('p','preview-note','下方的 Legal! 只表示候选本身合法；以上配置差异仍使本次检测不通过。'));
    }
    const details=element('details'),summary=element('summary','','完整检测报告（合法性与目标配置）');
    details.append(summary,element('pre','',data.report||lines.join('\n')));report.append(details);
    report.append(element('p','preview-note','检测不下载、不加入队列，也不代表 HOME 服务器认证；实际生成时仍会重新校验。'));
   }catch(error){report.dataset.state='error';report.replaceChildren(element('strong','','检测未完成'),element('p','',error.name==='AbortError'?'检测超时，请稍后重试。':error.message));}
   finally{clearTimeout(timer);button.disabled=false;}
  };
 }
 async function start(){
  try{
   [catalog,{forms,moveTypes:window.cnMoveTypes,ballNames:window.cnBallNames}]=await Promise.all(['team-catalog.json','visual-catalog.json'].map(async path=>{const r=await fetch('./'+path);if(!r.ok)throw Error('中文词表暂不可用');return r.json();}));
   for(const group of ['speciesNames','items','abilities','moves','types','natures']){lookups[group]=new Map();for(const entry of catalog[group]){lookups[group].set(key(entry.name),entry);if(!lookups[group].has(key(entry.zh)))lookups[group].set(key(entry.zh),entry);}}
   const setup=(id,entries,opts)=>{const picker=new Picker($(id),entries,opts);pickers.set(id,picker);return picker;};
   setup('speciesInput',catalog.speciesNames.filter(x=>x.id>0),{label:'物种',onSelect:updateSpecies});
   setup('formInput',[],{label:'形态',allowEmpty:true,onSelect:updateAbilities});
   setup('abilityInput',catalog.abilities.filter(x=>x.id>0),{label:'特性',allowEmpty:true});
   setup('itemInput',catalog.items.filter(named).sort((a,b)=>a.zh.localeCompare(b.zh,'zh-CN')),{label:'携带道具',allowEmpty:true,kind:'items'});
   for(const id of ['move1','move2','move3','move4'])setup(id,catalog.moves.filter(named).sort((a,b)=>a.zh.localeCompare(b.zh,'zh-CN')),{label:'招式',allowEmpty:true,kind:'moves'});
   const typeMap=new Map(window.cnMoveTypes.map(x=>[x.id,x.type]));
   for(const move of catalog.moves){const type=typeMap.get(move.id);move.moveType=type;move.typeZh=catalog.types[type]?.zh;}
   const previousBall=$('ballSelect').value;
   $('ballSelect').replaceChildren(new Option('自动稀有同色球',''),...window.cnBallNames.map(x=>new Option(x.zh,x.name)));$('ballSelect').value=previousBall;
   localize();updateSpecies();ready=true;validationUI();window.updatePreview();optionsUI();
   // Update summary text using Chinese names after the existing adapter's listeners run.
   const identity=()=>{const n=document.querySelector('.preview-species');if(n)n.textContent=$('speciesInput').value||'选择宝可梦';};
   document.addEventListener('input',identity);document.addEventListener('change',identity);identity();
   document.documentElement.dataset.chineseReady='true';
  }catch(error){console.error(error);const message=element('p','cn-catalog-error','中文选择器加载失败，请刷新后重试。');$('visualPanel').prepend(message);}
 }
 start();
})();
