"""Audit missing Osatopia dependencies without writing inside the client or a game database."""
from pathlib import Path
import argparse
import csv
import json
import re
from zipfile import ZipFile
from osatopia_catalogue import BASE, REVISION, read

def summon_rows(items, spells, levels, monsters, links):
    """Expand every rank and target predicate. Do not select the first summon blindly."""
    rows = []
    for link in links:
        item, spell_id = items[link['item']], link['spell']
        spell = spells[spell_id]
        blocked = [int(x) for x in re.findall(r'pt!(\d+)', item['criteria'])]
        if spell_id not in blocked or len(blocked) != 2:
            raise ValueError(f'Unexpected duplicate rule on item {item["id"]}')
        ranks = [levels[i] for i in spell['spellLevels']]
        if [r['minPlayerLevel'] for r in ranks] != [1, 60, 150]:
            raise ValueError(f'Unexpected level thresholds on spell {spell_id}')
        for rank in ranks:
            effects = rank['effects']
            summons = [e for e in effects if e['effectId'] == 181]
            controls = [e['diceNum'] for e in effects if e['effectId'] == 1160]
            counters = [e['diceNum'] for e in effects if e['effectId'] == 792]
            if not summons or len(controls) != 1 or controls[0] not in {28495,28496,28497,28498,28499,28500,28501,28502,28503,28504,28505,28507,28510,28511,28513,28514} or counters != [26338]:
                raise ValueError(f'Unexpected summon effects on {rank["id"]}')
            if len(summons) == 2:
                masks = {e['targetMask'] for e in summons}
                if len(masks) != 2 or len({x.lower() for x in masks}) != 1:
                    raise ValueError(f'Unpaired targets on {rank["id"]}')
            for effect in summons:
                monster_id, grade = effect['diceNum'], effect['diceSide']
                if monster_id != link['monster']:
                    raise ValueError(f'Inconsistent species on {rank["id"]}')
                mob = monsters[monster_id]
                info = next(g for g in mob['grades'] if g['grade'] == grade)
                if info['level'] != rank['minPlayerLevel']:
                    raise ValueError(f'Unexpected monster level on {rank["id"]}')
                initial = levels[info['startingSpellId']]['spellId']
                for ability in (initial, *mob['spells'], *controls, *counters):
                    if any(i not in levels for i in spells[ability]['spellLevels']):
                        raise ValueError(f'Incomplete spell {ability}')
                rows.append([item['id'], link['name'], item['criteria'], spell_id, rank['id'],
                             rank['minPlayerLevel'], rank['apCost'], rank['statesCriterion'],
                             monster_id, grade, effect['targetMask'], initial, controls[0], counters[0]])
    return rows

def inspect_catalogue(archive, catalogue, client, out):
    current = json.loads(catalogue.read_text('utf8'))
    if current.get("revision") != REVISION:
        raise ValueError("Unexpected revision")
    folder = client/'Dofus_Data/StreamingAssets/Content/Characters/Bones'
    bones = {int(m[1]) for f in folder.glob("*.bundle")
             if (m := re.match(r"bones_assets_bone_(\d+)", f.name))}
    if not bones:
        raise ValueError("No character bundles found in client")
    with ZipFile(archive) as source:
        fr = json.loads(source.read(BASE.replace('/B/entities_json/', '/C/translations_json/') + 'i18n_fr.json'))
        levels = read(source,'SpellLevels')
        spells = read(source,'Spells')
        monsters = read(source,'Monsters')
        items = read(source,'Items')
        npcs = read(source,'Npcs')
    def target(spell):
        actions = levels[spells[spell]['spellLevels'][0]]['effects']
        return next(e['diceNum'] for e in actions if e['effectId']==181)
    def name(row):
        return fr[str(row["nameId"])]
    missing = []
    for group in ('npcs','monsters'):
        for entry in current[group]:
            m = re.match(r"\{(\d+)",entry['look'])
            if m and int(m[1]) not in bones:
                original = (npcs if group=='npcs' else monsters)[entry['id']]
                missing.append([group,entry['id'],name(original),int(m[1])])
    paper = []
    for npc,item,spell in [(6786,27206,22242),(6787,27208,22213),(6788,27209,22233),(6789,27207,22229)]:
        mon = target(spell)
        if name(npcs[npc]) not in name(items[item]) or name(npcs[npc]) != name(spells[spell]):
            raise ValueError("Adoption references do not agree")
        paper.append(dict(name=name(npcs[npc]),npc=npc,deed=item,
            effects=len(items[item]['possibleEffects']),spell=spell,monster=mon,inArchive=mon in monsters))
    imported = {s['id'] for s in current['spells']}
    linked = []
    for item in current['items']:
        for action in item['possibleEffects']:
            if action['effectId'] != 2875:continue
            spell = action['value']
            linked.append(dict(item=item['id'],name=name(item),spell=spell,
                               spellImported=spell in imported,monster=target(spell)))
    ranks = summon_rows(items, spells, levels, monsters, linked)
    print("VIII summon rank records", len({r[4] for r in ranks}), "target cases", len(ranks))
    out.mkdir(exist_ok=True,parents=True)
    with (out/'modeles-absents.csv').open('w',encoding='utf-8-sig',newline='') as f:
        writer=csv.writer(f,delimiter=';')
        writer.writerow(['Catalogue','ID','Nom','Modèle sans bundle dédié'])
        writer.writerows(missing)
    with (out/'rangs-invocations.csv').open('w',encoding='utf-8-sig',newline='') as f:
        writer=csv.writer(f,delimiter=';')
        writer.writerow(['Objet', 'Nom', 'Critère de collection', 'Sort', 'ID du rang', 'Niveau minimal',
                         'PA', 'États du lanceur', 'Monstre', 'Grade archive', 'Masque cible',
                         'Sort initial', 'Contrôle', 'Compteur'])
        writer.writerows(ranks)
    report = dict(revision=REVISION,missingBoneBundles=sorted(set(x[-1] for x in missing)),
                  VII=paper,VIII=linked)
    (out/'dependances-osatopia.json').write_text(json.dumps(report,indent=2,ensure_ascii=False),encoding='utf8')
    print("Missing dedicated models",len(report['missingBoneBundles']),"VII monsters absent from the VIII archive",
          sum(not x['inArchive'] for x in paper),"VIII item spells outside QA",
          sum(not x['spellImported'] for x in linked))
if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for key in ("archive","catalogue","client","out"):
        parser.add_argument(key,type=Path)
    inspect_catalogue(**vars(parser.parse_args()))
