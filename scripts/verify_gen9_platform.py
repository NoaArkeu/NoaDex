import argparse
import json
import urllib.error
import urllib.request
from pathlib import Path

p=argparse.ArgumentParser();p.add_argument('--url',required=True);p.add_argument('--out',type=Path,required=True)
a=p.parse_args();a.out.mkdir(parents=True,exist_ok=True)
def request(path,body=None):
    req=urllib.request.Request(a.url+path,data=None if body is None else json.dumps(body).encode(),headers={'Content-Type':'application/json'})
    with urllib.request.urlopen(req,timeout=150) as r:return r.read(),dict(r.headers)
health=json.loads(request('/api/health')[0]);assert health['trackerPolicy']=='gen9-zero-v1',health
audit=json.loads(request('/api/vault/sample-audit',{'count':24,'seed':1153088367})[0]);assert audit['failed']==0,audit
generated=[]
for name,text,container in [('regidrago','Regidrago\nLevel: 100\nShiny: No',None),
                             ('regidrago-shiny','Regidrago\nLevel: 100\nShiny: Yes',None),
                             ('dondozo','Dondozo\nLevel: 100\nShiny: No','PK9')]:
    raw,headers=request('/api/generate',{'text':text,'forceContainer':container})
    ext='.pk9' if container=='PK9' else '.pk8';(a.out/(name+ext)).write_bytes(raw)
    generated.append({'name':name,'bytes':len(raw),'summary':headers.get('X-Pk-Summary',headers.get('X-PK-Summary',''))})
try:
    request('/api/generate',{'text':'Regidrago\nLevel: 100\nShiny: No','forceContainer':'PK9'})
    raise AssertionError('Cross-generation PK9 should fail')
except urllib.error.HTTPError as ex:
    error=json.loads(ex.read());assert 'HOME' in error['error'] and 'PK8' in error['error'],error
report={'health':health,'sample':{'passed':audit['passed'],'failed':audit['failed']},'generated':generated,'blockedPK9':error}
(a.out/'platform.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({'health':health,'samplePassed':audit['passed'],'generated':len(generated),'pk9Rejected':True},ensure_ascii=False))
