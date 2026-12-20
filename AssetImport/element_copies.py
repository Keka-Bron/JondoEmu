"""Interactive elements a map draws for the map next to it, and the cell each really stands on.

A client map also lists the interactive elements of its neighbours that hang over its border: the top of a
tree that grows on the map below, a fishing spot just past the left edge. They keep the neighbour's element id,
and their drawn position lies outside this map's grid by a whole map (1204 pixels across, 860 down), but their
cellId is clamped onto this map: the column to 0 or 13, then the index to 0..559. So 4,862 of the 46,309
elements of client 3.6.10.11 stand on cell 559 (a copy of an element of a map below), 581 on cell 0 (of a map
above) and more on the first or last cell of a row (of a map beside).

The official server sends such a copy, on either map, with the cell of the element on its own map: of the 1,068
elements whose stated cell differs from the client's in the packet captures, 1,067 are copies answered with
their home cell. This module finds the copies and adds that cell and where their home map lies, so the server
can measure the reach from this map's grid. The clamped cell stays in c: it is the client's, and what the
server's passages and placements of that map were built on.

The rest of the 1,068 are elements drawn away from their cell on purpose (zaap arches, high doors); their
cellId is right and is kept.

    py AssetImport/element_copies.py <client Map/Data folder> <interactive_elements.json> [unity version]

mends the copies of that file (made from that client) in place; read_maps, which feeds catalogue.from_maps,
calls resolve() as well.
"""
import json
import math
import sys

# Where cell 0 is drawn in a map's own coordinates (Unity, y up), and a cell's size: cells 86 pixels wide,
# rows 21.5 pixels apart, an odd row shifted half a cell to the right.
ORIGIN_X, ORIGIN_Y = -580.5, 483.75
CELL_WIDTH, ROW_HEIGHT = 86, 21.5
WIDTH, HEIGHT = 14, 40


def drawn_at(data):
    """Where an element is drawn on its map: a 3.6 element's transform, a 3.8 element's position."""
    transform = data.get('transform')
    if transform and 'm31' in transform:
        return float(transform['m31']), float(transform['m32'])
    position = data.get('position')
    if position and 'x' in position:
        return float(position['x']), float(position['y'])
    return None


def placement(x, y):
    """(cell, maps across, maps down, clamped): the cell under a drawn point on the map it falls on, how many
    maps right and down of this one that map is, and the cell this map's client data gives such a point."""
    row = math.floor((ORIGIN_Y - y) / ROW_HEIGHT + 0.5)
    col = math.floor((x - ORIGIN_X - (CELL_WIDTH // 2 if row % 2 else 0)) / CELL_WIDTH + 0.5)
    clamped = min(max(row * WIDTH + min(max(col, 0), WIDTH - 1), 0), WIDTH * HEIGHT - 1)
    down, row = divmod(row, HEIGHT)
    across, col = divmod(col, WIDTH)
    return row * WIDTH + col, across, down, clamped


def resolve(maps, positions):
    """Give each copy its home cell. `maps`: {map: [{e, c, g}]}, changed in place; `positions`: {(map, e): (x, y)}.

    A copy keeps c (the client's clamped cell) and gets hc = the cell of the element on its home map, h = that
    map, and dx/dy = how many maps right and down of this one the home map lies. The home is the one map that draws the element on its own grid; every
    other map drawing it is a copy, even when the element is drawn away from its cell (a zaap's arch) and the
    client's clamp cannot tell. With no such map, the copies are the clamped entries and the home the one that
    is not; an element whose home map does not list it takes the cell under its drawn point there, without h."""
    groups = {}
    for key, elements in maps.items():
        for element in elements:
            at = positions.get((key, element['e']))
            if at is not None:
                groups.setdefault(element['e'], []).append((key, element, placement(*at)))
    changed = 0
    for found in groups.values():
        on_grid = [entry for entry in found if entry[2][1:3] == (0, 0)]
        if len(on_grid) == 1:
            home, copies = on_grid[0], [entry for entry in found if entry is not on_grid[0]]
        else:
            copies = [entry for entry in found if entry[2][1:3] != (0, 0) and entry[1]['c'] == entry[2][3]]
            homes = [entry for entry in found if entry not in copies]
            home = homes[0] if len(homes) == 1 else None
        for key, element, (cell, across, down, _) in copies:
            if home is not None:
                home_key, home_element, (_, home_across, home_down, _) = home
                cell, across, down = home_element['c'], across - home_across, down - home_down
                element['h'] = int(home_key)
            element['hc'], element['dx'], element['dy'] = cell, across, down
            changed += 1
    return changed


def read_client(directory):
    """{map: [{e, c, g}]} and {(map, e): (x, y)} from a client's Map/Data bundles (3.6 or 3.8 layout)."""
    import pathlib
    import UnityPy
    from november_assets import map_elements, map_positions
    maps, positions = {}, {}
    for path in sorted(pathlib.Path(directory).glob('mapdata_assets_*.bundle')):
        for name, pointer in UnityPy.load(str(path)).container.items():
            leaf = name.rsplit('/', 1)[-1]
            if not (leaf.startswith('map_') and leaf.endswith('.asset') and leaf[4:-6].isdigit()):
                continue
            row = pointer.deref().read_typetree()
            key = leaf[4:-6]
            elements = map_elements(row)
            if elements:
                maps[key] = elements
                positions.update(((key, e), at) for e, at in map_positions(row).items())
    return maps, positions


def main(directory, path, unity='2022.3.20f1'):
    """Mends the copies of an interactive_elements.json made from the client in `directory` (its Map/Data
    folder), keeping the file's maps and their order. `unity`: the editor version the bundles leave out
    (2022.3.20f1 for client 3.6, 6000.3.16f1 for 3.8)."""
    import UnityPy
    UnityPy.config.FALLBACK_UNITY_VERSION = unity
    _, positions = read_client(directory)
    with open(path, encoding='utf-8-sig') as fh:
        maps = json.load(fh)
    changed = resolve(maps, positions)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        json.dump(maps, fh, separators=(',', ':'))
    print(f'{sum(len(v) for v in maps.values())} elements on {len(maps)} maps, {changed} copies of a neighbour\'s '
          f'element given their home cell -> {path}')


if __name__ == '__main__':
    sys.exit(main(*sys.argv[1:4]))
