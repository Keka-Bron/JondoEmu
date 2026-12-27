"""Rebuild local portrait and spell archives from eight supplied packages. No network or install."""
from pathlib import Path
import struct,json,re,hashlib
import argparse
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("manifests",type=Path)
parser.add_argument("packages",type=Path)
parser.add_argument("output",type=Path)
parser.add_argument("vii",type=Path)
parser.add_argument("viii",type=Path)
args=parser.parse_args()
folder=args.manifests
out=args.output
if not __debug__: raise RuntimeError("Run without -O")
out.mkdir(exist_ok=True)
def save(p,data):
 path=out/p
 if not path.resolve().is_relative_to(out.resolve()):raise ValueError(p)
 path.parent.mkdir(exist_ok=True,parents=True)
 if path.exists():
  if path.read_bytes()!=data:raise ValueError('Different file '+p)
  return
 with path.open('xb') as fd:fd.write(data)
def check(test,label):
 if not test:raise ValueError(label)
def n(p):return struct.unpack_from('<I',b,p)[0]
def field(p,k):
 v=p-struct.unpack_from('<i',b,p)[0]
 off=4+2*k
 if off>=struct.unpack_from('<H',b,v)[0]:return 0
 d=struct.unpack_from('<H',b,v+off)[0]
 return p+d if d else 0
def arr(p,k):
 a=field(p,k)
 if not a:return 0,0
 a+=n(a)
 return a+4,n(a)
def tbl(p,k):
 a,sz=arr(p,k)
 for i in range(a,a+sz*4,4):yield i+n(i)
def raw(p,k):
 a,sz=arr(p,k)
 return b[a:a+sz]
def num(p,k):
 a=field(p,k)
 return struct.unpack_from('<q',b,a)[0] if a else 0

def recover(version,section,pattern,sources):
 global b
 b=(folder/('6.0_'+version+'.manifest')).read_bytes()
 frag=next(x for x in tbl(n(0),0)if raw(x,0).decode()==section)
 files=[p for p in tbl(frag,1) if re.search(pattern,raw(p,0))]
 check(len(files)==12,'Twelve expected paths')
 block={}
 used={}
 for q in tbl(frag,2):
  key=raw(q,0).hex()
  if key not in sources:continue
  content=(args.packages/key).read_bytes()
  check(len(content)==max(num(c,2)+num(c,1)for c in tbl(q,1)),key)
  for c in tbl(q,1):
   sha=raw(c,0)
   data=content[num(c,2):num(c,2)+num(c,1)]
   check(len(data)==num(c,1) and hashlib.sha1(data).digest()==sha,key+' integrity failure')
   block[sha]=data
  used[key]=arr(q,1)[1]
 check(set(used)==set(sources),'Unexpected bundle name')
 print(section,'validated',sum(used.values()),'blocks')
 results=[]
 for p in files:
  name=Path(raw(p,0).decode()).name
  chunks=sorted((num(c,2),num(c,1),raw(c,0))for c in tbl(p,3))or [(0,num(p,1),raw(p,2))]
  if any(k not in block for _,_,k in chunks):
   raise ValueError('Missing '+name)
  buf=bytearray()
  for offset,size,key in chunks:
   check(len(buf)==offset and len(block[key])==size,name)
   buf.extend(block[key])
  check(len(buf)==num(p,1)and hashlib.sha1(buf).digest()==raw(p,2),name)
  if section=='bones':check(buf.startswith(b'UnityFS\0'),name)
  save(version+'/'+name,buf)
  print(name,len(buf))
  results.append(dict(file=name,size=len(buf),sha1=raw(p,2).hex()))
 return dict(version=version,validated=used,files=results)
recovered=recover('2.69.3.9','main',rb'gfx/(?:items/bitmap|monsters/monsters|spells/spells).*\.d2p$',["e83e01e69ceb343ca99c0a6198e45789ef245fd5","2fd0e4daca12574e90622af3c0806b3616457d94","e2dc82ea6be7a6d5b4f305a7938e3a7a4097e71e","ca41da8b81efd734b0562240e1388d24c8ce8770","59d084e7c4a0504864869d563456d221fab38b18","250277be08e77c81ac383fe53f070a954d4e19cc","2d6f688e7c54c5802e8db624c733d1ad74cf89b2","b88c8c30225f9296948148d551c6e451bd9d68a8"])
save('controle-8.json',json.dumps(recovered,indent=2).encode())
def readindex(data):
 base,sz,start,count,prop,pc=struct.unpack_from('>6I',data,len(data)-24)
 assert data[:2]==b'\x02\x01' and start+count*10<=prop<=len(data)-24 and count<65536
 for i in range(count):
  n=struct.unpack_from('>H',data,start)[0]
  start+=2
  name=data[start:start+n].decode()
  start+=n
  off,size=struct.unpack_from('>II',data,start)
  start+=8
  assert base+off+size<=base+sz<=len(data)
  yield name,data[base+off:base+off+size]
images={'monsters':{},'items':{},'spells':{}}
for entry in recovered['files']:
 name=entry['file']
 category='items' if name.startswith('bitmap') else 'monsters' if name.startswith('monsters') else 'spells'
 for label,png in readindex((out/recovered['version']/name).read_bytes()):
  match=re.fullmatch(r'sort_(\d+)\.png' if category=='spells' else r'(\d+)\.png',label)
  if not match: continue
  ident=int(match[1])
  check(ident not in images[category] or images[category][ident]==png,label+' conflict')
  images[category][ident]=png

import zlib
def validate(png):
 check(png[:8]==b'\x89PNG\r\n\x1a\n' and len(png)<1024*1024,'Bad PNG')
 w,h=struct.unpack_from('>2I',png,16)
 check(0<w<=512 and 0<h<=512,'Unexpected dimensions')
 offset=8
 while offset<len(png):
  size,tag=struct.unpack_from('>I4s',png,offset)
  end=offset+8+size
  check(end+4<=len(png) and zlib.crc32(png[offset+4:end])==struct.unpack_from('>I',png,end)[0],'PNG checksum')
  offset=end+4
 check(tag==b'IEND','No IEND')
for season,source in [('vii',args.vii),('viii',args.viii)]:
 d=json.loads(source.read_bytes())
 check(d['revision'].startswith('9217317b' if season=='vii' else '086f8d63'),'Wrong season')
 files={}
 for k,img in images.items():
  expected={v['id' if k=='monsters' else 'iconId'] for v in d[k] if v['id' if k=='monsters' else 'iconId']>0}
  if k=='items' and season=='viii' and 'treats' in d:
   # Alterations also use item bitmaps. The scaled Spiritites are 31097-31102.
   expected.update(row['iconId'] for row in d['alterations'] if row['iconId']>0)
  missing=sorted(expected-set(img))
  print(season,k,len(expected)-len(missing),'of',len(expected),'missing',missing)
  for uid in sorted(expected & img.keys()):
   art=img[uid]
   validate(art)
   key=k+'/'+str(uid)
   save(season+'/'+key+'.png',art)
   files[key]=hashlib.sha256(art).hexdigest()
 save(season+'/icons.json',json.dumps(files,sort_keys=True,indent=2).encode())
