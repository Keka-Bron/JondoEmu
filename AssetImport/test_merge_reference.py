"""Safety regressions for the catalogue merge, using disposable miniature databases."""
import contextlib
import io
import json
import sqlite3
import tempfile
import unittest
import zipfile
from contextlib import closing
from pathlib import Path
from unittest.mock import patch

import merge_reference as integrate


class ReferenceMergeTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.staged = self.root / 'staged'
        self.runtime = self.root / 'runtime'
        self.work = self.root / 'work'
        for root in (self.staged, self.runtime):
            (root / 'datos').mkdir(parents=True)
            (root / '.jondo-root').write_text('fixture')
        self.work.mkdir()
        (self.runtime / 'bases').mkdir()
        (self.runtime / 'config').mkdir()
        (self.runtime / 'JondoFix').mkdir()
        for name in ['config/server_settings.json', '.jondo-profile', 'JondoFix/JondoFix.dll', 'Jondo Server.exe']:
            (self.runtime / name).write_bytes(b'unchanged')
        (self.runtime / 'datos/interactive_elements.json').write_text('{"old":1}')
        (self.staged / 'datos/interactive_elements.json').write_text('{"new":2}')
        report = {'target': '3.8.2.5', 'counts': {'map_metadata': 15688},
                  'changed': ['datos/interactive_elements.json']}
        (self.staged / 'december-assets.json').write_text(json.dumps(report))
        (self.runtime / 'december-assets.json').write_text('{"old":true}')
        reference = self.root / 'reference.db'
        for path, fresh in [(self.runtime / 'bases/world.db', False), (reference, True)]:
            with closing(sqlite3.connect(path)) as db, db:
                for table in integrate.TABLES:
                    extra = ', IgnorePrisonGlyph INTEGER NOT NULL DEFAULT 0' if fresh and table == 'SpellLevels' else ''
                    db.execute(f'CREATE TABLE "{table}" (Id INTEGER PRIMARY KEY, Value TEXT{extra})')
                    db.execute(f'INSERT INTO "{table}" (Id,Value) VALUES(1,?)', ('client' if fresh else 'custom',))
                    if fresh:
                        db.execute(f'INSERT INTO "{table}" (Id,Value) VALUES(2,?)', ('new',))
                db.execute('CREATE TABLE Characters(Id INTEGER PRIMARY KEY, XP INTEGER)')
                db.execute('INSERT INTO Characters VALUES(7,123456)')
                if not fresh:
                    # The real seed spells this table Subareas; SQLite identifiers ignore case.
                    db.execute('ALTER TABLE SubAreas RENAME TO TemporarySubareas')
                    db.execute('ALTER TABLE TemporarySubareas RENAME TO Subareas')
        with zipfile.ZipFile(self.staged / 'datos/world.zip', 'w') as archive:
            archive.write(reference, 'world.db')

    def apply(self):
        with contextlib.redirect_stdout(io.StringIO()):
            integrate.run(self.staged, self.runtime, self.work, True)

    def test_reference_rows_are_merged_but_players_and_existing_map_topology_are_preserved(self):
        self.apply()
        with closing(sqlite3.connect(self.runtime / 'bases/world.db')) as db, db:
            self.assertEqual(123456, db.execute('SELECT XP FROM Characters WHERE Id=7').fetchone()[0])
            self.assertEqual('client', db.execute('SELECT Value FROM NpcTemplates WHERE Id=1').fetchone()[0])
            self.assertEqual('new', db.execute('SELECT Value FROM NpcTemplates WHERE Id=2').fetchone()[0])
            for table in integrate.INSERT_ONLY:
                self.assertEqual('custom', db.execute(f'SELECT Value FROM "{table}" WHERE Id=1').fetchone()[0])
                self.assertEqual('new', db.execute(f'SELECT Value FROM "{table}" WHERE Id=2').fetchone()[0])
            self.assertIn('IgnorePrisonGlyph', [r[1] for r in db.execute('PRAGMA table_info(SpellLevels)')])
        self.assertEqual('{"new":2}', (self.runtime / 'datos/interactive_elements.json').read_text())
        evidence = json.loads((self.work / 'integration.json').read_text())
        self.assertIn('Characters', evidence['protected_tables_verified'])
        self.assertTrue((Path(evidence['backup']) / 'world.db').is_file())

    def test_unexpected_player_write_rolls_back_the_database_and_keeps_old_assets(self):
        with closing(sqlite3.connect(self.runtime / 'bases/world.db')) as db, db:
            db.execute('CREATE TRIGGER unwanted AFTER UPDATE ON NpcTemplates BEGIN UPDATE Characters SET XP=XP+1; END')
        with self.assertRaisesRegex(ValueError, 'non-catalogue'):
            self.apply()
        with closing(sqlite3.connect(self.runtime / 'bases/world.db')) as db, db:
            self.assertEqual(123456, db.execute('SELECT XP FROM Characters WHERE Id=7').fetchone()[0])
            self.assertEqual('custom', db.execute('SELECT Value FROM ItemTemplates WHERE Id=1').fetchone()[0])
        self.assertEqual('{"old":1}', (self.runtime / 'datos/interactive_elements.json').read_text())

    def test_failed_asset_copy_rolls_back_reference_changes_and_restores_assets(self):
        real_copy = integrate.shutil.copy2

        def copy(src, dst, *args, **kwargs):
            if Path(src) == self.staged / 'datos/interactive_elements.json':
                Path(dst).write_text('partial copy')
                raise OSError('fixture copy failure')
            return real_copy(src, dst, *args, **kwargs)

        with patch.object(integrate.shutil, 'copy2', side_effect=copy):
            with self.assertRaisesRegex(OSError, 'fixture copy failure'):
                self.apply()
        with closing(sqlite3.connect(self.runtime / 'bases/world.db')) as db, db:
            self.assertEqual('custom', db.execute('SELECT Value FROM NpcTemplates WHERE Id=1').fetchone()[0])
            self.assertEqual(123456, db.execute('SELECT XP FROM Characters WHERE Id=7').fetchone()[0])
        self.assertEqual('{"old":1}', (self.runtime / 'datos/interactive_elements.json').read_text())


if __name__ == '__main__':
    unittest.main()
