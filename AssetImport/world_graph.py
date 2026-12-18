"""The passages of the client's own world graph, as the teleport catalogue the server imports.

The client ships the graph its pathfinding walks (Core.PathFinding.WorldPathfinding.PathFindingData) as an
Addressables asset: Assets/Content/World/world-graph.asset in aa/StandaloneWindows64/worldassets_assets_all.bundle,
with its type tree, in 3.6.10.11 as in 3.8. Each edge goes from a map to a map (its m_to is the destination: a
scroll's own m_transitionMapId is the raw neighbour, often a map that does not exist) and lists the transitions
that make it: 1 and 2 the borders, 8 a cell stepped on, 32 an element used, with the element's id, its cell, the
client's skill and the client's own criterion, which the catalogue keeps as it is written.

The rows are those of tools/extraer_world_graph.py, which read the same graph out of a Dofus 2.73 dump, under the
same rules. The graph has no arrival cell: it is approximated by the cell of the element that leads back, or the
free walkable cell nearest the star that leads back, and the server snaps it to a walkable one on landing; every
row says so (arrivalCellIsApproximate, confidence). A passage with no way back has no arrival at all: it is counted
(withoutReturnPath) and left out. An element with several destinations (a lift, a dungeon's instanced rooms, a
terrace per quest) is not one teleport: its rows come switched off as "ambiguous", for the importer to store
without choosing one; the ways it opens are written in content/interactives/ways.json.
"""
from collections import defaultdict

BUNDLE = 'aa/StandaloneWindows64/worldassets_assets_all.bundle'
ASSET = 'Assets/Content/World/world-graph.asset'
CELL, INTERACTIVE = 8, 32
# The suns and stars stepped on to pass: 3507, 3518 and 3519 measured with type -1 in the official jss, 3520-3522
# the same family. A cell passage with anything else on that cell (furniture, a workshop) is left alone.
SUNS = {3507, 3518, 3519, 3520, 3521, 3522}
USE_SKILL = 114  # TeleportManager.UseSkill: what every catalogue route is declared with
GENERIC_TYPE, STEPPED_TYPE = 0, -1


def read(streaming):
    """The graph's edges as (from map, to map, transitions); None for a client that does not ship it."""
    path = streaming / BUNDLE
    if not path.is_file():
        return None
    import UnityPy
    tree = UnityPy.load(str(path)).container[ASSET].deref().read_typetree()
    return [(edge['m_from']['m_mapId'], edge['m_to']['m_mapId'],
             [dict(type=t['m_type'], skill=t['m_skillId'], criterion=t['m_criterion'] or '', cell=t['m_cellId'],
                   element=t['m_id']) for t in edge['m_transitions']])
            for targets in tree['m_edges']['m_values'] for edge in targets['m_values']]


def neighbours(cell):
    """The four cells touching this one diagonally: the other half of a two-cell sun is one of them."""
    if (cell // 14) % 2 == 0:
        return {cell - 15, cell - 14, cell + 13, cell + 14}
    return {cell - 14, cell - 13, cell + 14, cell + 15}


def distance(a, b):
    """Steps between two cells of a map fourteen cells wide."""
    (ra, ca), (rb, cb) = divmod(a, 14), divmod(b, 14)
    xa, ya = ca + (ra + 1) // 2, ca - ra // 2
    xb, yb = cb + (rb + 1) // 2, cb - rb // 2
    return abs(xa - xb) + abs(ya - yb)


def teleports(edges, elements, walkable, maps, rooms, version):
    """The catalogue (schema 1, as TeleportManager imports it) of the graph's interactive and sun passages.

    elements: {map: [{e, c, g}]}, the client's own (datos/interactive_elements.json); walkable: {map: [cells]};
    maps: the ids of the client's maps; rooms: the dungeon rooms, where a new passage is not taken from the
    graph (the end of a fight moves between rooms)."""
    placed = {(int(key), element['e']): element for key, row in elements.items() for element in row}
    by_map = defaultdict(list)
    for (key, _), element in placed.items():
        by_map[key].append(element)
    # How each map is left for each other one: the cells of the elements that do it, or -1 - the cell of the
    # star that does it, behind them.
    back, steps = defaultdict(list), defaultdict(set)
    for source, target, transitions in edges:
        back[(source, target)] += [t['cell'] for t in transitions if t['type'] == INTERACTIVE]
    for source, target, transitions in edges:
        back[(source, target)] += [-1 - t['cell'] for t in transitions if t['type'] == CELL and t['cell'] >= 0]
        steps[source] |= {t['cell'] for t in transitions if t['type'] == CELL and t['cell'] >= 0}

    def halves(key, element):
        """The same picture touching the element with no passage of its own: the other half of its sun."""
        return [other for other in by_map[key] if other['g'] == element['g']
                and other['c'] in neighbours(element['c']) and other['c'] not in steps[key]]

    stepped = defaultdict(set)  # map -> the cells that send elsewhere
    for key, cells in steps.items():
        stepped[key] |= cells
        for element in by_map[key]:
            if element['c'] in cells:
                stepped[key] |= {other['c'] for other in halves(key, element)}

    def arrival(target, cells):
        if cells[0] >= 0:
            return cells[0]
        star = -1 - cells[0]
        free = [cell for cell in walkable.get(str(target), []) if cell not in stepped[target]]
        return min(free, key=lambda cell: (distance(cell, star), cell)) if free else star

    source_version = f'WorldGraph-{version}'

    def route(source, element, target, cell, kind, criterion, confidence, enabled=True, **extra):
        return dict(sourceMapId=source, elementId=element['e'], sourceCellId=element['c'], gfxId=element['g'],
                    interactiveType=kind, typeSource=source_version, skillId=USE_SKILL, destinationMapId=target,
                    destinationCellId=cell, sourceVersion=source_version, confidence=confidence, enabled=enabled,
                    criterion=criterion, **extra)

    # Each used element's destinations, in the graph's order, each with its criteria and the client's skill.
    ways = defaultdict(dict)
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] == INTERACTIVE and t['element'] > 0:
                way = ways[(source, t['element'])].setdefault(target, dict(criteria=[], skill=t['skill'], cell=t['cell']))
                if t['criterion'] not in way['criteria']:
                    way['criteria'].append(t['criterion'])

    count = defaultdict(int)
    routes, seen = [], set()
    for (source, element_id), destinations in ways.items():
        element = placed.get((source, element_id))
        if source not in maps or element is None:
            continue
        seen.add((source, element_id))
        for target, way in destinations.items():
            if target not in maps:
                continue
            # Several transitions to one map: any of them lets one through.
            criteria = way['criteria']
            criterion = '' if '' in criteria else criteria[0] if len(criteria) == 1 else '|'.join(f'({c})' for c in criteria)
            extra = dict(graphSkillId=way['skill'])
            if way['cell'] != element['c']:
                extra['graphCellId'] = way['cell']
            cells = back.get((target, source))
            if len(destinations) > 1:
                count['ambiguous'] += 1
                routes.append(route(source, element, target, arrival(target, cells) if cells else -1, GENERIC_TYPE,
                                    criterion, 'ambiguous', enabled=False, **extra))
            elif not cells:
                count['withoutReturnPath'] += 1
            elif cells[0] < 0 and (criterion or source in rooms):
                count['star way back, with a criterion or in a dungeon'] += 1
            else:
                routes.append(route(source, element, target, arrival(target, cells), GENERIC_TYPE, criterion,
                                    'reverse-element-approx', **extra))
                count['enabledRoutes'] += 1

    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] != CELL or t['cell'] < 0:
                continue
            here = sorted((element for element in by_map[source] if element['c'] == t['cell'] and element['g'] in SUNS),
                          key=lambda element: element['e'])
            if source not in maps or target not in maps or not here:
                continue
            cells = back.get((target, source))
            if not cells:
                count['withoutReturnPath'] += 1
            elif source in rooms or t['criterion']:
                count['cell passage with a criterion or in a dungeon'] += 1
            else:
                for element in [here[0]] + halves(source, here[0]):
                    if (source, element['e']) not in seen:
                        seen.add((source, element['e']))
                        routes.append(route(source, element, target, arrival(target, cells), STEPPED_TYPE, '',
                                            'cell-transition-approx'))
                        count['enabledRoutes'] += 1

    routes.sort(key=lambda row: (row['sourceMapId'], row['elementId'], row['destinationMapId']))
    return {
        'schemaVersion': 1,
        'generatedFor': f'Dofus-{version}',
        'source': f'client {version} {BUNDLE}: {ASSET}',
        '_comment': [
            'Made by AssetImport/world_graph.py from the client\'s own world graph. destinationCellId is approximate:',
            'reverse-element-approx, the cell of the element (or the free cell nearest the star) leading back;',
            'cell-transition-approx, a sun stepped on, the same. ambiguous: one element, several destinations;',
            'switched off, -1 where no way back gives an arrival. criterion is the client\'s, as it writes it.',
            'graphSkillId is the client\'s skill; graphCellId the graph\'s cell where it is not the element\'s.'],
        'graphEdges': len(edges),
        'graphTransitions': sum(len(transitions) for _, _, transitions in edges),
        'interactiveTransitions': sum(1 for _, _, transitions in edges for t in transitions if t['type'] == INTERACTIVE),
        **{key: count[key] for key in ('withoutReturnPath', 'ambiguous', 'enabledRoutes')},
        'arrivalCellIsApproximate': True,
        'routes': routes,
    }
