#!/usr/bin/env python3
"""Resume-safe serial completion through the existing application (never edits its live index)."""
from pathlib import Path
import json,urllib.request,urllib.error,time,subprocess,datetime,os
base=Path('/opt/docker/pkhex-alm/data/library-build');base.mkdir(exist_ok=True)
vault=Path('/opt/docker/pkhex-alm/data/master_vault')
state_path=base/'shiny-status.json'
state=json.loads(state_path.read_text()) if state_path.exists() else {'items':{},'startedAt':datetime.datetime.now(datetime.UTC).isoformat()}
state['running']=True
catalog=json.loads(Path('/home/pi/pkhex-alm-collector/wwwroot/team-catalog.json').read_text())
names={x['id']:x['name'] for x in catalog['speciesNames']}
def publish():
 state['updatedAt']=datetime.datetime.now(datetime.UTC).isoformat()
 tmp=state_path.with_suffix('.tmp');tmp.write_text(json.dumps(state,ensure_ascii=False,indent=2));tmp.replace(state_path)
 public=Path('/home/pi/pkhex-alm-collector/wwwroot/library');public.mkdir(exist_ok=True)
 (public/'shiny-status.json').write_text(state_path.read_text())
 subprocess.run(['docker','cp',str(public/'shiny-status.json'),'pkhex-alm:/app/wwwroot/library/shiny-status.json'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
index=json.loads((vault/'vault_index.json').read_text())
existing={x['Species'] for x in index if x['IsShiny'] and (vault/x['FileName']).exists()}
state['initialShinySpecies']=len(existing);state['totalSpecies']=1025
for sp in range(1,1026):
 if sp in existing:state['items'][str(sp)]={'species':sp,'name':names[sp],'status':'existing-shiny'}
publish()
for sp in range(1,1026):
 if sp in existing:continue
 prev=state['items'].get(str(sp),{})
 if prev.get('status')=='generated-shiny':continue
 name={29:'Nidoran-F',32:'Nidoran-M',774:'Minior-Red'}.get(sp,names[sp])
 state['currentSpecies']=sp;state['currentName']=name;publish()
 started=time.monotonic()
 try:
  req=urllib.request.Request('http://192.168.0.164:8080/api/generate',data=json.dumps({'text':name+'\nLevel: 100\nShiny: Yes','honorMode':'ForceShiny'}).encode(),headers={'Content-Type':'application/json'})
  with urllib.request.urlopen(req,timeout=600) as response:
   response.read();summary=urllib.parse.unquote(response.headers.get('X-Pk-Summary',''))
  latest=json.loads((vault/'vault_index.json').read_text())
  found=[m for m in latest if m['Species']==sp and m['IsShiny'] and (vault/m['FileName']).exists()]
  if not found:raise ValueError('生成返回成功，但未找到闪光母版，保留待复核')
  state['items'][str(sp)]={'species':sp,'name':name,'status':'generated-shiny','files':[m['FileName'] for m in found],'summary':summary,'seconds':round(time.monotonic()-started,2)}
 except Exception as e:
  detail=e.read().decode() if isinstance(e,urllib.error.HTTPError) else str(e)
  state['items'][str(sp)]={'species':sp,'name':name,'status':'needs-review','reason':detail[:3000],'seconds':round(time.monotonic()-started,2)}
 print(sp,name,state['items'][str(sp)]['status'],round(time.monotonic()-started,2),flush=True);publish()
 time.sleep(.15)
state['running']=False;state['completedAt']=datetime.datetime.now(datetime.UTC).isoformat();publish()
