#!/usr/bin/env python3
"""Variant-aware library completion; serial requests; never edits online vault_index."""
from pathlib import Path
import json,urllib.request,urllib.error,urllib.parse,time,datetime
base=Path('/opt/docker/pkhex-alm/data/library-build');out=base/'variants';out.mkdir(exist_ok=True)
(out/'files').mkdir(exist_ok=True)
roster=json.loads((base/'form-roster.json').read_text())
actual=json.loads(Path('/tmp/collector-form-audit/master-actual.json').read_text())
existing={(x['species'],x['form'],x['shiny'])for x in actual}
state_path=out/'status.json';state=json.loads(state_path.read_text())if state_path.exists()else {'items':{},'startedAt':datetime.datetime.now(datetime.UTC).isoformat()}
state['running']=True
items=[x for x in roster['items']if x['decoration']in[-1,0]and x['showdownParses']and any(c in ['PK7','PK8','PK9']for c in x['containers'])and not(x['species']in[414,1007,1008]and x['form']>0)]
items.sort(key=lambda x:(not x['genderMechanic'],x['form']==0,x['species'],x['form']))
state['totalForms']=len(items);state['plannedStates']=len(items)*2

def publish():
 state['updatedAt']=datetime.datetime.now(datetime.UTC).isoformat();tmp=state_path.with_suffix('.tmp');tmp.write_text(json.dumps(state,ensure_ascii=False,indent=2));tmp.replace(state_path)
for x in items:
 for shiny in [True,False]:
  key=x['key']+('_SHINY'if shiny else '_NONSHINY')
  if key in state['items']and state['items'][key]['status']in['existing','generated']:continue
  if(x['species'],x['form'],shiny)in existing:
   state['items'][key]={'species':x['species'],'form':x['form'],'shiny':shiny,'status':'existing'};continue
  state['current']=key;publish();begin=time.monotonic();attempts=[];success=False
  for fmt in [c for c in x['containers']if c in ['PK8','PK7','PK9']]:
   text=x['showdownName']+'\nLevel: 100\nShiny: '+('Yes'if shiny else 'No')
   if x['genderMechanic']:text=x['showdownName']+(' (F)'if x['gender']==1 else ' (M)')+'\nLevel: 100\nShiny: '+('Yes'if shiny else 'No')
   if x['item']:text+='\n' # item-dependent alternate forms are finalized and rechecked by the standalone pass
   try:
    req=urllib.request.Request('http://192.168.0.164:8080/api/generate',data=json.dumps({'text':text,'honorMode':'ForceShiny'if shiny else 'HighestHonor','forceContainer':fmt,'defaultShiny':False}).encode(),headers={'Content-Type':'application/json'})
    with urllib.request.urlopen(req,timeout=120)as r:raw=r.read();summary=urllib.parse.unquote(r.headers.get('X-Pk-Summary',''))
    file=key+'_'+fmt+'.'+fmt.lower();(out/'files'/file).write_bytes(raw)
    state['items'][key]={'species':x['species'],'form':x['form'],'shiny':shiny,'status':'generated','fileName':file,'container':fmt,'summary':summary,'seconds':round(time.monotonic()-begin,2)};success=True;break
   except Exception as e:
    reason=e.read().decode()if isinstance(e,urllib.error.HTTPError)else str(e);attempts.append({'container':fmt,'reason':reason[:2200]})
  if not success:state['items'][key]={'species':x['species'],'form':x['form'],'shiny':shiny,'status':'needs-review','attempts':attempts,'seconds':round(time.monotonic()-begin,2)}
  print(key,state['items'][key]['status'],round(time.monotonic()-begin,1),flush=True);publish()
state['running']=False;state['completedAt']=datetime.datetime.now(datetime.UTC).isoformat();publish()
