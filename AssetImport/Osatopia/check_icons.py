from pathlib import Path
import json,re,sys
def scan(client,catalogue):
 r=client/'Dofus_Data/StreamingAssets/Content/Picto'
 data=json.loads(catalogue.read_bytes())
 result={}
 for name,key in [('Monsters','id'),('Spells','iconId'),('Items','iconId')]:
  catalog=(r/name/'catalog_1.0.bin').read_bytes()
  regex=rb'sort_([0-9]+)\.png' if name=='Spells' else rb'(?<![0-9])([0-9]+)\.png'
  found=set(map(int,re.findall(regex,catalog)))
  if len(found)<500:raise ValueError('Unrecognized catalog '+name)
  named={str(v['id']):v[key] for v in data[name.lower()]}
  missing={k:i for k,i in named.items() if i>0 and i not in found}
  result[name]=dict(total=len(named),unknown=[k for k,i in named.items() if i<=0],unmatched=missing)
  print(name,len(named),'records,',len(result[name]['unknown']),'nonpositive IDs,',len(missing),'no matching filename')
 return result
if __name__=='__main__':
 client,seven,eight,output=map(Path,sys.argv[1:])
 report={s:scan(client,f)for s,f in [('VII',seven),('VIII',eight)]}
 output.write_text(json.dumps(report,indent=2),encoding='utf8')
