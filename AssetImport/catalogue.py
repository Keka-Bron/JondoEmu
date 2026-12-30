"""The client's own tables -- items, sets, recipes, monsters, spells, quests... -- in the form the server reads.

The shipped world and the catalogues in datos/ are copies of these tables, taken from client 3.6.10.11. A newer
client reads its own: the server has to hand out the items, spells and monsters that client knows, with its
numbers. What is written by hand beside them -- dungeon rooms in walking order, an NPC added on purpose, the
comments of a catalogue -- is kept, and so is a row the client dropped, since saves and content may name it.
"""
import json
import re
from collections import defaultdict

from november_assets import read_table

NO_COORD = -2147483648

# Fields 3.8 calls something else, under the name 3.6 gave them, which is the one the server reads. What 3.8
# has and 3.6 did not keeps its own name.
ELEMENTS = ('earth', 'fire', 'water', 'air', 'neutral')
EFFECT_FIELDS = {'actionId': 'effectId'}
MONSTER_FIELDS = {'xp': 'gradeXp', 'rangeBonus': 'bonusRange', 'paLostDodge': 'paDodge', 'mpLostDodge': 'pmDodge',
                  'tackleBonus': 'tackleBlock',
                  **{f'reduction{element.title()}': f'{element}Resistance' for element in ELEMENTS},
                  **{f'{element}DamageBonus': f'bonus{element.title()}Damage' for element in ELEMENTS}}
RENAMED = dict(items=EFFECT_FIELDS, itemsets=EFFECT_FIELDS, spelllevels=EFFECT_FIELDS, alterations=EFFECT_FIELDS,
               monsters=MONSTER_FIELDS)


def renamed(value, names):
    if isinstance(value, list):
        return [renamed(item, names) for item in value]
    if isinstance(value, dict):
        return {names.get(key, key): renamed(item, names) for key, item in value.items()}
    return value


class Tables:
    """The client's tables, each read once: {id: row}, and what its rows point at by rid."""

    def __init__(self, directory):
        self.directory, self.read = directory, {}

    def __call__(self, name):
        if name not in self.read:
            rows, pointed = read_table(self.directory, name, pointed=True)
            if name in RENAMED:
                rows, pointed = (renamed(part, RENAMED[name]) for part in (rows, pointed))
            self.read[name] = {int(key): row for key, row in rows.items()}, pointed
        return self.read[name][0]

    def pointed(self, name):
        self(name)
        return self.read[name][1]

    def optional(self, name):
        """A table only the newer clients have; none of its rows for the others."""
        return self(name) if (self.directory / f'data_assets_{name}dataroot.asset.bundle').is_file() else {}


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':'), allow_nan=False)


def unity(value):
    """A row as Unity's own dump writes it, which is how the Data columns hold it: {"Array": [...]}, 0 and 1."""
    if isinstance(value, list):
        return {'Array': [unity(item) for item in value]}
    if isinstance(value, dict):
        return {key: unity(item) for key, item in value.items()}
    return int(value) if isinstance(value, bool) else value


def trim(row):
    """Without the defaults: a missing key means zero or empty."""
    return {key: value for key, value in row.items() if value not in (0, -1, '', [], None)}


def put(db, table, rows):
    rows = list(rows)
    if not rows:
        raise ValueError(f'The client has no rows for {table}')
    db.executemany(f'INSERT OR REPLACE INTO {table} VALUES ({",".join("?" * len(rows[0]))})', rows)
    return len(rows)


def items(db, tables):
    count = put(db, 'ItemTemplates', ((key, int(row['nameId']), row['typeId'], json.dumps(unity(row), ensure_ascii=False))
                                      for key, row in tables('items').items()))
    # An item points at its effects by a number of the file it came from. Those of the rows that stay, stay.
    used = {ref['rid'] for data, in db.execute('SELECT Data FROM ItemTemplates')
            for ref in json.loads(data).get('possibleEffects', {}).get('Array', [])}
    db.executemany('DELETE FROM ItemEffects WHERE Rid = ?',
                   [(rid,) for rid, in db.execute('SELECT Rid FROM ItemEffects').fetchall() if rid not in used])
    put(db, 'ItemEffects', ((rid, row['effectId'], row.get('diceNum', 0), row.get('diceSide', 0), row.get('value', 0))
                            for rid, row in tables.pointed('items').items() if 'effectId' in row))
    return count


def monsters(db, tables):
    rows = tables('monsters')
    put(db, 'MonsterTemplates', ((key, int(row['nameId']), row['look'], json.dumps(unity(row), ensure_ascii=False))
                                 for key, row in rows.items()))
    return put(db, 'Monsters', ((key, int(row['nameId']), row['look'], compact(unity(row['grades'])), '[]')
                                for key, row in rows.items()))


def npcs(db, tables):
    return put(db, 'NpcTemplates', ((key, int(row['nameId']), row['look'], json.dumps(unity(row), ensure_ascii=False))
                                    for key, row in tables('npcs').items()))


def spells(db, tables):
    put(db, 'SpellTemplates', ((key, int(row['nameId']), json.dumps(unity(row), ensure_ascii=False))
                               for key, row in tables('spells').items()))
    put(db, 'Spells', ((key, int(row['nameId']), int(row['descriptionId']), row['iconId'], row['typeId'])
                       for key, row in tables('spells').items()))

    # Whether a level's spell goes through the prisons' walls (3.8's ignorePrisonGlyph: the Titans' machinery,
    # the kill of Zuhul's square). Only a client that has the field gets the column: without it the server
    # cannot tell those spells, and leaves the prisons' spell rule alone.
    levels = tables('spelllevels')
    prison = any('ignorePrisonGlyph' in row for row in levels.values())
    columns = {name for _, name, *_ in db.execute('PRAGMA table_info(SpellLevels)')}
    if prison and 'IgnorePrisonGlyph' not in columns:
        db.execute('ALTER TABLE SpellLevels ADD COLUMN IgnorePrisonGlyph INTEGER NOT NULL DEFAULT 0')
        columns.add('IgnorePrisonGlyph')

    def level(key, row):
        flags = row['m_flags']
        return (key, row['spellId'], row['grade'], row['minPlayerLevel'], row['apCost'], row['minRange'], row['range'],
                flags & 1, row['maxCastPerTurn'], row['maxCastPerTarget'], compact(row['effects']), flags,
                *(int(bool(flags & bit)) for bit in (2, 4, 8, 16, 32)), row['criticalHitProbability'],
                row['initialCooldown'], row['globalCooldown'], row['minCastInterval'], row['maxStack'],
                row['spellBreed'], row['statesCriterion'], compact(row['criticalEffect']),
                *((int(bool(row.get('ignorePrisonGlyph'))),) if 'IgnorePrisonGlyph' in columns else ()))

    # A spell's ranks are the client's: one it dropped would still count as a rank to learn.
    db.executemany('DELETE FROM SpellLevels WHERE SpellId = ?', [(key,) for key in tables('spells')])
    put(db, 'SpellLevels', (level(key, row) for key, row in levels.items()))
    pairs = defaultdict(list)
    for _, row in sorted(tables('spellvariants').items()):
        pairs[row['breedId']].extend(spell for spell in row['spellIds'] if spell not in pairs[row['breedId']])
    put(db, 'SpellVariants', ((breed, compact(owned)) for breed, owned in sorted(pairs.items())))
    return len(tables('spells'))


def recipes(db, tables):
    rows = tables('recipes')
    db.execute('DELETE FROM Recipes')
    db.execute('DELETE FROM RecipeIngredients')
    db.execute('DELETE FROM SkillCraftableItems')
    put(db, 'Skills', ((key, int(row['nameId']), row['parentJobId'], row['elementActionId'], row['levelMin'],
                        row['gatheredRessourceItem'], row['cursor'], row['range'], row['useAnimation'],
                        *(int(row[flag]) for flag in ('useRangeInClient', 'clientDisplay', 'availableInHouse',
                                                      'allowMarking', 'isForgemagus')))
                       for key, row in tables('skills').items()))
    put(db, 'SkillCraftableItems', ((key, item, position) for key, row in tables('skills').items()
                                    for position, item in enumerate(row['craftableItemIds'])))
    put(db, 'RecipeIngredients', ((key, position, *pair) for key, row in rows.items()
                                  for position, pair in enumerate(zip(row['ingredientIds'], row['quantities'], strict=True))))
    return put(db, 'Recipes', ((key, int(row['resultNameId']), row['resultTypeId'], row['resultLevel'], row['jobId'],
                                row['skillId']) for key, row in rows.items()))


def subareas(db, tables):
    put(db, 'SubAreaTemplates', ((key, row['areaId'] or None, json.dumps(unity(row), ensure_ascii=False))
                                 for key, row in tables('subareas').items()))
    return put(db, 'Subareas', ((key, compact(unity(row['monsters']))) for key, row in tables('subareas').items()))


def effects(db, tables, text):
    return put(db, 'Effects', ((key, row['characteristic'], row['elementId'], row['category'], row['bonusType'],
                                *(int(row[flag]) for flag in ('boost', 'active', 'useDice', 'useInFight', 'isInPercent',
                                                              'forceMinMax')),
                                row['effectPriority'], int(row['descriptionId']), text.get(int(row['descriptionId'])))
                               for key, row in tables('effects').items()))


def dungeons(db, tables, text):
    """Only the new ones: the rooms of the others are written in the order they are walked, which the client's are not."""
    known = {key for key, in db.execute('SELECT Id FROM Dungeons')}
    new = {key: row for key, row in tables('dungeons').items() if key not in known}
    if new:
        put(db, 'Dungeons', ((key, text.get(int(row['nameId']), ''), row['minLevel'], row['optimalPlayerLevel'],
                              row['difficulty'], row['entranceMapId'], row['exitMapId'], ','.join(map(str, row['bosses'])))
                             for key, row in new.items()))
        put(db, 'DungeonRooms', ((key, position, room) for key, row in new.items()
                                 for position, room in enumerate(row['mapIds'])))
    return len(new)


def world(db, tables, text):
    """The world's tables that come whole from the client."""
    return dict(items=items(db, tables), monsters=monsters(db, tables), npcs=npcs(db, tables), spells=spells(db, tables),
                recipes=recipes(db, tables), subareas=subareas(db, tables), effects=effects(db, tables, text),
                new_dungeons=dungeons(db, tables, text))


# ─── The catalogues of datos/ ──────────────────────────────────────────────

def rolled(row):
    return [row['effectId'], row.get('diceNum', 0), row.get('diceSide', 0), row.get('value', 0)]


def item_sets(tables, old, text):
    pointed, sets = tables.pointed('itemsets'), {}
    for key, row in sorted(tables('itemsets').items()):
        bonuses = {}
        for pieces, tier in enumerate(row['effects'], 1):
            given = [pointed[ref['rid']] for ref in tier['values'] if ref['rid'] in pointed]
            # A set's bonus keeps its number in diceNum; value is zero in all of them.
            pairs = [[e['effectId'], e.get('diceNum') or e.get('value')] for e in given if e.get('diceNum') or e.get('value')]
            if pairs:
                bonuses[str(pieces)] = pairs
        if row['items']:
            sets[str(key)] = dict(items=row['items'], bonuses=bonuses)
    return sets


def item_types(tables, old, text):
    return dict(old, types=[dict(id=key, name=text.get(int(row['nameId'])), superTypeId=row['superTypeId'],
                                 categoryId=row['categoryId'], craftXpRatio=row.get('craftXpRatio', -1),
                                 evolutiveTypeId=row['evolutiveTypeId'],
                                 isInEncyclopedia=bool(row['isInEncyclopedia']))
                            for key, row in sorted(tables('itemtypes').items())])


def weapon_zones(tables, old, text):
    weapon = 2
    return {str(key): row['rawZone'] or 'P' for key, row in sorted(tables('itemtypes').items()) if row['superTypeId'] == weapon}


def alterations(tables, old, text):
    pointed = tables.pointed('alterations')
    return dict(old, categories={str(key): row['parentId'] for key, row in tables('alterationcategories').items()},
                alterations={str(key): dict(category=row['categoryId'], nameId=int(row['nameId']), criterion=row['criterions'],
                                            effects=[rolled(pointed[ref['rid']]) for ref in row['possibleEffects']])
                             for key, row in sorted(tables('alterations').items())})


def random_drops(tables, old, text):
    return dict(old, groups=[dict(id=key, displayChances=bool(row['displayChances']),
                                  items=[dict(itemId=i['itemId'], weight=i['probability'], minQuantity=i['minQuantity'],
                                              maxQuantity=i['maxQuantity']) for i in row['randomDropItems']])
                             for key, row in sorted(tables('randomdropgroups').items())])


def emotes(tables, old, text):
    return dict(old, emotes={str(key): trim(dict(
        name=int(row['nameId']), anim=row['animName'], staticAnim=row['persistantAnimName'], cooldown=row['cooldown'],
        duration=row['duration'], allowOnMount=int(row['allowOnMount']), aura=int(row['aura']),
        persistent=int(row['persistancy']), criterion=row['criterion'], spellLevel=row['spellLevelId']))
        for key, row in sorted(tables('emoticons').items())})


def titles(tables, old, text):
    return dict(old, titles=sorted(tables('titles')), ornaments=sorted(tables('ornaments')))


def npc_messages(tables, old, text):
    return dict(old, mensajes={str(key): str(row['messageId']) for key, row in sorted(tables('npcmessages').items())})


def effect_weights(tables, old, text):
    def number(value):
        return int(value) if value == int(value) else value
    return {str(key): [number(round(float(row['effectPowerRate']), 4)), row['category'], int(row['useDice']),
                       row['oppositeId'], row['bonusType']] for key, row in sorted(tables('effects').items())}


STATE_FLAGS = ('preventsSpellCast', 'preventsFight', 'cantBeMoved', 'cantBePushed', 'cantDealDamage', 'invulnerable',
               'cantSwitchPosition', 'incurable', 'invulnerableMelee', 'invulnerableRange', 'cantTackle', 'cantBeTackled')
NO_PORTALS = 33


def spell_states(tables, old, text):
    states = {}
    for key, row in sorted(tables('spellstates').items()):
        flags = {flag: True for flag in STATE_FLAGS if row[flag] == 1}
        # 3.6 lists the ids, 3.8 a row for each with its description.
        does = row['effectsIds'] if 'effectsIds' in row else [effect['id'] for effect in row['effects']]
        if NO_PORTALS in does:
            flags['cantUsePortals'] = True
        if flags:
            states[str(key)] = dict(name=text.get(int(row['nameId']), ''), **flags)
    return states


def spell_variants(tables, old, text):
    return dict(references=dict(RefIds=[dict(data=dict(id=key, breedId=row['breedId'], spellIds=dict(Array=row['spellIds'])))
                                        for key, row in sorted(tables('spellvariants').items())]))


def achievements(tables, old, text):
    def goods(row):
        counts = row['itemsQuantityReward']
        return [[item, counts[at] if at < len(counts) else 1] for at, item in enumerate(row['itemsReward'])]
    return dict(old, achievements={str(key): trim(dict(
        name=int(row['nameId']), description=int(row['descriptionId']), category=row['categoryId'], level=row['level'],
        points=row['points'], order=row['order'], accountWide=int(bool(row['accountLinked'])),
        objectives=row['objectiveIds'], rewards=row['rewardIds'])) for key, row in tables('achievements').items()},
        objectives={str(key): trim(dict(achievement=row['achievementId'], name=int(row['nameId']), order=row['order'],
                                        criterion=row['criterion'])) for key, row in tables('achievementobjectives').items()},
        rewards={str(key): trim(dict(
            achievement=row['achievementId'], criterion=row['criterions'], experienceRatio=row['experienceRatio'],
            kamasRatio=row['kamasRatio'], kamasScale=int(row['kamasScaleWithPlayerLevel']), guildPoints=row['guildPoints'],
            items=goods(row), spells=row['spellsReward'], emotes=row['emotesReward'], titles=row['titlesReward'],
            ornaments=row['ornamentsReward'])) for key, row in tables('achievementrewards').items()},
        categories={str(key): trim(dict(name=int(row['nameId']), order=row['order'], parent=row['parentId']))
                    for key, row in tables('achievementcategories').items()})


def quests(tables, old, text):
    def objective(row):
        wanted, place = row['parameters'], row['coords']
        values = [wanted[f'parameter{at}'] for at in range(5)]
        while values and values[-1] == 0:
            values.pop()
        here = [place['x'], place['y']]
        return trim(dict(step=row['stepId'], type=row['typeId'], map=row['mapId'], coords=[] if NO_COORD in here else here,
                         dialog=row['dialogId'], dungeonOnly=int(wanted['dungeonOnly']), params=values))
    return dict(old, quests={str(key): trim(dict(
        name=int(row['nameId']), category=row['categoryId'], levelMin=row['levelMin'], levelMax=row['levelMax'],
        repeatType=row['repeatType'], repeatLimit=row['repeatLimit'], followable=int(row['followable']),
        dungeon=int(row['isDungeonQuest']), event=int(row['isEvent']), party=int(row['isPartyQuest']), type=row['type'],
        criterion=row['startCriterion'], givers=[[at['npcId'], at['mapId']] for at in row['startPosition']
                                                 if at['npcId'] or at['mapId']], steps=row['stepIds']))
        for key, row in tables('quests').items()},
        steps={str(key): trim(dict(quest=row['questId'], name=int(row['nameId']), description=int(row['descriptionId']),
                                   dialog=row['dialogId'], level=row['optimalLevel'], duration=row['duration'],
                                   objectives=row['objectiveIds'], rewards=row['rewardsIds']))
               for key, row in tables('queststeps').items()},
        objectives={str(key): objective(row) for key, row in tables('questobjectives').items()},
        rewards={str(key): trim(dict(
            step=row['stepId'], experienceRatio=row['experienceRatio'], kamasRatio=row['kamasRatio'],
            kamasScale=int(row['kamasScaleWithPlayerLevel']), levelMin=row['levelMin'], levelMax=row['levelMax'],
            items=[pair['values'] for pair in row['itemsReward'] if pair['values']], spells=row['spellsReward'],
            emotes=row['emotesReward'], jobs=row['jobsReward'], titles=row['titlesReward']))
            for key, row in tables('queststeprewards').items()},
        objectiveTypes={str(key): int(row['nameId']) for key, row in tables('questobjectivetypes').items()},
        categories={str(key): trim(dict(name=int(row['nameId']), order=row['order']))
                    for key, row in tables('questcategories').items()})


def dungeon_list(tables, old, text):
    def entry(row):
        return dict(name=text.get(int(row['nameId'])), minLevel=row['minLevel'], optimalLevel=row['optimalPlayerLevel'],
                    difficulty=row['difficulty'], entrance=row['entranceMapId'], exit=row['exitMapId'], rooms=row['mapIds'],
                    bosses=row['bosses'], keyring=int(bool(row['availableOnKeyring'])),
                    required=[[one['id'], one['quantity'] or 1] for one in row['requiredObjects'] if one['id']],
                    achievements=row['achievements'], lobby=int(bool(row['availableInLobby'])),
                    autoGroup=int(bool(row['availableInAutomaticGroupSearch'])))
    # What a dungeon says besides is written by hand: the quest that lets its first visitors in.
    return {str(key): {**old.get(str(key), {}), **entry(row)} for key, row in sorted(tables('dungeons').items())}


def spell_halos(tables, old, text):
    """The zones a fighter carries around with him (3.8): their shapes, and the spell each one casts on whoever
    comes in and on whoever goes out."""
    levels, shapes = tables.optional('spelllevels'), defaultdict(list)
    for row in sorted(tables.optional('haloshape').values(), key=lambda row: row['shapeOrder']):
        shapes[row['haloId']].append(row['effectShape'])

    def cast(row, side):
        level = levels.get(row[f'{side}SpellDefaultGrade'])
        return [level['spellId'], level['grade']] if level else []
    return {str(key): trim(dict(enter=cast(row, 'entry'), leave=cast(row, 'exit'), shapes=shapes[key]))
            for key, row in sorted(tables.optional('spellhalo').items())}


def lineage_experience(formula, levels):
    """What each level asks for. The client keeps it as a script: a factor times (level - 1) to a power."""
    factor, power = re.search(r'BASE_FACTOR = ([\d.]+)', formula), re.search(r'\(lvl - 1\) \^ (\d+)', formula)
    return [int(float(factor[1]) * (level - 1) ** int(power[1]) + 0.5) for level in range(1, levels + 1)]


def breed_lineages(tables, old, text):
    """The lineages a Beliade picks from (3.8): the dragon beside them, what each level asks for and gives."""
    levels = tables('spelllevels')

    def spell(row):
        level = levels[row['spellLevelId']]
        return dict(level=row['lineageLevel'], spell=level['spellId'], grade=level['grade'],
                    kept=int(row['keptForHigherLevels']), starting=int(row['isStartingSpell']))
    return {str(key): dict(
        breed=row['breedId'], name=text.get(int(row['nameId']), ''), maxLevel=row['maxLevel'],
        look=row['subEntityLook'], colors=row['indexedColors'],
        experience=lineage_experience(tables('luaformulas')[row['xpFormulaId']]['formula'], row['maxLevel']),
        spells=[spell(one) for one in row['lineageSpells']])
        for key, row in sorted(tables.optional('breedlineages').items())}


def client_version(tables):
    """The version of the client the tables come from (StreamingAssets/version), None if it cannot be told."""
    directory = getattr(tables, 'directory', None)
    path = directory and directory.parents[1] / 'version'
    if not path or not path.is_file():
        return None
    return dict(line.split('=', 1) for line in path.read_text().splitlines() if '=' in line).get('Version')


def waypoints(tables, old, text):
    """The zaaps of the client's table, with their map and subarea; a zaap the client dropped stays."""
    rows = {row['id']: row for row in old}
    rows.update({key: dict(id=key, mapId=row['mapId'], subAreaId=row['subAreaId'], activated=int(row['activated']))
                 for key, row in tables('waypoints').items()})
    return [rows[key] for key in sorted(rows)]


def challenge_parts(criterion):
    """A challenge's criterion cut into its two-letter codes, their operator and their arguments."""
    return [dict(codigo=code, op=op, args=[one for one in rest.split(',') if one != ''])
            for code, op, rest in re.findall(r'([A-Za-z]{2})([<>=!~#])([^&|()]*)', criterion or '')]


def challenges(tables, old, text):
    """The fight challenges, as tools/extraer_retos.py wrote them out of client 3.6.10.10: the client's row with its
    texts, its target monster's name and the dungeon that monster is the boss of, and conveniences read off the
    activation criterion. The bonus a challenge pays is not in the client: the percentages seen on the wire
    (porcentajes_vistos, with the message they were read from) are the old file's and stay with their row.
    Its texts had plain spaces where the client's have no-break ones (they came from the 3.6.10.10 world.db):
    these do too, so that a text the client did not change reads the same."""
    def said(key):
        found = text.get(int(key))
        return found.replace('\xa0', ' ') if found is not None else None
    monsters = {key: text.get(int(row['nameId'])) for key, row in tables('monsters').items()}
    bosses = {}
    for key, row in sorted(tables('dungeons').items()):
        for boss in row['bosses']:
            bosses.setdefault(boss, (key, text.get(int(row['nameId']))))
    rows = dict(old['retos'])
    for key, row in sorted(tables('challenges').items()):
        criterion = row['activationCriterion'] or ''
        parts = challenge_parts(criterion)
        monster = row['targetMonsterId'] or 0
        dungeon = bosses.get(monster)
        seen = {name: value for name, value in rows.get(str(key), {}).items() if name in ('porcentajes_vistos', 'prueba')}
        rows[str(key)] = {
            'nombre': said(row['nameId']), 'descripcion': said(row['descriptionId']),
            'nombre_id': row['nameId'], 'descripcion_id': row['descriptionId'], 'categoria': row['categoryId'],
            'icono': row['iconId'], 'monstruo': monster, 'monstruo_nombre': monsters.get(monster) if monster else None,
            'mazmorra': dungeon[0] if dungeon else None, 'mazmorra_nombre': dungeon[1] if dungeon else None,
            'incompatibles': row['incompatibleChallenges'], 'activacion': criterion, 'activacion_partes': parts,
            'cumplimiento': row['completionCriterion'] or '', 'solo_mazmorra': 'Gm=d' in criterion,
            'monstruos_requeridos': sorted({int(part['args'][1]) for part in parts if part['codigo'] == 'GM'
                                            and len(part['args']) > 1 and part['args'][1].lstrip('-').isdigit()}),
            'nivel_umbral': max([int(part['args'][0]) for part in parts if part['codigo'] == 'GL'
                                 and part['args'] and part['args'][0].lstrip('-').isdigit()], default=None),
            'luchadores': [part['op'] + ','.join(part['args']) for part in parts if part['codigo'] == 'GN'],
            **seen}
    return dict(old, retos=dict(sorted(rows.items(), key=lambda item: int(item[0]))))


def travel(tables, old, text):
    """What the travel items need: the map and cell of each map reference, and the choices some of them propose
    with each option's reward (tools/extract_travel.py's file)."""
    references = dict(old['mapReferences'], **{str(key): dict(map=row['mapId'], cell=row['cellId'])
                                               for key, row in tables('mapreferences').items()})
    choices = dict(old['choices'], **{str(key): dict(
        nameId=row['choiceNameId'], duration=row['duration'],
        options=[dict(id=option['id'], descriptionId=option['descriptionId'], gfxId=option['gfxId'],
                      rewardType=option['rewardType'], rewardValue=str(option['rewardValue'])) for option in row['options']])
        for key, row in tables('choices').items()})
    return dict(old, version=client_version(tables) or old['version'],
                mapReferences=dict(sorted(references.items(), key=lambda item: int(item[0]))),
                choices=dict(sorted(choices.items(), key=lambda item: int(item[0]))))


CATALOGUES = {
    'item_sets.json': item_sets, 'item_types_3.6.10.11.json': item_types, 'weapon_zones.json': weapon_zones,
    'alterations_3.6.10.11.json': alterations, 'random_drop_groups_3.6.10.11.json': random_drops,
    'emotes_3.6.10.10.json': emotes, 'titles_ornaments.json': titles, 'npc_dialogos_3.6.10.10.json': npc_messages,
    'effect_weights.json': effect_weights, 'spell_states.json': spell_states, 'spell_variants.json': spell_variants,
    'achievements_3.6.10.10.json': achievements, 'quests_3.6.10.10.json': quests, 'dungeons.json': dungeon_list,
    'spell_halos.json': spell_halos, 'breed_lineages.json': breed_lineages,
    'waypoints.json': waypoints, 'retos_3.6.10.10.json': challenges, 'travel_3.6.10.11.json': travel,
}
# Written in the layout of the file they replace, so that what the client did not change reads the same.
KEEP_LAYOUT = {'waypoints.json', 'retos_3.6.10.10.json', 'travel_3.6.10.11.json'}


def laid_out(value, like):
    """value as JSON laid out as `like`, the text of the file it replaces: indented as it (or on one line), and
    ending as it does."""
    lines = like.split('\n', 2)
    indented = like[:1] in ('{', '[') and len(lines) > 2 and lines[0] == like[:1]
    indent = len(lines[1]) - len(lines[1].lstrip(' ')) if indented else 0
    text = (json.dumps(value, ensure_ascii=False, indent=indent, allow_nan=False) if indent
            else json.dumps(value, ensure_ascii=False, separators=(',', ':'), allow_nan=False))
    return text + ('\n' if like.endswith('\n') else '')


def catalogues(data, tables, text):
    """The files of datos/ flattened from the client. They keep their names: the server asks for them by those."""
    for name, build in CATALOGUES.items():
        path = data / name
        like = path.read_text(encoding='utf-8-sig')
        value = build(tables, json.loads(like), text)
        path.write_text(laid_out(value, like) if name in KEEP_LAYOUT else compact(value) + '\n', encoding='utf-8')
    return len(CATALOGUES)


# ─── The catalogues of datos/ made from the maps ──────────────────────────

# Interactives.ZaapGfx: the zaap drawings the server recognises a zaap by.
ZAAP_GFX = (301199, 74685)
NEW_FILE = '{\n x\n'  # the layout of a file the shipped datos/ does not have: indented by one, like the others


def interactive_elements(old, maps):
    """Each map's interactive elements as this client draws them. A map it does not have keeps the ones it had."""
    elements = dict(old)
    for key, geometry in maps.items():
        if geometry['elements']:
            elements[key] = geometry['elements']
        else:
            elements.pop(key, None)
    return elements


def zaap_overrides(old, stops, elements):
    """zaap_overrides.json: the element of a zaap the server does not recognise by its drawing. Besides the ones
    written by hand, a zaap of the client's table whose map has one interactive element only: that one."""
    overrides, notes = dict(old), list(old.get('_comentario', []))
    for stop in stops:
        key = str(stop['mapId'])
        here = elements.get(key, [])
        if key in overrides or len(here) != 1 or here[0]['g'] in ZAAP_GFX:
            continue
        element = here[0]
        overrides[key] = element['e']
        notes.append(f'{key} -> {element["e"]}: zaap {stop["id"]} of the client\'s waypoints table; the only interactive '
                     f'element of its map (gfx {element["g"]}, cell {element["c"]}), a drawing that is not a zaap\'s. '
                     'Written by AssetImport/catalogue.py.')
    if len(notes) > len(old.get('_comentario', [])):
        overrides['_comentario'] = notes
    return overrides


def boards(old, dungeons, known, maps, info):
    """mazmorras_colocacion.json, with the boards of the rooms of the dungeons it was made without.

    tools/extract_dungeon_placements.py matched each 3.6.10.11 room with an arena by name, placement or scenery;
    its rows stay. A dungeon the shipped catalogue does not have (`known`: its ids) puts each room's board four
    ids past the room, in the room's subarea, flagging the red and blue cells the fight starts on (client 3.8's
    La Source: 245628928 is fought on 245628932, 246153216 on 246153220); that rule takes those rooms, and a room
    whose map four past is no such board stays out, for the server's own rule (MapManager.ResolveArenaMapId)."""
    rows = {row['sala']: row for row in old['mapas']}
    rooms = {room for row in dungeons.values() for room in row['mapIds']}
    added = 0
    for key, row in sorted(dungeons.items()):
        if str(key) in known:
            continue
        for room in row['mapIds']:
            board = maps.get(str(room + 4))
            if room in rows or room + 4 in rooms or not board or not (board['red'] and board['blue']) \
                    or info.get(str(room + 4), {}).get('sub_area_id') != info.get(str(room), {}).get('sub_area_id'):
                continue
            rows[room] = dict(sala=room, id=room + 4, como='twin4', rojas=board['red'], azules=board['blue'])
            added += 1
    if not added:
        return old
    return dict(old, _comment=old['_comment'] + [
        f'twin4 ({added} rooms, by AssetImport/catalogue.py): a room of a dungeon new in client 3.8, fought on the map',
        'four ids past it, in its subarea, which flags the red and blue cells.'], mapas=[rows[room] for room in sorted(rows)])


def from_maps(data, tables, assets, streaming, known):
    """The files of datos/ made from the client's maps and its world graph: interactive elements, the zaaps
    recognised by their only element, the boards of new dungeons, and the teleport catalogue of the graph
    (only for a client that ships it). `known`: the ids of the dungeons of the shipped datos/dungeons.json."""
    import world_graph

    def rewrite(name, build):
        path = data / name
        like = path.read_text(encoding='utf-8-sig') if path.is_file() else NEW_FILE
        value = build(json.loads(like) if path.is_file() else None)
        path.write_text(laid_out(value, like), encoding='utf-8')
        return value

    maps = assets['maps']
    elements = rewrite('interactive_elements.json', lambda old: interactive_elements(old, maps))
    stops = json.loads((data / 'waypoints.json').read_text(encoding='utf-8-sig'))
    rewrite('zaap_overrides.json', lambda old: zaap_overrides(old, stops, elements))
    rewrite('mazmorras_colocacion.json', lambda old: boards(old, tables('dungeons'), known, maps, assets['map_info']))
    counts = dict(map_elements=sum(len(row) for row in elements.values()))
    edges = world_graph.read(streaming)
    if edges is not None:
        dungeons = {str(key): row['mapIds'] for key, row in tables('dungeons').items()}
        rooms = {room for row in dungeons.values() for room in row}
        empty = {key: [room for one in world_graph.crossed(edges, [row]) for room in one[:2]] for key, row in dungeons.items()}
        rewrite('dungeons.json', lambda old: {key: {**row, **({'empty': empty[key]} if empty.get(key) else {})}
                                              for key, row in old.items()})
        graph = world_graph.teleports(edges, elements, {key: row['walk'] for key, row in maps.items()},
                                      {int(key) for key in maps}, rooms, client_version(tables), dungeons.values())
        rewrite('interactive_teleports_worldgraph_client.json', lambda old: graph)
        counts['world_graph_routes'] = graph['enabledRoutes']
    return counts
