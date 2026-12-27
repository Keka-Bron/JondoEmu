"""Rebuild local models from six supplied packages. No network or install."""
from pathlib import Path
import struct,json,re,hashlib
import argparse
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("manifests",type=Path)
parser.add_argument("packages",type=Path)
parser.add_argument("output",type=Path)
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
 check(len(files)==4,'Four expected paths')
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
  print(name,len(buf),buf[:22])
  results.append(dict(file=name,size=len(buf),sha1=raw(p,2).hex()))
 return dict(version=version,validated=used,files=results)
flash=recover('2.69.3.9','main',rb'bones0_(25|40|48|49)\.d2p$',["3607ac76aa01f5739b3f3fe57854ffb14866a0a1","28f4f1c1b881949ac0b5087d10fac1b7753ddbff","0dd172f52f9c328d2e44e2db6ec57354fced972e","306b88e097d265ffabf45ff1d956330c9c48d069"])
unity=recover('3.3.20.19','bones',rb'bones_assets_bone_(6906|7611|7625|7636)\.bundle$',["147a177aec611cf186bd116dbf4de01bb2b2edbf","07b94d69c08c60c8ece675dd61d2cddc5f2b3fcc"])
save('controle-6.json',json.dumps([flash,unity],indent=2).encode())

import zlib
expected={6906,7611,7625,7636,6912,7598,7604,7605,7606,7607,7610,7654,7655,7656,7657,7660,7661,7662,7663,7668}
def readindex(data):
 base,sz,start,count,prop,pc=struct.unpack_from('>6I',data,len(data)-24)
 assert data[:2]==b'\x02\x01' and start+count*10<=prop<=len(data)-24 and count<1024
 for i in range(count):
  n=struct.unpack_from('>H',data,start)[0]
  start+=2
  name=data[start:start+n].decode()
  start+=n
  off,size=struct.unpack_from('>II',data,start)
  start+=8
  assert base+off+size<=len(data)
  yield name,data[base+off:base+off+size]
checks=[]
for file in sorted((out/'2.69.3.9').glob('*.d2p')):
 for name,data in readindex(file.read_bytes()):
  if not re.fullmatch(r'\d+\.swl',name) or int(name[:-4]) not in expected:continue
  actor=int(name[:-4])
  assert data[:1]==b'L'
  count=struct.unpack_from('>I',data,6)[0]
  assert 0<count<2048
  pos=10
  symbols=[]
  for _ in range(count):
   ln=struct.unpack_from('>H',data,pos)[0];pos+=2
   symbols.append(data[pos:pos+ln].decode());pos+=ln
  swf=data[pos:]
  assert swf.startswith(b'CWS')
  size=struct.unpack_from('<I',swf,4)[0]
  assert size<32*1024*1024
  dc=zlib.decompressobj()
  expanded=dc.decompress(swf[8:],size)
  assert len(expanded)==size-8 and dc.eof and not dc.unused_data
  rlen=(5+4*(expanded[0]>>3)+7)//8
  fps,frames=struct.unpack_from('<HH',expanded,rlen)
  assert fps and frames
  checks.append(dict(model=actor,archive=file.name,sha256=hashlib.sha256(swf).hexdigest(),frames=frames,fps=fps/256,labels=symbols))
  print(actor,len(symbols),symbols[:2])
  target=out/'flash'/f'{actor}.swf'
  target.parent.mkdir(exist_ok=True)
  if not target.exists():
   with target.open('xb') as f:f.write(swf)
  assert target.read_bytes()==swf
assert len(checks)==len(expected)==20 and set(c['model']for c in checks)==expected
(out/'flash-20.json').write_text(json.dumps(checks,indent=2),'utf8')
