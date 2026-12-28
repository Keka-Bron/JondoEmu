"""Extract only the six VII clips from local 2.64.7.22 D2P archives."""
import argparse
import hashlib
from pathlib import Path
import struct
import zlib

PACKS = {
    "96516790cf7bd462045e8c04c05780a865e124af": {6915, 6916, 6932, 6933, 6934},
    "01759478327646a3c609a5f15280c70bba1fea1a": {6935},
}


def extract(path, expected, models):
    data = path.read_bytes()
    if hashlib.sha1(data).hexdigest() != expected or data[:2] != b"\x02\x01":
        raise ValueError(f"Unexpected D2P package {path.name}")
    base, size, pos, count, end, _ = struct.unpack_from(">6I", data, len(data)-24)
    clips = {}
    for _ in range(count):
        length, = struct.unpack_from(">H", data, pos)
        pos += 2
        name = data[pos:pos+length].decode()
        pos += length
        offset, length = struct.unpack_from(">II", data, pos)
        pos += 8
        if name not in {f"{i}.swl" for i in models}:
            continue
        model = int(name[:-4])
        swl = data[base+offset:base+offset+length]
        if offset+length > size or swl[:1] != b"L" or model in clips:
            raise ValueError(name)
        labels, = struct.unpack_from(">I", swl, 6)
        start = 10
        for _ in range(labels):
            start += 2 + struct.unpack_from(">H", swl, start)[0]
        swf = swl[start:]
        if swf[:3] != b"CWS" or len(zlib.decompress(swf[8:]))+8 != struct.unpack_from("<I", swf, 4)[0]:
            raise ValueError(name)
        clips[model] = swf
    if pos != end or clips.keys() != models:
        raise ValueError("Missing or invalid VII clips")
    return clips


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("packages", type=Path, help="Directory with the two files named by SHA-1")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    clips = {}
    for key, models in PACKS.items():
        clips.update(extract(args.packages / key, key, models))
    folder = args.output / "flash"
    folder.mkdir(parents=True, exist_ok=True)
    for model, content in clips.items():
        target = folder / f"{model}.swf"
        if target.exists() and target.read_bytes() == content:
            continue
        with target.open("xb") as stream:
            stream.write(content)
    print("Validated VII models", sorted(clips))
