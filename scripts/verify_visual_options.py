"""Check reference move groups, recommendation compatibility and absence of vault/export writes."""
import argparse,hashlib,json,urllib.request,urllib.error
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('--url',default='http://127.0.0.1:18125');p.add_argument('--state',type=Path);p.add_argument('--out',type=Path,required=True);a=p.parse_args()
catalog=json.loads(Path('wwwroot/team-catalog.json').read_text(encoding='utf-8'))
moves={x['name']:x['id'] for x in catalog['moves']};items={x['name']:x['id'] for x in catalog['items']}
def snapshot():
 return {str(f.relative_to(a.state)):hashlib.sha256(f.read_bytes()).hexdigest() for name in ['test-data','test-exports'] for f in (a.state/name).rglob('*') if f.is_file()} if a.state else None
before=snapshot();results=[]
cases=[('gardevoir',{'header':'Gardevoir','forceContainer':'PK8'},['Moonblast','Psychic'],['Spacial Rend']),('dondozo',{'header':'Dondozo','forceContainer':'PK9'},['Wave Crash','Order Up'],['Spacial Rend']),('indeedee-f',{'header':'Indeedee-F (F)','forceContainer':'PK8'},['Follow Me','Helping Hand'],['Spacial Rend']),('indeedee-m',{'header':'Indeedee (M)','forceContainer':'PK8'},['Psychic'],['Follow Me']),('pikachu',{'header':'Pikachu','forceContainer':'PK8'},['Thunderbolt'],['Spacial Rend']),('unknown',{'header':'NotAPokemon'},[],[]),('tracker',{'header':'Regidrago','forceContainer':'PK9'},[],[])]
for name,body,allowed,denied in cases:
 req=urllib.request.Request(a.url+'/api/visual/options',data=json.dumps(body).encode(),headers={'Content-Type':'application/json'})
 try:r=urllib.request.urlopen(req,timeout=180)
 except urllib.error.HTTPError as error:r=error
 d=json.load(r);results.append({'name':name,'request':body,'status':r.status,'result':d})
 assert d['available']==(name not in ['unknown','tracker']),(name,d)
 if d['available']:
  assert r.status==200 and len(d['legalMoves'])==len(set(d['legalMoves']))
  assert set(moves[x] for x in allowed)<=set(d['legalMoves']),(name,allowed)
  assert not set(moves[x] for x in denied)&set(d['legalMoves']),(name,denied)
  assert len(d['recommendedItems'])>=5 and len(d['recommendedItems'])==len(set(d['recommendedItems']))
  if name=='dondozo':assert items['Booster Energy'] not in d['recommendedItems']
  if name=='pikachu':assert d['recommendedItems'][0]==items['Light Ball']
  if body.get('forceContainer')=='PK8':assert items['Clear Amulet'] not in d['recommendedItems']
 print(name,r.status,'legal:',len(d['legalMoves']),'recommended:',len(d['recommendedItems']),flush=True)
assert before==snapshot(),'Reference lookup wrote vault/exports'
a.out.write_text(json.dumps({'cases':results,'vaultAndExportsUnchanged':a.state is not None},ensure_ascii=False,indent=2),encoding='utf-8')
