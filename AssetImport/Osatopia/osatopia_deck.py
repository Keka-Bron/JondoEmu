"""Generate Osatopia II combat decks from the supplied local data tables only."""
import json, argparse, re
from pathlib import Path
from zipfile import ZipFile
from osatopia_catalogue import BASE, pack, read
from osatopia_check import summon_rows

def build(source, include_glyphs=True, *, bestiology=False):
    data = pack(source)
    spells, levels = read(source,'Spells'), read(source,'SpellLevels')
    items, monsters = read(source,'Items'), read(source,'Monsters')
    fr = json.loads(source.read(BASE.replace('/B/entities_json/', '/C/translations_json/') + 'i18n_fr.json'))
    if bestiology:
        from osatopia_bestiology import extend, milestones
        extend(data, items, read(source, 'Recipes', 'resultId'), fr)
        milestones(data, items, monsters, read(source, 'Achievements'),
                   read(source, 'AchievementObjectives'), read(source, 'AchievementRewards'))
    forms = []
    imported = {s['id'] for s in data['spells']}
    participants = {m['id'] for m in data['monsters']}
    add = set()
    links = []
    for item in data['items']:
        for effect in item['possibleEffects']:
            if effect['effectId'] != 2875:
                continue
            spell = effect['value']
            ranks = [levels[s] for s in spells[spell]['spellLevels']]
            first = next(e for e in ranks[0]['effects'] if e['effectId']==181)
            species = first['diceNum']
            mob = monsters[species]
            links.append(dict(item=item['id'], name=fr[str(item['nameId'])], spell=spell, monster=species))
            add.add(spell)
            add.update(mob['spells'])
            if species not in participants:
                data['monsters'].append(mob)
                next(r for r in data['races'] if r['id']==mob['race'])['monsters'].append(species)
                participants.add(species)
            grades=[]
            for rank in ranks:
                choices = [e for e in rank['effects'] if e['effectId']==181]
                blocked = next(e['value'] for e in rank['effects'] if e['effectId']==950)
                candidates=[]
                for action in choices:
                    g = action['diceSide']
                    form = next(f for f in mob['grades'] if f['grade']==g)
                    start = levels[form['startingSpellId']]
                    states = [e['value'] for e in start['effects'] if e['effectId']==950 and e['targetMask'] in ('C','a,A','a,A,C')]
                    conditional = re.search(r'\*([eE])(\d+)',action['targetMask'])
                    condition = 0 if not conditional else int(conditional[2]) * (1 if conditional[1]=='E' else -1)
                    if len(choices)>1 and not condition:
                        raise ValueError(f'Unresolved target mask for spell {spell}')
                    candidates.append(dict(grade=g,condition=condition,states=states))
                grades.append(dict(min=rank['minPlayerLevel'],rank=rank['grade'],lock=blocked,choices=candidates))
            forms.append(dict(item=item['id'], name=fr[str(item['nameId'])], spell=spell, monster=species, grades=grades))
    checked = summon_rows(items,spells,levels,monsters,links)
    expected = (1347, 300, 150) if bestiology else (1005, 224, 112)
    if (len(checked), len(forms), len({p['monster'] for p in forms})) != expected:
        raise ValueError('Unexpected set of regional forms')
    if include_glyphs:
        # A trap or glyph has a separate on-entry spell. Import the ranks it
        # actually casts, without treating them as extra player abilities.
        used = imported | add
        nested = set()
        for spell in used:
            for level in spells[spell]['spellLevels']:
                row = levels[level]
                for effect in row['effects'] + row['criticalEffect']:
                    if effect['effectId'] in (400, 401, 402):
                        target = effect['diceNum']
                        if target not in spells or not spells[target]['spellLevels']:
                            raise ValueError(f'No effect spell for {spell} -> {target}')
                        nested.add(target)
        if not {27671, 27672} <= nested:
            raise ValueError('Missing Harpiege trap effects')
        add.update(nested)
    # Combat consumables have no learn-spell action in the Unity catalogue.
    # Join the supplied item and spell tables by exact name and verify their effects.
    treats = []
    for item in (29338,29339,29340,29341,29109,29337,29377):
        row = items[item]
        title = fr[str(row['nameId'])]
        (spell,) = [s for s in spells.values() if fr.get(str(s['nameId'])) == title]
        (rank,) = [levels[i] for i in spell['spellLevels']]
        (bonus,) = [e['diceNum'] for e in rank['effects'] if e['effectId'] == 2892]
        kroma = any(e['effectId'] == 1160 and e['diceNum'] == 28322 for e in rank['effects'])
        if (row['typeId'] != 291 or row['possibleEffects'][0]['effectId'] != 722 or
                rank['apCost'] != 1 or rank['range'] or rank['minRange'] or
                not any(e['effectId']==120 and e['diceNum']==1 for e in rank['effects']) or
                not 22 <= bonus <= 26 or kroma != (item == 29337)):
            raise ValueError(f'Bad combat consumable {item}')
        if not any(r['id']==item for r in data['items']):
            data['items'].append(row)
        add.add(spell['id'])
        treats.append(dict(item=item,spell=spell['id'],tier=6 if kroma else bonus-21,kroma=kroma))
    data['treats'] = treats
    for spell in sorted(add-imported):
        data['spells'].append(spells[spell])
        data['levels'].extend(levels[i] for i in spells[spell]['spellLevels'])
    for row in data['monsters']:
        if any(f['monster']==row['id'] for f in forms):
            row['summonCost']=0
    data['deck']=forms
    return data

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--initial-run', action='store_true',
                        help='Reproduce the first QA run without secondary glyph spells')
    parser.add_argument('--breed-looks',type=Path,required=True,help='Jondo datos/breed_looks.json')
    parser.add_argument('--bestiology', action='store_true',
                        help='Include adoption recipes and all summon records for isolated staging')
    args=parser.parse_args()
    with ZipFile(args.archive) as source:
        data=build(source, include_glyphs=not args.initial_run, bestiology=args.bestiology)
        from osatopia_sizes import adapt
        adapt(data,read(source,'Breeds'),args.breed_looks)
    with args.output.open('x',encoding='utf8') as out:
        json.dump(data,out,ensure_ascii=False,separators=(',',':'))
    print({k:len(v) for k,v in data.items() if isinstance(v,list)})
