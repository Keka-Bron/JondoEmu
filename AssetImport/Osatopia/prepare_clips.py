from pathlib import Path
import struct,zlib,re,collections
import sys
w=Path(sys.argv[1]).resolve()
def u16(b,p=0): return int.from_bytes(b[p:p+2],'little')
def tags(data,p=0):
 while p<len(data):
  h=u16(data,p);p+=2
  size=h&63
  if size==63:size=int.from_bytes(data[p:p+4],'little');p+=4
  yield h>>6,data[p:p+size]
  p+=size
  if h>>6==0:return
def movie(f):
 data=f.read_bytes();s=zlib.decompress(data[8:]);p=(5+4*(s[0]>>3)+7)//8
 table=list(tags(s,p+4))
 syms={}
 for tag,d in table:
  if tag not in [56,76]:continue
  at=2
  for i in range(u16(d)):
   ident=u16(d,at);end=d.index(b'\x00',at+2);syms[d[at+2:end].decode()]=ident;at=end+1
 sprites={u16(d):u16(d,2) for tag,d in table if tag==39}
 return data[3],s[:p+4],syms,sprites,table

import json
def packbits(items):
 bits=''.join(format(x & ((1<<n)-1),'0%db'%n) for x,n in items)
 bits+='0'*(-len(bits)%8)
 return int(bits,2).to_bytes(len(bits)//8,'big')
def tag(i,v=b''):
 n=len(v)
 return struct.pack('<H',(i<<6)+min(n,63))+(struct.pack('<I',n) if n>=63 else b'')+v
def make(file,folder,static_only):
 version,head,syms,sprites,table=movie(file)
 # Preserve the registration point of every symbol on a common stage.
 # Only visual definitions get passed to the renderer. No ActionScript.
 out=folder/file.stem
 out.mkdir(exist_ok=True,parents=True)
 width,height=256,256
 tx,ty=128,184
 rect=packbits([(15,5),(0,15),(width*20,15),(0,15),(height*20,15)])
 place=packbits([(0,2),(15,5),(tx*20,15),(ty*20,15)])
 art=b''.join(tag(i,d) for i,d in table if i in (2,22,32,36,39,46,83,84))
 cycles={}
 for label,idx in syms.items():
  if not re.fullmatch('Anim(?:Statique|Marche|Course|Hit|Mort|Attaque[0-9]+)_[15]',label):continue
  if static_only and label!='AnimStatique_1':continue
  frames=sprites[idx]
  if not (0<frames<250):raise ValueError(label)
  body=rect+head[-4:-2]+struct.pack('<H',frames)
  body+=tag(69,b'\0'*4)+art+tag(26,struct.pack('<BHH',6,1,idx)+place)
  body+=tag(1)*frames+tag(0)
  (out/(label+'.swf')).write_bytes(b'FWS'+bytes([version])+struct.pack('<I',8+len(body))+body)
  cycles[label]=frames
 if 'AnimStatique_1' not in cycles:raise ValueError(file.name)
 return dict(id=int(file.stem),width=width,height=height,x=tx,y=ty,fps=u16(head,len(head)-4)/256,cycles=cycles)
if __name__=='__main__':
 import sys
 mode='poses' if '--poses' in sys.argv else 'cycles'
 result=[]
 models=(6912,7598,7604,7605,7606,7607,7610,7654,7655,7656,7657,7660,7661,7662,7663,7668)
 if "--vii" in sys.argv: models=(6915,6916,6932,6933,6934,6935)
 for ident in models:
  file=w/'flash'/f'{ident}.swf'
  if file.stem in ('6906','7611','7625','7636'): continue
  result.append(make(file,w/mode,mode=='poses'))
 (w/(mode+'.json')).write_text(json.dumps(result,indent=2),'utf8')
 print(len(result),'models,',sum(len(row['cycles'])for row in result),'clips,',sum(sum(row['cycles'].values())for row in result),'frames')
