from pathlib import Path
import struct,json,hashlib,sys,re
def check(ok,info):
 if not ok: raise ValueError(info)
def audit(w):
 data=json.loads((w/'controle-6.json').read_bytes())
 for section in data:
  check(len(section['files'])==4,section['version'])
  for f in section['files']:
   path=w/section['version']/f['file']
   check(path.stat().st_size==f['size'] and hashlib.sha1(path.read_bytes()).hexdigest()==f['sha1'],path.name)
 check(sum(sum(v['validated'].values()) for v in data)==2596,'bundle blocks')
 verify_frames(w, False)

def verify_frames(w, seventh):
 clips=json.loads((w/'cycles.json').read_bytes())
 required={6912,7598,7604,7605,7606,7607,7610,7654,7655,7656,7657,7660,7661,7662,7663,7668}
 if seventh: required={6915,6916,6932,6933,6934,6935}
 check({v['id'] for v in clips}==required and len(clips)==len(required),'models')
 n=m=a=0
 for c in clips:
  check(c['fps']==25 and c['width']==c['height']==256 and (c['x'],c['y'])==(128,184),'geometry')
  check('AnimStatique_1' in c['cycles'],'missing static')
  for label,count in c['cycles'].items():
   check(re.fullmatch('Anim(?:Statique|Marche|Course|Hit|Mort|Attaque[0-9]+)_[15]',label),label)
   folder=w/'render'/str(c['id'])/label
   check(1<=count<250 and len(list(folder.glob('*.png')))==count,label)
   seen=set()
   for i in range(count):
    file=folder/(str(i+1)+'.png')
    b=file.read_bytes()
    check(b.startswith(bytes.fromhex('89504e470d0a1a0a0000000d49484452')) and struct.unpack_from('>2I2B',b,16)==(512,512,8,6),file.name)
    seen.add(hashlib.sha256(b).digest())
   if count>1:
    check(len(seen)>1,label+' repeated frame')
    a+=1
   n+=count
   m+=1
 check((m,n)==((104,2641) if seventh else (89,1460)),'frame count')
 print(f'OK: {len(clips)} converted models, {m} clips ({a} animated), {n} RGBA frames')
if __name__=='__main__':
 if '--vii' in sys.argv:verify_frames(Path(sys.argv[1]),True)
 else:audit(Path(sys.argv[1]))
