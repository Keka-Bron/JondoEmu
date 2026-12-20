"""Plan/apply a client reference refresh without replacing a player's world database.

Stop the server before --apply. The staged root must be produced by import-beta.py.
Only named catalogue tables and the importer's declared datos files may be changed.
"""
import argparse
import datetime
import hashlib
import json
import shutil
import sqlite3
import zipfile
from contextlib import closing
from pathlib import Path

TABLES = (
    'ItemTemplates', 'ItemEffects', 'MonsterTemplates', 'Monsters', 'NpcTemplates',
    'SpellTemplates', 'Spells', 'SpellLevels', 'SpellVariants', 'Skills',
    'Recipes', 'RecipeIngredients', 'SkillCraftableItems', 'SubAreaTemplates',
    'SubAreas', 'Effects', 'Translations', 'MapPositions', 'MapTemplates',
    'MapScrolls', 'Dungeons', 'DungeonRooms',
)
# Preserve operator-authored map metadata and the ordered rooms of existing dungeons.
INSERT_ONLY = {'MapPositions', 'MapTemplates', 'MapScrolls', 'Dungeons', 'DungeonRooms'}


def ident(value):
    return '"' + value.replace('"', '""') + '"'


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def schema(db, table, database='main'):
    return db.execute(f'PRAGMA {database}.table_info({ident(table)})').fetchall()


def protected(db):
    result = {}
    tables = [r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'")]
    references = {name.casefold() for name in TABLES}
    for table in sorted(name for name in tables if name.casefold() not in references):
        columns = schema(db, table)
        keys = [r[1] for r in sorted(columns, key=lambda x: x[5]) if r[5]]
        order = ','.join(map(ident, keys)) if keys else 'rowid'
        hasher, count = hashlib.sha256(), 0
        for row in db.execute(f'SELECT * FROM {ident(table)} ORDER BY {order}'):
            line = json.dumps(row, ensure_ascii=False, default=lambda b: {'blob': b.hex()}, separators=(',', ':'))
            hasher.update(line.encode('utf-8') + b'\n')
            count += 1
        result[table] = {'rows': count, 'sha256': hasher.hexdigest()}
    return result


def prepare(staged, reference):
    report = json.loads((staged / 'december-assets.json').read_bytes())
    if report['target'] != '3.8.2.5' or report['counts']['map_metadata'] != 15688:
        raise ValueError('Not the expected complete 3.8.2.5 import')
    reference.mkdir(parents=True, exist_ok=True)
    database = reference / 'world.db'
    if not database.exists():
        with zipfile.ZipFile(staged / 'datos/world.zip') as archive:
            with archive.open('world.db') as src, database.open('wb') as dst:
                shutil.copyfileobj(src, dst)
    return report, database


def run(staged, runtime, work, apply):
    staged, runtime, work = staged.resolve(), runtime.resolve(), work.resolve()
    for root in (staged, runtime):
        if not (root / '.jondo-root').is_file():
            raise ValueError(f'Missing root marker: {root}')
    report, reference = prepare(staged, work / 'Reference')
    runtime_db = runtime / 'bases/world.db'
    with closing(sqlite3.connect(runtime_db.as_uri() + ('?mode=rw' if apply else '?mode=ro'), uri=True)) as db:
        db.execute('ATTACH DATABASE ? AS fresh', (reference.as_uri() + '?mode=ro',))
        plan = {'created': datetime.datetime.now().isoformat(), 'target': '3.8.2.5',
                'runtime': str(runtime), 'tables': {}, 'files': []}
        for table in TABLES:
            old, new = schema(db, table), schema(db, table, 'fresh')
            if not old or not new:
                raise ValueError(f'Missing catalogue table: {table}')
            pk = [r[1] for r in sorted(new, key=lambda r: r[5]) if r[5]]
            if not pk:
                raise ValueError(f'No primary key for {table}')
            condition = ' AND '.join(f'o.{ident(k)}=n.{ident(k)}' for k in pk)
            missing = db.execute(f'SELECT COUNT(*) FROM fresh.{ident(table)} n '
                                 f'WHERE NOT EXISTS(SELECT 1 FROM main.{ident(table)} o WHERE {condition})').fetchone()[0]
            extra = [r[1] for r in new if r[1] not in {c[1] for c in old}]
            if extra and (table, extra) != ('SpellLevels', ['IgnorePrisonGlyph']):
                raise ValueError(f'Unexpected schema change: {table} {extra}')
            plan['tables'][table] = {'before': db.execute(f'SELECT COUNT(*) FROM {ident(table)}').fetchone()[0],
                                     'reference': db.execute(f'SELECT COUNT(*) FROM fresh.{ident(table)}').fetchone()[0],
                                     'missing': missing, 'add_columns': extra,
                                     'policy': 'insert-only' if table in INSERT_ONLY else 'upsert'}
        for relative in report['changed']:
            path = Path(relative)
            if path.parts[0] != 'datos' or '..' in path.parts or path.is_absolute():
                raise ValueError(f'Unexpected imported file: {relative}')
            if not (staged / path).is_file() or not (runtime / path).resolve().is_relative_to(runtime):
                raise ValueError(f'Invalid target: {relative}')
            target = runtime / path
            if not target.is_file() or digest(target) != digest(staged / path):
                plan['files'].append(relative)
        plan['files'].append('december-assets.json')
        authored = Path('content/npcs/spawns.json')
        if (staged / authored).is_file() and (not (runtime / authored).is_file()
                                              or digest(staged / authored) != digest(runtime / authored)):
            plan['files'].append(authored.as_posix())
        (work / 'plan.json').write_text(json.dumps(plan, indent=2), encoding='utf-8')
        if not apply:
            print(json.dumps({'missing': {k: v['missing'] for k, v in plan['tables'].items()},
                              'files': plan['files']}, ensure_ascii=False), flush=True)
            return

        backup = work / ('Backup-' + datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
        backup.mkdir()
        with closing(sqlite3.connect(backup / 'world.db')) as copy:
            db.backup(copy)
        before = protected(db)
        backed_up = []
        for relative in plan['files']:
            target = runtime / relative
            if target.is_file():
                saved = backup / relative
                saved.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(target, saved)
                backed_up.append(relative)
        configuration = {str(p.relative_to(runtime)): digest(p) for p in
                         [runtime / 'config/server_settings.json', runtime / '.jondo-profile',
                          runtime / 'JondoFix/JondoFix.dll', runtime / 'Jondo Server.exe']}
        changes = {}
        try:
            with db:
                for table in TABLES:
                    if plan['tables'][table]['add_columns']:
                        db.execute('ALTER TABLE SpellLevels ADD COLUMN IgnorePrisonGlyph INTEGER NOT NULL DEFAULT 0')
                    columns = [r[1] for r in schema(db, table, 'fresh')]
                    pk = [r[1] for r in sorted(schema(db, table, 'fresh'), key=lambda r: r[5]) if r[5]]
                    cols = ','.join(map(ident, columns))
                    conflict = ','.join(map(ident, pk))
                    assignment = ','.join(f'{ident(c)}=excluded.{ident(c)}' for c in columns if c not in pk)
                    different = ' OR '.join(f'{ident(c)} IS NOT excluded.{ident(c)}' for c in columns if c not in pk)
                    action = 'DO NOTHING' if table in INSERT_ONLY else f'DO UPDATE SET {assignment} WHERE {different}'
                    prior = db.total_changes
                    db.execute(f'INSERT INTO main.{ident(table)} ({cols}) SELECT {cols} FROM fresh.{ident(table)} WHERE true '
                               f'ON CONFLICT ({conflict}) {action}')
                    changes[table] = db.total_changes - prior
                after = protected(db)
                if after != before:
                    changed = [name for name in set(before) | set(after) if before.get(name) != after.get(name)]
                    raise ValueError('A non-catalogue table changed; transaction rolled back: ' + ', '.join(sorted(changed)))
                if db.execute('PRAGMA quick_check').fetchall() != [('ok',)]:
                    raise ValueError('SQLite quick_check failed')
                for relative in plan['files']:
                    target = runtime / relative
                    target.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(staged / relative, target)
                    if digest(target) != digest(staged / relative):
                        raise ValueError(f'Copy verification failed: {relative}')
                for relative, expected in configuration.items():
                    if digest(runtime / relative) != expected:
                        raise ValueError(f'Configuration or binary changed: {relative}')
        except Exception:
            for relative in plan['files']:
                target = runtime / relative
                if relative in backed_up:
                    shutil.copy2(backup / relative, target)
                elif target.is_file():
                    target.unlink()
            raise
        result = dict(plan, backup=str(backup), changed_rows=changes,
                      protected_tables_verified=before, configuration_verified=configuration,
                      files_verified={name: digest(runtime / name) for name in plan['files']})
        (work / 'integration.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
        print(json.dumps({'changed_rows': changes, 'files': len(plan['files']),
                          'protected_tables': len(before), 'backup': str(backup)}, ensure_ascii=False), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--staged', required=True, type=Path)
    parser.add_argument('--runtime', required=True, type=Path)
    parser.add_argument('--work', required=True, type=Path)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    run(args.staged.resolve(), args.runtime.resolve(), args.work.resolve(), args.apply)
