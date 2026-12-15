import os
import runpy
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

IMPORT = Path(__file__).resolve().parent
api = runpy.run_path(str(IMPORT / 'retarget-remap.py'))


class RetargetTests(unittest.TestCase):
    def test_unexplained_missing_member_fails_and_stale_exception_fails(self):
        local = {'messages': {'old': {'name': 'Notice', 'fields': {'a': 'LocalTitle'}}}, 'enums': {}}
        donor = {'messages': {'old': {'name': 'Notice', 'fields': {'a': 'title'}}}, 'enums': {}}
        target = {'messages': {'dest': {'name': 'Notice', 'fields': {}}}, 'enums': {}}
        schema = api['game'].Schema('syntax = "proto3"; message dest { string b = 2; }')
        with self.assertRaisesRegex(ValueError, 'Notice.title'):
            api['retarget'](local, donor, target, schema)
        omission = {'absentFields': {'Notice': ['title']}}
        result = api['retarget'](local, donor, target, schema, omission)
        self.assertEqual({}, result['messages']['dest']['fields'])
        target['messages']['dest']['fields'] = {'b': 'title'}
        with self.assertRaisesRegex(ValueError, 'Review omission of Notice.title'):
            api['retarget'](local, donor, target, schema, omission)
        result = api['retarget'](local, donor, target, schema)
        self.assertEqual({'b': 'LocalTitle'}, result['messages']['dest']['fields'])

    @unittest.skipUnless(os.environ.get('JONDO_REMAP_CHECKOUT'), 'requires published Remap profiles')
    def test_normal_cli_reconstructs_both_profiles_from_default_bindings(self):
        repo = IMPORT.parents[1]
        remap = Path(os.environ['JONDO_REMAP_CHECKOUT']).resolve()
        projects = ('Jondo.Unity.Protocol.Game.Wire', 'Jondo.Unity.Protocol.Connection.Wire')
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            script_dir = root / IMPORT.relative_to(repo)
            shutil.copytree(IMPORT, script_dir)
            for project in projects:
                shutil.copytree(repo / project / 'Mappings', root / project / 'Mappings')
            for build, version in api['PROFILES'].items():
                subprocess.run([sys.executable, str(script_dir / 'retarget-remap.py'), '--remap', str(remap),
                                '--build', build], check=True)
                for project in projects:
                    folder = Path(project, 'Profiles', version)
                    for expected in (repo / folder).iterdir():
                        actual = root / folder / expected.name
                        with self.subTest(version=version, file=expected.name):
                            if expected.suffix == '.proto':
                                self.assertEqual(expected.read_bytes(), actual.read_bytes())
                            elif expected.suffix == '.json':
                                contract = lambda path: api['binding_contract'](api['read_json'](path))
                                self.assertEqual(contract(expected), contract(actual))
