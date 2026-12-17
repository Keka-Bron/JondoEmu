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

    def level(key, row):
        flags = row['m_flags']
        return (key, row['spellId'], row['grade'], row['minPlayerLevel'], row['apCost'], row['minRange'], row['range'],
                flags & 1, row['maxCastPerTurn'], row['maxCastPerTarget'], compact(row['effects']), flags,
                *(int(bool(flags & bit)) for bit in (2, 4, 8, 16, 32)), row['criticalHitProbability'],
                row['initialCooldown'], row['globalCooldown'], row['minCastInterval'], row['maxStack'],
                row['spellBreed'], row['statesCriterion'], compact(row['criticalEffect']))

    # A spell's ranks are the client's: one it dropped would still count as a rank to learn.
    db.executemany('DELETE FROM SpellLevels WHERE SpellId = ?', [(key,) for key in tables('spells')])
    put(db, 'SpellLevels', (level(key, row) for key, row in tables('spelllevels').items()))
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
                                 categoryId=row['categoryId'], evolutiveTypeId=row['evolutiveTypeId'],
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


CATALOGUES = {
    'item_sets.json': item_sets, 'item_types_3.6.10.11.json': item_types, 'weapon_zones.json': weapon_zones,
    'alterations_3.6.10.11.json': alterations, 'random_drop_groups_3.6.10.11.json': random_drops,
    'emotes_3.6.10.10.json': emotes, 'titles_ornaments.json': titles, 'npc_dialogos_3.6.10.10.json': npc_messages,
    'effect_weights.json': effect_weights, 'spell_states.json': spell_states, 'spell_variants.json': spell_variants,
    'achievements_3.6.10.10.json': achievements, 'quests_3.6.10.10.json': quests, 'dungeons.json': dungeon_list,
    'spell_halos.json': spell_halos, 'breed_lineages.json': breed_lineages,
}


def catalogues(data, tables, text):
    """The files of datos/ flattened from the client. They keep their names: the server asks for them by those."""
    for name, build in CATALOGUES.items():
        path = data / name
        old = json.loads(path.read_text(encoding='utf-8-sig'))
        path.write_text(compact(build(tables, old, text)) + '\n', encoding='utf-8')
    return len(CATALOGUES)
