from pathlib import Path
import json,subprocess,urllib.request
b=Path('/opt/docker/pkhex-alm/data/library-build');v=Path('/opt/docker/pkhex-alm/data/master_vault');rows=json.loads((b/'variants/all-metadata.json').read_text())['items'];old=json.loads((v/'vault_index.json').read_text());known={(x['Species'],x['Form'],x['ContainerFormat'],x['IsShiny'])for x in old};todo=[x for x in rows if x['container']in['PK7','PK8','PK9']and x['decoration']in[-1,0]and (x['species'],x['form'],x['container'],x['isShiny'])not in known]
print('Additional verified cache states',len(todo))
with urllib.request.urlopen('http://192.168.0.164:8080/api/swsh/status')as r:assert not json.load(r)['data']['running'],'Active exchange; do not restart'
with urllib.request.urlopen('http://192.168.0.164:8080/api/templates')as r:assert not json.load(r)['prebuild']['running'],'Active prebuild'
subprocess.run(['docker','stop','-t','10','pkhex-alm'],check=True)
merge=r"""from pathlib import Path
import json,datetime,hashlib,shutil
b=Path('/opt/docker/pkhex-alm/data/library-build');v=Path('/opt/docker/pkhex-alm/data/master_vault');index=v/'vault_index.json';entries=json.loads(index.read_text());(b/'variants/vault-index-before-form-merge.json').write_bytes(index.read_bytes());known={(x['Species'],x['Form'],x['ContainerFormat'],x['IsShiny'])for x in entries};added=[]
for x in json.loads((b/'variants/all-metadata.json').read_text())['items']:
 key=(x['species'],x['form'],x['container'],x['isShiny'])
 if x['container']not in['PK7','PK8','PK9']or x['decoration']not in[-1,0]or key in known:continue
 mode='ForceShiny'if x['isShiny']else'HighestHonor_NonShiny';name=f"{x['species']:04d}_{x['form']:02d}_{x['container']}_{mode.upper()}.{x['container'].lower()}"
 dest=v/name
 if dest.exists():continue
 src=Path(x['sourcePath'].replace('/vault/',str(v)+'/').replace('/out/',str(b)+'/'));raw=src.read_bytes();assert hashlib.sha256(raw).hexdigest()==x['sha256'];dest.write_bytes(raw)
 # Numeric GameVersion comes from an existing origin name mapping dumped by the verifier.
 origins=json.loads((b/'variants/origin-versions.json').read_text())
 entries.append(dict(Species=x['species'],Form=x['form'],SpeciesName=x['name'],ContainerFormat=x['container'],HonorMode=mode,OriginVersion=origins[x['origin']],OriginGeneration=x['originGen'],IsShiny=x['isShiny'],HasEarthRibbon=json.loads((b/'variants/ribbon-national.json').read_text())[x['sha256']],RibbonCount=x['ribbons'],Score=x['score'],FileName=name,CreatedAt=datetime.datetime.now(datetime.UTC).isoformat()))
 known.add(key);added.append(name)
new=index.with_name('vault_index.forms-tmp.json');new.write_text(json.dumps(entries,ensure_ascii=False,indent=2));new.replace(index);(b/'variants/imported-files.json').write_text(json.dumps(added,indent=2));print('Added',len(added),'states; master index',len(entries))
"""
try:subprocess.run(['sudo','-n','python3','-c',merge],check=True)
finally:subprocess.run(['docker','start','pkhex-alm'],check=True)
