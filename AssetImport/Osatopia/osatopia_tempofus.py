"""Add Tempofus to a private, staged VIII catalogue from Datafus 086f8d63.
Use before osatopia_stage.py on a fresh world. No downloads.
"""
import json, sys, zipfile
from pathlib import Path

IDS = [*range(25821,25845),27328]

def extend(data, archive):
    if data['revision']!='086f8d6372a84511006e31d569b79f15efa2b7de' or any(i['id'] in IDS for i in data['items']):
        raise ValueError('Expected an VIII catalogue without Tempofus')
    with zipfile.ZipFile(archive) as z:
        def read(name):
            return json.loads(z.read(next(n for n in z.namelist() if n.endswith('/'+name))))
        table = read('Items.part00.json')
        rows = [i for i in (list(table.values())[-1] if isinstance(table,dict) else table) if i['id'] in IDS]
        if sorted(i['id'] for i in rows)!=IDS or any(i['typeId']!=226 or not i['usable'] or
                not i['exchangeable'] or i['possibleEffects'] for i in rows):
            raise ValueError('Invalid Tempofus data')
        for lang in ('fr','en','es','de','pt'):
            texts = read('i18n_'+lang+'.json')
            texts = texts.get('texts',texts)
            for i in rows:
                for key in ('nameId','descriptionId'):
                    ref = str(i[key])
                    data['translations'].setdefault(ref,{})[lang] = texts[ref]
        data['items'].extend(rows)
        data['tempofus'] = IDS
        return rows

if __name__=='__main__':
    source, archive, output = map(Path,sys.argv[1:])
    data = json.loads(source.read_bytes())
    extend(data,archive)
    with output.open('x',encoding='utf8') as f:
        json.dump(data,f,ensure_ascii=False,separators=(',',':'))
