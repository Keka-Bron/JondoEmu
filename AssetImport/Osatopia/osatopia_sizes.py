"""Translate Flash humanoid sizes using the *same* body in both local catalogues."""
import json
import re
from pathlib import Path

# Only a top-level humanoid. A nested mount or pet retains its own scale.
HUMAN = re.compile(r'^\{1\|(\d+)(?:,[\d,]+)?\|[^|{}]*\|(\d+)(?=\||\})')
BASE = re.compile(r'^\{1\|(\d+)\|\|(\d+)\}$')

def ratios(breeds, unity):
    result = {}
    for key, breed in breeds.items():
        for gender in ('male','female'):
            ref = BASE.fullmatch(breed.get(gender+'Look', ''))
            if not ref:
                continue
            skin, before = map(int, ref.groups())
            row = unity.get(str(key),{}).get(gender)
            if not row or row.get('bones')!=1 or row.get('skins')!=[skin]:
                continue
            scales = row.get('scales')
            if not before or not scales or len(scales)!=1 or not 1<=scales[0]<=300:
                raise ValueError(f'Bad reference scale for skin {skin}')
            pair = (before, scales[0])
            if skin in result and result[skin]!=pair:
                raise ValueError(f'Ambiguous body {skin}')
            result[skin] = pair
    return result

def adapt(data, breeds, unity_file):
    if 'bodyScales' in data:
        raise ValueError('Body sizes already converted')
    unity=json.loads(Path(unity_file).read_text('utf-8-sig'))
    factors = ratios(breeds,unity)
    edits=[]
    for category in ('npcs','monsters'):
        for row in data[category]:
            look=row['look']
            m=HUMAN.match(look)
            if not m:
                continue
            skin, old = map(int,m.groups())
            if skin not in factors:
                raise ValueError(f'Unmatched humanoid body {skin} for {row["id"]}')
            src,dst=factors[skin]
            if old<=0:
                raise ValueError('Nonpositive body scale')
            new = max(1,(old*dst + src//2)//src)
            row['look'] = look[:m.start(2)]+str(new)+look[m.end(2):]
            edits.append(dict(category=category,id=row['id'],skin=skin,flash=old,unity=new,
                              referenceFlash=src,referenceUnity=dst))
    data['bodyScales']=edits
    return data
