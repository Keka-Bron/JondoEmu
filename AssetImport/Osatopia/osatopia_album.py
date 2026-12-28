"""Offline export of the normal and Kroma library symbols (2.69.3.9).
Usage: python osatopia_album.py INPUT JAR ICONS
INPUT contains 7406.swf ... 7555.swf, 78.png, 82.png and 203.png from
the local client. Use JPEXS 26.6.0 with Java in headless mode.
"""
import hashlib, json, subprocess, sys, tempfile
from pathlib import Path
import struct, zlib
def stage(v, kind):
    body = zlib.decompress(v[8:]) if v[:3]==b'CWS' else v[8:]
    start = (5+(body[0]>>3)*4+7)//8+4
    pos = start
    out = bytearray(body[:start])
    symbols = {}
    while pos < len(body):
        begin = pos
        head, = struct.unpack_from('<H',body,pos)
        pos += 2
        size = head & 63
        code = head >> 6
        if size == 63:
            size, = struct.unpack_from('<I',body,pos)
            pos += 4
        payload = body[pos:pos+size]
        pos += size
        if code == 76:
            i = 2
            for _ in range(int.from_bytes(payload[:2],'little')):
                end = payload.index(0,i+2)
                symbols[payload[i+2:end].decode()] = int.from_bytes(payload[i:i+2],'little')
                i = end+1
        if code in (2,22,32,39,83,46,84,6,20,21,35,36,90,69):
            out.extend(body[begin:pos])
    # Place the exported symbol on the stage without loading any ActionScript.
    matrix = b'\x00'
    placement = struct.pack('<BHH',6,1,symbols[kind])+matrix
    out.extend(struct.pack('<H',(26<<6)+len(placement))+placement+b'\x40\0\0\0')
    return b'FWS'+v[3:4]+struct.pack('<I',8+len(out))+out

def install(frames, source, icons):
    hashes = {}
    seen = set()
    for i in [78,82,203,*range(7406,7556)]:
        for kind in (('Normal','Chroma') if i>=7406 else ('Award',)):
            file = source/f'{i}.png' if kind=='Award' else frames/f'{kind}{i}.swf'/'1.png'
            data = file.read_bytes()
            digest = hashlib.sha256(data).hexdigest()
            if not data.startswith(b'\x89PNG\r\n\x1a\n') or len(data)>1048576 or digest in seen:
                raise ValueError(file)
            if i>=7406 and (len(data)<1024 or struct.unpack_from('>II',data,16)!=(120,120)):
                raise ValueError(file)
            seen.add(digest)
            key = f'album/{kind}{i}'
            hashes[key] = digest
            (icons/'album').mkdir(parents=True,exist_ok=True)
            (icons/(key+'.png')).write_bytes(data)
    index = json.dumps(hashes, sort_keys=True, separators=(',',':')).encode()
    (icons/'album.json').write_bytes(index)
    print(hashlib.sha256(index).hexdigest().upper())

if __name__ == '__main__':
    source, jar, icons = map(Path,sys.argv[1:])
    sources = [(source/f'{i}.swf').read_bytes() for i in range(7406,7556)]
    if hashlib.sha256(b''.join(sources)).hexdigest() != '5b97786a8b483385bab61cb2c7b2131d6ec1a2d4704af43e54acfcd8581ad08a':
        raise ValueError('Expected the 150 illustration files from 2.69.3.9')
    awards = [(source/f'{i}.png').read_bytes() for i in (78,82,203)]
    if hashlib.sha256(b''.join(awards)).hexdigest() != '834bf7379a2b0f9ca6231b7d5d34f9f64412f28bc1d53047f2d69239201ee44d':
        raise ValueError('Unexpected achievement icons')
    with tempfile.TemporaryDirectory() as tmp:
        folder = Path(tmp)/'symbols'
        folder.mkdir()
        for i,v in enumerate(sources,7406):
            for kind in ('Normal','Chroma'):
                (folder/f'{kind}{i}.swf').write_bytes(stage(v,kind))
        frames = Path(tmp)/'frames'
        subprocess.run(['java','-Djava.awt.headless=true','-jar',str(jar),'-select','1',
                        '-export','frame',str(frames),str(folder)],check=True)
        install(frames,source,icons)
