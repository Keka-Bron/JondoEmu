"""Export the 151 verified VII symbols using JPEXS 26.6.0 and resvg-js 2.6.2."""
from pathlib import Path
import hashlib, subprocess, sys, tempfile
import struct,zlib
def transparent(v):
    body=zlib.decompress(v[8:]) if v[:3]==b'CWS' else v[8:]
    pos=(5+(body[0]>>3)*4+7)//8+4
    out=bytearray(body[:pos])
    while pos<len(body):
        begin=pos
        head,=struct.unpack_from('<H',body,pos)
        pos+=2
        n=head&63
        if n==63:
            n,=struct.unpack_from('<I',body,pos)
            pos+=4
        pos+=n
        if head>>6!=9:
            out.extend(body[begin:pos])
    return b'FWS'+v[3:4]+struct.pack('<I',8+len(out))+out

if __name__ == '__main__':
    source, jar, icons = map(Path,sys.argv[1:])
    ids = sorted(set(range(6981,7138)) - {7001,7024,7025,7026,7027,7028})
    records = {i:(source/f'{i}.swf').read_bytes() for i in ids}
    if hashlib.sha256(b''.join(records.values())).hexdigest() != 'd3b54f50986f3cf035aff55d03075df30346aefd296d0bbd095c4d8ccd8f07d9':
        raise ValueError('Expected the 151 original 2.64.7.22 SWFs')
    with tempfile.TemporaryDirectory() as tmp:
        folder = Path(tmp)/'swf'
        folder.mkdir()
        for i,v in records.items():
            (folder/f'{i}.swf').write_bytes(transparent(v))
        frames = Path(tmp)/'svg'
        subprocess.run(['java','-Djava.awt.headless=true','-jar',str(jar),'-format','frame:svg',
                        '-select','1','-export','frame',str(frames),str(folder)],check=True)
        subprocess.run(['node',str(Path(__file__).with_suffix('.cjs')),str(frames),str(icons)],check=True)
