"""Build the opt-in Osatopia catalogue from a supplied 2.69.3.9 data archive.

Only read JSON tables. No extraction of scripts and no edits to the client or world.
"""
import argparse
import json
from pathlib import Path
from zipfile import ZipFile

REVISION = '086f8d6372a84511006e31d569b79f15efa2b7de'
BASE = 'Datafus-' + REVISION + '/data/B/entities_json/'
QUESTS = {2456, 2462, *range(2490, 2498)}
# Speakers and choices mentioned by the text-only objectives.
SPEAKERS = {5552, 6770, *range(6786,6790), 7197, 7198, 7199, 7200, *range(7210, 7221),
            7233, 7234, 7235, 7236, 7243, 7244, *range(7257, 7261),
            7280, 7281, 7282, 7176, *range(7286,7297), *range(7182,7186)}


def read(z, name, key='id'):
    parts = sorted(n for n in z.namelist() if n.startswith(BASE + name + '.part') and n.endswith('.json'))
    if not parts or sum(z.getinfo(n).file_size for n in parts) > 160_000_000:
        raise ValueError(f'Unexpected table {name}')
    data = json.loads(b''.join(z.read(n) for n in parts))['data']
    indexed = {row[key]:row for row in data}
    if len(indexed) != len(data):
        raise ValueError(f'Duplicate {key} in {name}')
    return indexed


def encounter_data(z, bosses):
    """Resolve the scripted summon list, not the trainer's empty regular spell list."""
    mobs = read(z, 'Monsters')
    spells = read(z, 'Spells')
    levels = read(z, 'SpellLevels')
    def rank(spell, grade):
        return levels[spells[spell]['spellLevels'][grade-1]]
    teams = []
    roster = set()
    for trainer in sorted(bosses | {7706, 7707, 7708, 7709, 7710, 7712, 7713}):
        g = mobs[trainer]['grades'][0]
        start = levels[g['startingSpellId']]
        actions = rank(start['spellId'], 2)['effects']
        summons = [{'monster':e['diceNum'], 'grade':e['diceSide'] - 1}
                   for e in actions if e['effectId'] == 181]
        if not summons or any(not 0 <= s['grade'] < len(mobs[s['monster']]['grades']) for s in summons):
            raise ValueError(f'Cannot resolve trainer {trainer}')
        roster.update(s['monster'] for s in summons)
        teams.append(dict(trainer=trainer, life=g['lifePoints'], summons=summons))
    # The first transformation roll selects Kroma. The second selects a species.
    # Resolve each state against its own drop rows, keeping the food modifiers separate.
    wild = mobs[7557]
    item_spells = {r['id']:e['value'] for r in read(z, 'Items').values()
                   if r['typeId']==293 for e in r['possibleEffects'] if e['effectId']==2875}
    def resolve(wild):
        root = levels[wild['grades'][0]['startingSpellId']]
        variants = []
        for first in root['effects']:
            outcomes = []
            for second in rank(first['diceNum'], first['diceSide'])['effects']:
                effects = rank(second['diceNum'], second['diceSide'])['effects']
                states = [e['value'] for e in effects if e['effectId'] == 950]
                drops = [d for d in wild['drops'] if d['criteria'].startswith(
                    f"HS={states[0]}&HS{'=' if 4958 in states else '!'}4958&")]
                ids = {d['objectId'] for d in drops}
                if len(ids) != 1 or len(drops) != 7:
                    raise ValueError(f'Ambiguous drops for {states!r}')
                item = ids.pop()
                # The item teaches the summon spell. Its action 181 names the monster,
                # including for Kromas, which reuse the species' three spells.
                species = next(e['diceNum'] for e in rank(item_spells[item],1)['effects'] if e['effectId']==181)
                outcomes.append(dict(weight=int(second['random']), item=item, states=states,
                                     species=species, look=mobs[species]['look'], spells=mobs[species]['spells'],
                                     capture=sorted(int(d['percentDropForGrade1']) for d in drops)))
            if sum(o['weight'] for o in outcomes) not in range(90, 101):
                raise ValueError('Transformation weights are incomplete')
            variants.append(dict(weight=int(first['random']), outcomes=outcomes))
        return variants
    variants = resolve(wild)
    # Retain the archive's relative weights. Regional pools sum to 91..100,
    # including both normal and Kroma rolls. Never invent a home for 7652.
    regions = {i: resolve(mob) for i, mob in sorted(mobs.items())
               if i != 7557 and mob['race'] == 286 and mob['subareas']
               and any(d['objectId'] in item_spells for d in mob['drops'])}
    habitats = [a for i in [7557, *regions] for a in mobs[i]['subareas']]
    if len(regions) != 104 or len(set(habitats)) != len(habitats):
        raise ValueError('Ambiguous regional habitats')
    pools = [variants, *regions.values()]
    all_forms = [o for pool in pools for v in pool for o in v['outcomes']]
    items = {o['item'] for v in variants for o in v['outcomes']}
    if len(items) != 14:
        raise ValueError('Expected seven Incarnam species and their Kromas')
    items.update(o['item'] for o in all_forms)
    participants = roster | {t['trainer'] for t in teams} | {7701, 7711, 7557, 7727}
    participants.update(regions)
    participants.update(o['species'] for o in all_forms)
    for team in teams:
        for member in team['summons']:
            grade = mobs[member['monster']]['grades'][member['grade']]
            member['states'] = [e['value'] for e in levels[grade['startingSpellId']]['effects']
                                if e['effectId']==950 and e['value'] != 3372]
    # 7701 uses the ordinary spells 238 and 239, also present in Unity.
    abilities = {s for m in participants for s in mobs[m]['spells']} - {238,239}
    skill_ranks = [levels[s] for a in sorted(abilities) for s in spells[a]['spellLevels']]
    races = read(z, 'MonsterRaces')
    return items, dict(teams=teams, variants=variants, regions=regions, superRace=read(z, 'MonsterSuperRaces')[43],
                       races=[dict(races[k], monsters=sorted(participants.intersection(races[k]['monsters'])))
                              for k in sorted({mobs[m]['race'] for m in participants})],
                       monsters=[mobs[m] for m in sorted(participants)],
                       spells=[spells[s] for s in sorted(abilities)], levels=skill_ranks)


def pack(z):
    if z.comment and z.comment.decode() != REVISION:
        raise ValueError('Wrong archive revision')
    q = read(z, 'Quests')
    steps = read(z, 'QuestSteps')
    objectives = read(z, 'QuestObjectives')
    ids = {i for i in q if q[i]['categoryId'] == 47}
    if ids != QUESTS:
        raise ValueError('Unexpected Temporis quest set')
    npc, monsters, items = set(), set(), set()
    for quest in ids:
        for step in q[quest]['stepIds']:
            for key in steps[step]['objectiveIds']:
                obj = objectives[key]
                if obj['stepId'] != step:
                    raise ValueError(f'Wrong step for {key}')
                kind, param = obj['typeId'], obj['parameters']
                if kind in (1, 2, 3, 9):
                    npc.add(param['parameter0'])
                if kind in (2, 3):
                    items.add(param['parameter1'])
                if kind == 6:
                    monsters.add(param['parameter0'])
    if len(monsters) != 12 or len(npc) != 23 or not {27068,29338} <= items:
        raise ValueError('Incomplete quest dependency set')
    def select(name, keys):
        table = read(z, name)
        if name == "Items" and 20763 in keys:
            # The archive uses NaN for the absent expiry date. Unity expects valid JSON.
            table[20763]["tooltipExpirationDate"] = None
        return [table[k] for k in sorted(keys)]
    # Guard 5960 and the ordinary ingredients are already present in Unity.
    wild_items, fights = encounter_data(z, monsters)
    # Unity has reassigned or deleted many message keys. Give only the
    # archived NPC rows private keys so other dialogues retain their meanings.
    actors = select('Npcs', (npc - {5960}) | SPEAKERS)
    texts = {}
    for row in actors:
        if row['id'] in (7287,7294,7295,7296):
            texts[row['nameId']] = {}
            row['nameId'] += 100000000
        for pair in row['dialogMessages'] + row['dialogReplies']:
            if row['id']==7296 or pair[1]>=1045566 or pair[0] in (53323,53363,53264,71571):
                texts[pair[1]] = {}
                pair[1] += 100000000
    for lang in ('fr','en','es','de','pt'):
        source = BASE.replace('/B/entities_json/', '/C/translations_json/') + 'i18n_' + lang + '.json'
        table = json.loads(z.read(source))
        for key in texts:
            if table.get(str(key)):
                texts[key][lang] = table[str(key)]
    if not texts or not all('fr' in loc for loc in texts.values()):
        raise ValueError('Missing dialogue translations')
    return dict(revision=REVISION, npcs=actors, translations=texts,
                **fights,
                items=select('Items', {20763,27068,29338,28700,28702,28704,28706,29205,*range(27206,27210)} | wild_items),
                types=select('ItemTypes',{225,291,293}), recipe=read(z, 'Recipes','resultId')[29338],
                alterations=select('Alterations',{29,30,31,*range(400,406)}),
                temple=read(z,'MapPositions')[153092354])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    with ZipFile(args.archive) as source:
        data = pack(source)
    args.output.write_text(json.dumps(data, allow_nan=False,ensure_ascii=False, separators=(',',':')),encoding='utf8')
    print({k:len(v) for k,v in data.items() if isinstance(v,list)})
