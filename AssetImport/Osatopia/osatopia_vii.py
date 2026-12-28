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

def collection(z, data, items, mobs, spells, levels, types, fr):
    """VII, August snapshot. Read the actual weights, HS states and HA columns."""
    import math
    import re
    used = set()
    seen = {x['item'] for x in data['deck']}
    by_item = {}
    def rank(s, n=1):
        row = levels[spells[s]['spellLevels'][n-1]]
        check((row['spellId'], row['grade']) == (s,n), f'Bad spell link {s}/{n}')
        return row
    def add(m):
        m['summonCost'] = 0
        data['monsters'].append(m)
        data['races'][0]['monsters'].append(m['id'])
        used.update(m['spells'])
        used.add(levels[m['grades'][0]['startingSpellId']]['spellId'])
    def name(i):
        return fr[str(items[i]['nameId'])]
    for i, item in sorted(items.items()):
        if item['typeId'] != 261 or i == 27382:  # nameless template, no summon
            continue
        s, = [e['value'] for e in item['possibleEffects'] if e['effectId']==2875]
        cast = rank(s)
        # Four evolved starters also have a reversible Brutal appearance.
        # The default player form is the one without the positive trainer state.
        mob, = [mobs[e['diceNum']] for e in cast['effects']
                if e['effectId']==181 and '*E' not in e['targetMask']]
        check(mob['race']==248 and name(i)==fr[str(mob['nameId'])], f'Invalid summon {i}')
        lock, = [e['value'] for e in cast['effects'] if e['effectId']==950]
        # 22367 tests 3071 but actually applies 3073 in the archive.
        check((s,lock)==(22367,3073) or f'HS!{lock}' in cast['statesCriterion'], f'Missing lock {s}')
        opening = levels[mob['grades'][0]['startingSpellId']]
        states = [e['value'] for e in opening['effects'] if e['effectId']==950 and e['targetMask']=='C']
        check(3372 in states and states[0]>0, f'Invalid states {i}')
        by_item[i] = mob
        if i not in seen:
            used.add(s)
            add(mob)
            data['items'].append(item)
            data['deck'].append(dict(item=i,name=name(i),spell=s,monster=mob['id'],
                grades=[dict(min=1,rank=1,lock=lock,choices=[dict(grade=1,condition=0,states=states)])]))
    check(len(by_item)==len(data['deck'])==151, 'Expected 151 species')
    for token, state, variant, enable, restore in (
            (26831,3399,7148,27058,27161), (26827,3400,7149,27162,27163),
            (26825,3401,7150,27164,27165), (26829,3402,7151,27166,27167)):
        form = next(f for f in data['deck'] if f['item']==token)
        skin = mobs[variant]
        check(any(e['effectId']==181 and e['diceNum']==variant and f'*E{state}' in e['targetMask']
                  for e in rank(form['spell'])['effects']), 'Invalid Brutal variant')
        check(skin['spells']==by_item[token]['spells'] and fr[str(skin['nameId'])]==name(token),
              'Cosmetic must preserve abilities and name')
        add(skin)
        for src, dst in ((enable,restore),(restore,enable)):
            check(any(e['effectId']==193 and e['diceNum']==dst for e in items[src]['possibleEffects']),
                  'Invalid reverse item')
            data['items'].append(items[src])
    regions, wild, areas = {}, set(), set()
    for mid, mob in sorted(mobs.items()):
        if mob['race']!=248 or not mob['subareas']:
            continue
        check(not areas.intersection(mob['subareas']), 'Duplicate habitat')
        areas.update(mob['subareas'])
        add(mob)
        outcomes = []
        for e in levels[mob['grades'][0]['startingSpellId']]['effects']:
            reveal = rank(e['diceNum'],e['diceSide'])
            state, = [x['value'] for x in reveal['effects'] if x['effectId']==950]
            rates = {}
            ids = set()
            for drop in mob['drops']:
                terms = drop['criteria'].split('&')
                if f'HS={state}' not in terms:
                    continue
                ids.add(drop['objectId'])
                bonus = tuple(t for t in terms if t.startswith('HA='))
                tier = [(),('HA=22',),('HA=23',),('HA=24',),('HA=25',),('HA=26',),('HA=61',)].index(bonus)
                check(tier not in rates, 'Duplicate capture row')
                rates[tier] = int(drop['percentDropForGrade1'])
            item, = ids
            wild.add(item)
            skills = [s for s in mob['spells'] if f'HS={state}' in rank(s)['statesCriterion'].split('&')]
            # The wild Cyborgne is unguarded. Only Cyclopoing has two guarded spells.
            if item==26976 and 23507 in mob['spells']:
                skills.append(23507)
            check(len(skills)==3 and len(rates)==7, f'Invalid encounter {mid}/{item}')
            outcomes.append(dict(item=item,weight=round(e['random']*1000),states=[state],
                look=by_item[item]['look'],spells=skills,capture=[rates[k] for k in range(7)]))
        check(abs(sum(o['weight'] for o in outcomes)-100000)<=10, 'Invalid weight sum')
        regions[str(mid)]=[dict(weight=100,outcomes=outcomes)]
    check((len(regions),len(areas),len(wild))==(21,180,115), 'Unexpected habitats')
    data['regions']=regions
    names={name(k):k for k in by_item}
    book, targets, dependencies = [], set(), set()
    for r in read_json(z,'B/entities_json/Recipes')['data']:
        if r['jobId']!=78:
            continue
        i = r['resultId']
        parts = [dict(item=k,count=n) for k,n in zip(r['ingredientIds'],r['quantities'],strict=True)]
        check(parts and all(p['count']>0 for p in parts), 'Empty recipe')
        dependencies.update(r['ingredientIds'])
        row = dict(result=i,level=r['resultLevel'],skill=r['skillId'],ingredients=parts)
        if r['skillId']==403:
            source, = set(r['ingredientIds']) & wild
            target = names[re.sub("^Certificat d'adoption (de |d')", "", name(i))]
            check(target not in wild and target not in targets, 'Ambiguous adoption')
            targets.add(target)
            row.update(target=target,source=source)
        book.append(row)
        data['items'].append(items[i])
    check((len(book),len(targets))==(59,30), 'Invalid book')
    data['bestiology']=book
    data['legacyIngredients']=[items[i] for i in sorted(dependencies-{x['id'] for x in data['items']})]
    data['types'].extend(types[i] for i in (226,262))
    rewards=read(z,'AchievementRewards')
    steps=[]
    for badge in (2906,2914,2928,2942,2956):
        achievement=read(z,'Achievements')[badge]
        score=int(fr[str(achievement['nameId'])].split()[0])
        item,=[obj for k in achievement['rewardIds'] for obj in rewards[k]['itemsReward'] if obj in by_item]
        steps.append(dict(badge=badge,score=score,item=item))
    data['tempotons']=steps
    check(set(by_item)-wild-targets-{s['item'] for s in steps}=={26988}, 'Unaccounted species')
    data['collectionReward']=26988
    for s in sorted(used-{row['id'] for row in data['spells']}):
        data['spells'].append(spells[s])
        data['levels'].extend(levels[k] for k in spells[s]['spellLevels'])
    for row in data['items']+data['legacyIngredients']:
        date=row.get('tooltipExpirationDate')
        if isinstance(date,float) and math.isnan(date):
            row['tooltipExpirationDate']=None

def build(z, full=False):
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
    if full:
        collection(z,data,items,mobs,spells,levels,types,fr)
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
            if fr.get(str(k)) and tx.get(str(k)):
                data['translations'].setdefault(k,{})[lang]=tx[str(k)]
    check(all('fr' in r for r in data['translations'].values()), 'Missing French translation')
    return data

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--breed-looks',type=Path,required=True,help='Jondo datos/breed_looks.json')
    parser.add_argument('--collection',action='store_true',help='Include all 151 forms, encounters, milestones and recipes')
    args=parser.parse_args()
    with ZipFile(args.archive) as z:
        data=build(z,full=args.collection)
        from osatopia_sizes import adapt
        adapt(data,read(z,'Breeds'),args.breed_looks)
    with args.output.open('x',encoding='utf8') as out:
        json.dump(data,out,allow_nan=False,ensure_ascii=False,separators=(',',':'))
    print('VII:', {k:len(v) for k,v in data.items() if isinstance(v,list)})
