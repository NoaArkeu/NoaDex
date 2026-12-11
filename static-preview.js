/* Static appearance preview: no API, network, generation, download or exchange code. */
const $=id=>document.getElementById(id);
function generatePk(){}
function updatePreview(){
 const text=$('speciesInput').value+'\nLevel: '+$('levelInput').value+'\nShiny: Yes\nModest Nature';
 $('showdownPreview').textContent=text;
}
function switchMode(mode){
 for(const [name,id] of [['visual','Visual'],['raw','Raw'],['vault','Vault'],['lan','Lan']]){
  $('tab'+id).classList.toggle('active',name===mode);$(name+'Panel').classList.toggle('hidden',name!==mode);
 }
 $('generateActionPanel').classList.toggle('hidden',mode==='vault'||mode==='lan');
}
for(const [name,id] of [['visual','Visual'],['raw','Raw'],['vault','Vault'],['lan','Lan']])$('tab'+id).onclick=()=>switchMode(name);
$('vaultInfo').textContent='母版库 · 界面预览';
$('vaultBrowseSummary').textContent='界面预览，不连接数据库';
$('swshQueueList').textContent='交换队列展示区域';
$('swshReceivedList').textContent='收件展示区域';
$('swshLogBox').textContent='此预览不连接交换服务。';
const n=document.createElement('option');n.value='Modest';n.textContent='内敛 (+特攻 −攻击)';$('natureSelect').append(n);
const stats=[['HP','HP',1],['Atk','攻击',0],['Def','防御',0],['SpA','特攻',32],['SpD','特防',1],['Spe','速度',32]];
for(const [key,label,value] of stats){
 const row=document.createElement('div');row.className='stat-row';
 row.innerHTML='<div class="stat-name">'+label+'</div><input type="range" min="0" max="32" value="'+value+'"><input type="number" value="'+value+'"><div class="stat-ev-tag">'+value+' 点</div>';
 $('statsContainer').append(row);
}
$('poolUsed').textContent='66';$('poolLeft').textContent='0';
updatePreview();
document.addEventListener('DOMContentLoaded',()=>{
 // The layout adapter has finished moving controls. Disable all business actions.
 const navigation=new Set(['tabVisual','tabRaw','tabVault','tabLan']);
 for(const b of document.querySelectorAll('button')){
  if(navigation.has(b.id)||b.classList.contains('theme-toggle'))continue;
  b.disabled=true;b.onclick=null;b.title='仅展示外观';
 }
 for(const control of document.querySelectorAll('input,select,textarea')){control.disabled=true;control.removeAttribute('oninput');control.removeAttribute('onchange');}
 for(const link of document.querySelectorAll('a')){link.href='#';link.removeAttribute('download');link.onclick=e=>e.preventDefault();}
});
