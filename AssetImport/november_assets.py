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


# Where a 3.6 map keeps what can be clicked: references in these lists of its mapData. The zaap is in
# boundingBoxes, and some maps list an element twice.
ELEMENT_LISTS = ('interactiveElements', 'boundingBoxes', 'animatedElements', 'sortableElements',
                 'foregroundElements', 'backgroundElements', 'refractionElements')
INTERACTIVE_ID = '<interactiveId>k__BackingField'


def map_elements(row):
    """A map's interactive elements as datos/interactive_elements.json has them: [{e: id, c: cell, g: gfx}].

    The id is the one the server declares in the jss. Client 3.6 writes it as m_interactionId on the
    elements of mapData; 3.8 has no mapData and no such field: its elements are references of class
    ClientInteractiveMapElement or ClientInteractiveMapAnimatedElement, the id in their interactiveId. An
    animated one carries its cell; a still one stands on the cell of the middleground entry that lists it.
    The cell of an element drawn for a neighbouring map is clamped; element_copies.resolve() adds its real one.
    """
    found, _ = _read_elements(row)
    return sorted(found.values(), key=lambda element: element['e'])


def map_positions(row):
    """{element id: (x, y)}: where each element of map_elements(row) is drawn, when the map says it."""
    return _read_elements(row)[1]


def _read_elements(row):
    from element_copies import drawn_at
    refs = {ref['rid']: ref for ref in row.get('references', {}).get('RefIds', [])}
    found, positions = {}, {}

    def put(element, cell, gfx, data):
        # An element listed twice keeps the entry that has a cell.
        if element in found and not cell:
            return
        found[element] = dict(e=int(element), c=int(cell or 0), g=int(gfx or 0))
        at = drawn_at(data)
        if at is None:
            positions.pop(int(element), None)
        else:
            positions[int(element)] = at

    if 'mapData' in row:
        for name in ELEMENT_LISTS:
            for entry in row['mapData'].get(name) or []:
                data = (refs.get(entry['rid'], {}).get('data') or {}) if set(entry) == {'rid'} else entry
                if data.get('m_interactionId'):
                    put(data['m_interactionId'], data.get('cellId'), data.get('gfxId'), data)
        return found, positions
    owner = {}
    for layer in ('backgroundMapElements', 'middlegroundMapElements', 'foregroundMapElements'):
        for entry in row.get(layer) or []:
            for ref in entry.get('mapElements') or []:
                owner[ref['rid']] = entry.get('cellId')
    for rid, ref in refs.items():
        data = ref.get('data') or {}
        if 'Interactive' in ref['type']['class'] and data.get(INTERACTIVE_ID):
            put(data[INTERACTIVE_ID], data['cellId'] if data.get('cellId') is not None else owner.get(rid), data.get('gfxId'),
                data)
    return found, positions


def read_maps(directory, expected):
    import UnityPy
    import element_copies
    maps, positions = {}, {}
    for path in sorted(directory.glob('mapdata_assets_*.bundle')):
        for name, pointer in UnityPy.load(str(path)).container.items():
            match = re.fullmatch(r'map_(\d+)\.asset', name)
            if not match:
                continue
            key = match[1]
            row = pointer.deref().read_typetree()
            if key in maps or key != str(row['id']):
                raise ValueError(f'Duplicate or mismatched map {name} in {path}')
            found, drawn = _read_elements(row)
            maps[key] = dict(map_geometry(row), elements=sorted(found.values(), key=lambda element: element['e']))
            positions.update(((key, element), at) for element, at in drawn.items())
    if maps.keys() != expected:
        raise ValueError('Map geometry IDs differ from the client metadata catalogue')
    # The elements a map draws for its neighbours get their home cell too, the one the official server sends.
    element_copies.resolve({key: row['elements'] for key, row in maps.items()}, positions)
    return maps


def normalized(value):
    """Stage v1 uses snake-case row keys and `flags` for Unity's `m_flags`."""
    if isinstance(value, list):
        return [normalized(item) for item in value]
    if isinstance(value, dict):
        return {('flags' if k == 'm_flags' else re.sub(r'(?<!^)([A-Z])', r'_\1', k).lower()): normalized(v)
                for k, v in sorted(value.items())}
    return value


def extract(content):
    import UnityPy
    # November's bundles omit the editor version. This is the version recorded
    # in this client's globalgamemanagers, not the August client's version.
    UnityPy.config.FALLBACK_UNITY_VERSION = '6000.3.16f1'
    data = content / 'Data'
    assets = {'schema_version': 1}
    for key, table in [('breeds', 'breeds'), ('heads', 'heads'), ('bodies', 'bodies'),
                       ('map_info', 'mapsinformation'), ('scrolls', 'mapscrollactions')]:
        assets[key] = normalized(read_table(data, table))
    assets['maps'] = read_maps(content / 'Map/Data', assets['map_info'].keys())
    return assets
