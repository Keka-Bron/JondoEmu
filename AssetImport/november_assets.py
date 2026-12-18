"""Read the November client's embedded Unity type trees into Jondo's staging inputs."""
import re


def table_rows(root, pointed=False):
    index = root['objectsById']
    refs = {r['rid']: r['data'] for r in root['references']['RefIds']}
    rows = {str(key): refs[value['rid']] for key, value in
            zip(index['m_keys'], index['m_values'], strict=True)}
    if len(rows) != len(index['m_keys']):
        raise ValueError(f'Duplicate key in {root["m_Name"]}')
    if not pointed:
        return rows
    own = {value['rid'] for value in index['m_values']}
    return rows, {rid: row for rid, row in refs.items() if rid not in own}


def read_table(directory, name, pointed=False):
    """A table as {id: row}; with `pointed`, also {rid: row} of what those rows point at."""
    import UnityPy
    path = directory / f'data_assets_{name}dataroot.asset.bundle'
    if not path.is_file():
        raise ValueError(f'Missing table bundle: {path}')
    root, = (obj for obj in UnityPy.load(str(path)).objects if obj.type.name == 'MonoBehaviour')
    return table_rows(root.read_typetree(), pointed)


def map_geometry(row):
    cells = dict(walk=[], fight=[], opaque=[], red=[], blue=[])
    seen = set()
    for cell in row['cellsData']:
        n = cell['cellNumber']
        if not 0 <= n < 560 or n in seen:
            raise ValueError(f'Map {row["id"]}: invalid or duplicate cell {n}')
        seen.add(n)
        if cell['mov'] and not cell['farmCell']:
            if 2 <= n % 14 <= 11 and 6 <= n // 14 <= 34:
                cells['walk'].append(n)
            if not cell['havenbagCell']:
                cells['fight'].append(n)
        if not cell['los']:
            cells['opaque'].append(n)
        for team in ('red', 'blue'):
            if cell[team]:
                cells[team].append(n)
    cells['neighbors'] = [row[d + 'NeighbourId'] for d in ('right', 'bottom', 'left', 'top')]
    return cells


def read_maps(directory, expected):
    import UnityPy
    maps = {}
    for path in sorted(directory.glob('mapdata_assets_*.bundle')):
        for name, pointer in UnityPy.load(str(path)).container.items():
            match = re.fullmatch(r'map_(\d+)\.asset', name)
            if not match:
                continue
            key = match[1]
            row = pointer.deref().read_typetree()
            if key in maps or key != str(row['id']):
                raise ValueError(f'Duplicate or mismatched map {name} in {path}')
            maps[key] = map_geometry(row)
    if maps.keys() != expected:
        raise ValueError('Map geometry IDs differ from the client metadata catalogue')
    return maps


def normalized(value):
    """Stage v1 uses snake-case row keys and `flags` for Unity's `m_flags`."""
    if isinstance(value, list):
        return [normalized(item) for item in value]
    if isinstance(value, dict):
        return {('flags' if k == 'm_flags' else re.sub(r'(?<!^)([A-Z])', r'_\1', k).lower()): normalized(v)
                for k, v in sorted(value.items())}
    return value


def breed_spell_catalog(breed, variants, spells, levels, lineages):
    """Keep the breed's choices, lineage ranks and recursively referenced spells.

    DiceNum is a spell ID for these cast/remove/counter actions, not for damage,
    states, channels or script IDs. Never interpret arbitrary effect numbers as spells.
    Inputs and results use the normalized staging field names.
    """
    selected = {spell for row in variants.values() if row['breed_id'] == breed for spell in row['spell_ids']}
    for lineage in lineages.values():
        if lineage['breed_id'] != breed:
            continue
        for rank in lineage['lineage_spells']:
            selected.add(levels[str(rank['spell_level_id'])]['spell_id'])
    references = {792, 793, 1017, 1018, 1019, 1160, 2160, 2792, 2793, 2794, 2795, 2960,
                  406, 1406, 4071, 4072, 4073}
    ranks = {}
    for row in levels.values():
        ranks.setdefault(row['spell_id'], []).append(row)
    pending = list(selected)
    while pending:
        spell = pending.pop()
        if str(spell) not in spells or not ranks.get(spell):
            raise ValueError(f'Missing breed spell or ranks: {spell}')
        for rank in ranks[spell]:
            for effect in rank['effects'] + rank['critical_effect']:
                child = effect['dice_num']
                if effect['action_id'] in references and child > 0 and child not in selected:
                    selected.add(child)
                    pending.append(child)
    return ({k: row for k, row in spells.items() if int(k) in selected},
            {k: row for k, row in levels.items() if row['spell_id'] in selected})


def extract(content, breed=None):
    import UnityPy
    # November's bundles omit the editor version. This is the version recorded
    # in this client's globalgamemanagers, not the August client's version.
    UnityPy.config.FALLBACK_UNITY_VERSION = '6000.3.16f1'
    data = content / 'Data'
    assets = {'schema_version': 1}
    for key, table in [('breeds', 'breeds'), ('breed_lineages', 'breedlineages'), ('heads', 'heads'), ('bodies', 'bodies'),
                       ('map_info', 'mapsinformation'), ('scrolls', 'mapscrollactions')]:
        assets[key] = normalized(read_table(data, table))
    if breed is not None:
        variants = {k: v for k, v in read_table(data, 'spellvariants').items() if v['breedId'] == breed}
        assets['spell_variants'] = normalized(variants)
        assets['spells'], assets['spell_levels'] = breed_spell_catalog(
            breed, assets['spell_variants'], normalized(read_table(data, 'spells')),
            normalized(read_table(data, 'spelllevels')), assets['breed_lineages'])
    assets['maps'] = read_maps(content / 'Map/Data', assets['map_info'].keys())
    return assets
