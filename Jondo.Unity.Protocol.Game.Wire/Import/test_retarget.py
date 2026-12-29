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
    def test_target_only_response_preserves_nested_result_and_rejects_kind_change(self):
        schema = api['game'].Schema('''syntax = "proto3";
            message reply { int32 id = 1; oneof outcome { reply.ok accepted = 2; } }
            message reply.ok {}
            message root {} message ask {} message answer {} message notice {}''')
        local = {'stableNamespace': 'Jondo.Unity.Protocol.Game', 'generatedNamespace': 'Jondo.Unity.Protocol.Game.Wire',
                 'className': 'GameBindings', 'conversionException': 'GameConversionException',
                 'messages': {}, 'enums': {}, 'gameEnvelope': {}}
        response = {'name': 'PurchaseResponse', 'kind': 'response', 'fields': {'id': 'item_id', 'accepted': 'success'},
                    'oneofs': {'outcome': 'result'}}
        envelopes = {'root': 'Message', 'ask': 'Request', 'answer': 'Response', 'notice': 'Event'}
        target = {'messages': {alias: {'name': role, 'kind': 'envelope', 'fields': {}}
                               for alias, role in envelopes.items()}, 'enums': {}}
        target['messages'].update({'reply': response, 'reply.ok': {'name': 'PurchaseResponse.Success', 'fields': {}}})
        policy = {'addedResponses': ['PurchaseResponse'], 'addedMessages': ['PurchaseResponse.Success']}
        messages = api['retarget'](local, local, target, schema, policy)['messages']
        self.assertEqual('PurchaseResponseSuccess', messages['ok']['name'])
        self.assertEqual({'id': 'ItemId'}, messages['reply']['fields'])
        result = messages['reply']['oneofs']['outcome']
        self.assertEqual('PurchaseResponseCaseNone', result['noneType'])
        self.assertEqual('PurchaseResponseCaseSuccess', result['cases']['accepted']['type'])
        response['kind'] = 'event'
        with self.assertRaisesRegex(ValueError, 'Review added response'):
            api['retarget'](local, local, target, schema, policy)

    def test_supplements_reject_conflicting_published_fields_and_roles(self):
        entry = {'name': 'Notice', 'kind': 'event', 'fields': {'a': 'title', 'b': 'text'}}
        policy = {'supplement': {'notice': entry}}
        for conflict in ({'kind': 'response'}, {'fields': {'b': 'other'}}, {'fields': {'c': 'extra'}}):
            with self.subTest(conflict=conflict), self.assertRaisesRegex(ValueError, 'supplement for notice'):
                api['game'].with_supplement({'messages': {'notice': entry | conflict}}, policy)

    def test_local_fields_require_reviewed_owner_and_unique_roles(self):
        report = {'messages': {'notice': {'name': 'Notice', 'fields': {'a': 'title'}}}}
        supplement = api['game'].with_supplement
        for owner, fields in [('Other', {'b': 'text'}), ('Notice', {'a': 'text'}), ('Notice', {'b': 'title'})]:
            with self.subTest(owner=owner, fields=fields), self.assertRaises(ValueError):
                supplement(report, {'supplementFields': {'notice': [owner, fields]}})
        policy = {'supplementFields': {'notice': ['Notice', {'b': 'text'}]}}
        extended = supplement(report, policy)
        self.assertEqual({'a': 'title', 'b': 'text'}, extended['messages']['notice']['fields'])
        self.assertEqual(extended, supplement(extended, policy))
        self.assertNotIn('b', report['messages']['notice']['fields'])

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

    def test_local_endpoint_cannot_shadow_a_newly_published_binding(self):
        published = {'name': 'Notice', 'kind': 'event', 'fields': {}}
        donor = {'messages': {'old': published}, 'enums': {}}
        local = {**donor, 'gameEnvelope': {}}
        target = {'messages': {'dest': published}, 'enums': {}}
        schema = api['game'].Schema('syntax = "proto3"; message dest { string text = 1; }')
        replacement = {'name': 'LocalNotice', 'kind': 'event', 'fields': {'text': 'Content'}}
        policy = {'typeOnly': ['Notice'], 'localBindings': {'messages': {'dest': replacement}}}
        for change in ({'fields': {'text': 'content'}}, {'kind': 'response'}):
            target['messages']['dest'] = published | change
            with self.subTest(change=change), self.assertRaises(ValueError):
                api['retarget'](local, donor, target, schema, policy)
        target['messages']['dest'] = published
        target['messages']['other'] = {'name': 'LocalNotice', 'kind': 'event', 'fields': {}}
        with self.assertRaisesRegex(ValueError, 'Review local binding for dest'):
            api['retarget'](local, donor, target, schema, policy)

    @unittest.skipUnless(os.environ.get('JONDO_REMAP_CHECKOUT'), 'requires published Remap profiles')
    def test_normal_cli_reconstructs_both_profiles_from_default_bindings(self):
        repo = IMPORT.parents[1]
        remap = Path(os.environ['JONDO_REMAP_CHECKOUT']).resolve()
        # A Game-only publication invalidates the Connection stage. Never read a stale export.
        both = all('connection-mapping' in api['read_json'](remap / 'out' / build / 'manifest.json')['stages']
                   for build in api['PROFILES'])
        projects = ['Jondo.Unity.Protocol.Game.Wire']
        if both:
            projects.append('Jondo.Unity.Protocol.Connection.Wire')
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            script_dir = root / IMPORT.relative_to(repo)
            shutil.copytree(IMPORT, script_dir)
            for project in projects:
                shutil.copytree(repo / project / 'Mappings', root / project / 'Mappings')
            # Refresh the canonical donor first. Published reports omit locally
            # maintained messages that must survive this step and both retargets.
            canonical = Path(projects[0], 'Mappings', 'game-3.6.10.10.json')
            subprocess.run([sys.executable, str(script_dir / 'import-game.py'), '--bindings-only',
                            '--schema', str(repo / projects[0] / 'Schemas/game-3.6.10.10.proto'),
                            '--mapping', str(remap / 'out/11-08-2026/reports/mapping.json'),
                            '--bindings', str(root / canonical)], check=True)
            self.assertEqual((repo / canonical).read_bytes(), (root / canonical).read_bytes())
            for build, version in api['PROFILES'].items():
                subprocess.run([sys.executable, str(script_dir / 'retarget-remap.py'), '--remap', str(remap),
                                '--build', build, *([] if both else ['--scope', 'game'])], check=True)
                for project in projects:
                    folder = Path(project, 'Profiles', version)
                    # The separately maintained raw dictionary is not an output of retargeting.
                    for expected in (repo / folder).iterdir():
                        if expected.name == 'raw.json':
                            continue
                        actual = root / folder / expected.name
                        with self.subTest(version=version, file=expected.name):
                            if expected.suffix == '.proto':
                                self.assertEqual(expected.read_bytes(), actual.read_bytes())
                            elif expected.suffix == '.json':
                                contract = lambda path: api['binding_contract'](api['read_json'](path))
                                self.assertEqual(contract(expected), contract(actual))
