"""Run bounded candidate checks on an isolated service; verify no vault/export writes."""
import urllib.request,json,urllib.error,hashlib,argparse
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('--url',default='http://127.0.0.1:18121');p.add_argument('--state',type=Path);p.add_argument('--out',type=Path,required=True);a=p.parse_args()
def snapshot():
 return {str(p.relative_to(a.state)):hashlib.sha256(p.read_bytes()).hexdigest() for d in ['test-data','test-exports'] for p in (a.state/d).rglob('*') if p.is_file()} if a.state else None
before=snapshot();out=[]
cases=[('native','Dondozo\nLevel: 100\nShiny: No','PK9',True),('invalid','NotAPokemon\nLevel: 100',None,False),('tracker','Regidrago\nLevel: 100\nShiny: No','PK9',False),('impossible-move','Dondozo\nLevel: 100\nShiny: No\n- Spacial Rend','PK9',False),('configuration-differences','Gardevoir @ Gardevoirite\nLevel: 100\nTera Type: Fairy\nEVs: 4 HP / 252 SpA / 252 Spe','PK8',False)]
cases.append(('mint-and-equivalent-evs','Gardevoir @ Choice Specs\nAbility: Trace\nLevel: 100\nShiny: No\nTimid Nature\nEVs: 252 SpA / 4 SpD / 252 Spe\n- Moonblast\n- Psychic\n- Shadow Ball\n- Thunderbolt','PK8',True))
for name,text,container,expected in cases:
 req=urllib.request.Request(a.url+'/api/legality/check',data=json.dumps({'text':text,'forceContainer':container}).encode(),headers={'Content-Type':'application/json'})
 try:r=urllib.request.urlopen(req,timeout=180)
 except urllib.error.HTTPError as e:r=e
 d=json.load(r);out.append({'name':name,'status':r.status,'result':d});print(name,r.status,json.dumps(d,ensure_ascii=False),flush=True)
 assert d['valid']==expected,(name,d)
 if r.status==200:
  assert d['valid']==(d['candidateLegal'] and d['configurationMatches'])
  assert d['configurationMatches']==(len(d['differences'])==0)
  assert d['report'].startswith('综合结论：检测'+('通过' if expected else '未通过'))
  assert 'PKHeX 本地合法性：' in d['report'] and '目标配置检查：' in d['report']
  assert 'Legal! 仅表示候选通过' in d['report']
 if name=='configuration-differences':
  assert d['candidateLegal'] and not d['configurationMatches']
  assert {'携带道具','太晶属性'}<={x['field'] for x in d['differences']}
  assert all(x['requested'] and x['actual'] for x in d['differences'])
  assert '努力值' in {x['field'] for x in d['adjustments']}
  assert '努力值' not in {x['field'] for x in d['differences']}
assert before==snapshot(),'Detection changed vault/exports'
a.out.write_text(json.dumps({'cases':out,'vaultAndExportsUnchanged':a.state is not None},ensure_ascii=False,indent=2),encoding='utf-8')
