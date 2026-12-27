"""Create the standalone Temporis VII starter catalogue from the user's August 2023 ZIP."""
import argparse
import json
from pathlib import Path
from zipfile import ZipFile

REVISION = '9217317bf5f5320d2cb33336f29e9298cb661544'
ROOT = 'bot4dofus-Datafus-' + REVISION + '/data/'
# actor, adoption certificate, inventory object, summon, monster
ADOPTIONS = (
    (6786,27206,26830,22242,6987),
    (6787,27208,26824,22213,6981),
    (6788,27209,26828,22233,6985),
    (6789,27207,26826,22229,6983),
)

def check(condition, message):
    if not condition:
        raise ValueError(message)

def read_json(z, name):
    key = ROOT + name + '.json'
    check(z.namelist().count(key)==1 and z.getinfo(key).file_size < 160_000_000, 'Unexpected table '+key)
    return json.loads(z.read(key))

def read(z, name):
    rows = read_json(z,'B/entities_json/'+name)['data']
    by_id = {r['id']:r for r in rows}
    check(len(by_id)==len(rows),'Duplicate key '+name)
    return by_id

def build(z):
    check(z.comment.decode()==REVISION, 'Use the August 2023 archive at '+REVISION)
    actors,items,types,mobs,spells,levels = (read(z,n) for n in
        ('Npcs','Items','ItemTypes','Monsters','Spells','SpellLevels'))
    fr = read_json(z, 'C/translations_json/i18n_fr')
    text = lambda r: fr[str(r['nameId'])]
    def rank(spell):
        keys = spells[spell]['spellLevels']
        check(len(keys)==1 and levels[keys[0]]['spellId']==spell, f'Unexpected ranks for {spell}')
        return levels[keys[0]]

    forms,creatures,inventory,used = [],[],[],set()
    for npc,deed,token,spell,monster in ADOPTIONS:
        cert,item,mob = items[deed],items[token],mobs[monster]
        name = text(mob)
        check(name == text(item)==text(actors[npc])==text(spells[spell]) and name in text(cert),name)
        check(actors[npc]['look']==mob['look'] and mob['race']==248, 'Appearance mismatch '+name)
        check(cert['typeId']==225 and not cert['possibleEffects'] and item['typeId']==261 and item['usable'],name)
        check([e['value'] for e in item['possibleEffects'] if e['effectId']==2875]==[spell],name)
        cast = rank(spell)
        check((cast['grade'],cast['minPlayerLevel'],cast['apCost'])==(1,1,3),name)
        check([(e['diceNum'],e['diceSide']) for e in cast['effects'] if e['effectId']==181]==[(monster,1)],name)
        lock, = [e['value'] for e in cast['effects'] if e['effectId']==950 and e['targetMask']=='C']
        check(cast['statesCriterion']==f'HS!2767&HS!{lock}&HS!3076',name)
        check([g['grade'] for g in mob['grades']]==[1,2,3,4,5],name)
        opening = levels[mob['grades'][0]['startingSpellId']]
        check(rank(opening['spellId'])==opening and all(g['startingSpellId']==opening['id'] for g in mob['grades']),name)
        states = [e['value'] for e in opening['effects'] if e['effectId']==950 and e['targetMask']=='C']
        check(len(states)==2 and states[1]==3372 and len(mob['spells'])==3,name)
        for attack in mob['spells']:
            check(rank(attack)['statesCriterion'].split('&')[0]=='HS='+str(states[0]),name)
        used.update([spell,opening['spellId'],*mob['spells']])
        mob['summonCost']=0
        creatures.append(mob)
        inventory.extend([cert,item])
        forms.append(dict(item=token,name=name,spell=spell,monster=monster,
            grades=[dict(min=1,rank=1,lock=lock,choices=[dict(grade=1,condition=0,states=states)])]))

    check(len(used)==20, 'Expected 4 summons, 4 opening spells and 12 distinct abilities')
    # The race row was removed before this snapshot. Its id remains on the
    # four monsters. Its label and super-race are inferred from the same ZIP.
    check(fr['959506']=="Monstres d'Osatopia",'Unexpected race label')
    race=dict(id=248, nameId=959506, superRaceId=43, monsters=[m['id'] for m in creatures])
    items[20763]["tooltipExpirationDate"] = None
    data=dict(revision=REVISION, season=7, deck=forms, monsters=creatures, items=inventory + [items[20763]],
              types=[types[225],types[261]], races=[race], superRace=read(z,'MonsterSuperRaces')[43],
              spells=[spells[i] for i in sorted(used)], levels=[rank(i) for i in sorted(used)],
              npcs=[actors[i] for i in (5552,6786,6787,6788,6789)], translations={},
              teams=[], variants=[], alterations=[])
    # Keep translations private to this local overlay. Unity no longer has all
    # of the old text IDs, including the two removed attacks.
    keys = set()
    for table in ('npcs','types','items','monsters','spells','races'):
        for row in data[table]:
            for key in ('nameId','descriptionId'):
                if row.get(key) and str(row[key]) in fr:
                    keys.add(row[key])
                    row[key] += 100000000
            for key in ('dialogMessages','dialogReplies'):
                for pair in row.get(key,[]):
                    if str(pair[1]) in fr:
                        keys.add(pair[1])
                        pair[1] += 100000000
    for lang in ('fr','en','es','de','pt'):
        tx = fr if lang=='fr' else read_json(z,'C/translations_json/i18n_'+lang)
        for k in keys:
            if tx.get(str(k)):
                data['translations'].setdefault(k,{})[lang]=tx[str(k)]
    check(all('fr' in r for r in data['translations'].values()), 'Missing French translation')
    return data

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--breed-looks',type=Path,required=True,help='Jondo datos/breed_looks.json')
    args=parser.parse_args()
    with ZipFile(args.archive) as z:
        data=build(z)
        from osatopia_sizes import adapt
        adapt(data,read(z,'Breeds'),args.breed_looks)
    with args.output.open('x',encoding='utf8') as out:
        json.dump(data,out,allow_nan=False,ensure_ascii=False,separators=(',',':'))
    print('VII:', {k:len(v) for k,v in data.items() if isinstance(v,list)})
