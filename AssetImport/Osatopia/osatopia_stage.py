"""Stage a separate world database for a local Osatopia compatibility run."""
import json
from pathlib import Path
import sqlite3
import argparse

def array(x):
    return {'Array':x}

def encode(x):
    return json.dumps(x,separators=(',',':'),ensure_ascii=False)

def effect(row):
    zone = row['rawZone']
    if not zone or zone[0] not in '*+ACDFGLQRTUVXalPOW#-/' or not all(v.isdecimal() and 0<=int(v)<=255 for v in zone[1:].split(',')):
        raise ValueError(f'Unsupported spell area {zone}')
    args = [int(x) for x in zone[1:].split(',')]
    return dict(row, m_flags=sum(1 << i for i,k in enumerate(
        ['visibleInTooltip','visibleInBuffUi','visibleInFightLog','visibleOnTerrain']) if row[k]),
        zoneDescr=dict(shape=ord(zone[0]),param1=args[0],param2=args[1] if len(args)>1 else 0,
                       damageDecreaseStepPercent=args[2] if len(args)>2 else 0,
                       maxDamageDecreaseApplyCount=args[3] if len(args)>3 else 0,
                       cellIds=[],includeCarried=1,isStopAtTarget=0,forcedDirection=0,onlyAffectIfInSightLine=0))

def server_effects(row, key):
    # The Flash tooltip may duplicate a real effect, e.g. 27076 shows its
    # HP cost to the client and applies a separate invisible cost in combat.
    return encode([effect(e) for e in row[key] if not e.get('forClientOnly', False)])

def insert_spells(conn,data):
    for s in data['spells']:
        conn.execute('insert into Spells values(?,?,?,?,?)', (s['id'],s['nameId'],s['descriptionId'],s['iconId'],s['typeId']))
        conn.execute('insert into SpellTemplates values(?,?,?)',(s['id'],s['nameId'],encode(dict(s,spellLevels=array(s['spellLevels'])))))
    for r in data['levels']:
        conn.execute('''insert into SpellLevels
            (Id,SpellId,Grade,MinPlayerLevel,APCost,MinRange,MaxRange,CastInLine,MaxCastPerTurn,
             MaxCastPerTarget,EffectsJson,CastInDiagonal,CastTestLos,NeedFreeCell,NeedTakenCell,HideEffects,
             CriticalHitProbability,InitialCooldown,GlobalCooldown,MinCastInterval,MaxStack,SpellBreed,
             StatesCriterion,CriticalEffectsJson) values(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)''',
            (r['id'],r['spellId'],r['grade'],r['minPlayerLevel'],r['apCost'],r['minRange'],r['range'],
             r['castInLine'],r['maxCastPerTurn'],r['maxCastPerTarget'],server_effects(r,'effects'),r['castInDiagonal'],
             r['castTestLos'],r['needFreeCell'],r['needTakenCell'],r['hideEffects'],r['criticalHitProbability'],
             r['initialCooldown'],r['globalCooldown'],r['minCastInterval'],r['maxStack'],r['spellBreed'],
             r['statesCriterion'],server_effects(r,'criticalEffect')))

def insert_items(conn, rows):
    for row in rows:
        clean={k:array(v) if isinstance(v,list) else v for k,v in row.items()}
        clean['criterions']=row['criteria']
        clean['criterionsTarget']=row['criteriaTarget']
        effects=[]
        for effect in row['possibleEffects']:
            rid=conn.execute('select coalesce(max(Rid),0)+1 from ItemEffects').fetchone()[0]
            conn.execute('insert into ItemEffects(Rid,EffectId,DiceNum,DiceSide,Value) values(?,?,?,?,?)',
                         (rid,effect['effectId'],effect['diceNum'],effect['diceSide'],effect['value']))
            effects.append({'rid':rid})
        clean['possibleEffects']=array(effects)
        conn.execute('insert into ItemTemplates(Id,NameId,Type,Data) values(?,?,?,?)',
                     (row['id'],row['nameId'],row['typeId'],encode(clean)))

def stage(conn, data):
    if data.get("deck"):
        conn.execute("CREATE TABLE OsatopiaTeam(CharacterId INTEGER NOT NULL, Slot INTEGER NOT NULL CHECK(Slot BETWEEN 0 AND 5), Item INTEGER NOT NULL, PRIMARY KEY(CharacterId,Slot), UNIQUE(CharacterId,Item))")
    insert_spells(conn,data)
    for name in ['npcs','monsters']:
        for row in data[name]:
            clean = {k:array(v) if isinstance(v,list) else v for k,v in row.items()}
            if name == 'npcs':
                for key in ['dialogMessages','dialogReplies']:
                    clean[key] = array([{'values':array(pair)} for pair in row[key]])
                clean['dialogData']=array([])
                clean['defaultSkinId']=-1
                table='NpcTemplates'
            else:
                table='MonsterTemplates'
                flags = ['useSummonSlot','useBombSlot','isBoss','isMiniBoss','isQuestMonster','fastAnimsFun',
                         'canPlay','canTackle','canBePushed','canSwitchPos','canSwitchPosOnTarget',
                         'canBeCarried','canUsePortal','allIdolsDisabled','useRaceValues']
                clean['m_flags']=sum(1 << i for i,key in enumerate(flags) if row.get(key))
                # Flash lists each species once for every mutually exclusive
                # HS/HA combination. They must never become ordinary loot rolls.
                if any(m['opponent'] == row['id'] for m in data.get('milestones', [])):
                    drop, = row['drops']
                    clean['drops'] = array([dict(drop, hasCriterions=1, criterions=drop['criteria'],
                                                 disableDropModificator=1)])
                if row['id']==7557 or str(row['id']) in data.get('regions', {}):
                    clean['drops']=array([])
                conn.execute('insert into Monsters(Id,NameId,Look,Grades,Spells) values(?,?,?,?,?)',
                    (row['id'],row['nameId'],row['look'],encode(clean['grades']),encode(clean['spells'])))
            conn.execute('insert into '+table+'(Id,NameId,Look,Data) values(?,?,?,?)',
                         (row['id'],row['nameId'],row['look'],encode(clean)))
    insert_items(conn, data['items'])
    if 'bestiology' in data:
        stage_bestiology(conn, data)
        return
    if data.get('season')==7:
        return
    r=data['recipe']
    conn.execute('insert into Recipes(ResultId,ResultNameId,ResultTypeId,ResultLevel,JobId,SkillId) values(?,?,?,?,?,?)',
                 (r['resultId'],r['resultNameId'],r['resultTypeId'],r['resultLevel'],r['jobId'],r['skillId']))
    for pos,(ingredient,n) in enumerate(zip(r['ingredientIds'],r['quantities'],strict=True)):
        conn.execute('insert into RecipeIngredients values(?,?,?,?)',(r['resultId'],pos,ingredient,n))
    conn.execute('insert into SkillCraftableItems(SkillId,ItemId,Position) select ?,?,coalesce(max(Position)+1,0) from SkillCraftableItems where SkillId=?',
                 (r['skillId'],r['resultId'],r['skillId']))
    # Keep Jondo's moved.json mapping to 241441793. The legacy Temple does not render in Unity.

def stage_bestiology(conn, data):
    season = data.get('season', 8)
    expected = {7:59, 8:95}[season]
    book = data['bestiology']
    if len(book) != expected or len({row['result'] for row in book}) != expected:
        raise ValueError('Incomplete Bestiologist book')
    def item(i):
        return conn.execute('select NameId, Type from ItemTemplates where Id=?', (i,)).fetchone()
    insert_items(conn, [x for x in data['legacyIngredients'] if not item(x['id'])])
    for row in book:
        result, skill = row['result'], row['skill']
        if skill not in (402, 403) or not conn.execute(
                'select 1 from Skills where Id=? and ParentJobId=78', (skill,)).fetchone():
            raise ValueError('Missing Bestiologist skill')
        name, kind = item(result)
        if skill == 403 and (kind != 226 or item(row['target'])[1] != (261 if season == 7 else 293)):
            raise ValueError('Invalid adoption certificate')
        conn.execute('insert into Recipes(ResultId,ResultNameId,ResultTypeId,ResultLevel,JobId,SkillId) values(?,?,?,?,78,?)',
                     (result, name, kind, row['level'], skill))
        for pos, part in enumerate(row['ingredients']):
            if not item(part['item']) or part['count'] <= 0:
                raise ValueError(f'Invalid ingredient for {result}')
            conn.execute('insert into RecipeIngredients values(?,?,?,?)',
                         (result, pos, part['item'], part['count']))
        # Unity retained the original craftable IDs, even when the recipes disappeared.
        if not conn.execute('select 1 from SkillCraftableItems where SkillId=? and ItemId=?',
                            (skill, result)).fetchone():
            conn.execute('insert into SkillCraftableItems(SkillId,ItemId,Position) select ?,?,coalesce(max(Position)+1,0) from SkillCraftableItems where SkillId=?',
                         (skill, result, skill))

def seed_incarnam(conn):
    """Reproduce the local capture test, with no assumption about official spawn rates."""
    if not conn.execute('select 1 from Monsters where Id=7557').fetchone():
        raise ValueError('Missing wild template')
    count = 0
    for location in (153878787,153354240,153880835):
        groups = conn.execute('select MobId,MembersJson from MapMobs where MapId=?',(location,)).fetchall()
        for key,raw in groups:
            if len(json.loads(raw)) != 1:
                continue
            conn.execute('update MapMobs set MembersJson=? where MobId=? and MapId=?',
                         (encode([dict(id=7557,grade=0,level=1)]),key,location))
            count += 1
    if not count:
        raise ValueError('No single-monster groups in the test area')
    print('Incarnam test groups',count)

def create(source, catalog, target, test_incarnam=False):
    data=json.loads(catalog.read_text(encoding='utf8'))
    if data.get('season')==7:
        if data.get('revision') != '9217317bf5f5320d2cb33336f29e9298cb661544' or test_incarnam:
            raise ValueError('VII requires its own archive and no VIII encounters')
    elif data.get('revision') != '086f8d6372a84511006e31d569b79f15efa2b7de':
        raise ValueError('Unexpected catalogue revision')
    with target.open('xb'):
        pass
    conn=sqlite3.connect(target)
    try:
        db=sqlite3.connect(source.resolve().as_uri()+'?mode=ro',uri=True)
        try:
            db.backup(conn)
        finally:
            db.close()
        with conn:
            stage(conn,data)
            conn.execute('CREATE TABLE OsatopiaProfile (Season INTEGER PRIMARY KEY, Revision TEXT NOT NULL)')
            conn.execute('INSERT INTO OsatopiaProfile VALUES (?,?)', (data.get('season',8),data['revision']))
            if test_incarnam:
                seed_incarnam(conn)
            if conn.execute('pragma quick_check').fetchone()!=('ok',):
                raise ValueError('World integrity check failed')
    except BaseException:
        conn.close()
        target.unlink()
        raise
    finally:
        conn.close()

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    for arg in ('source','catalog','target'):
        parser.add_argument(arg,type=Path)
    parser.add_argument('--test-incarnam',action='store_true',
                        help='Seed isolated capture encounters on the new database only')
    create(**vars(parser.parse_args()))
