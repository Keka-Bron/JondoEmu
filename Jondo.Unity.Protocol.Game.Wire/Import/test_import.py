import copy
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location('game_import', Path(__file__).with_name('import-game.py'))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

VERSION = '3.6.10.10'
SOURCE = '''syntax = "proto3";
import "google/protobuf/any.proto";
message outer.root { oneof route { outer.event notice = 1; outer.request ask = 2; outer.response reply = 3; } }
message outer.event { google.protobuf.wellknowntypes.Any content = 1; }
message outer.request { google.protobuf.wellknowntypes.Any content = 1; int32 id = 2; }
message outer.response { google.protobuf.wellknowntypes.Any content = 1; int32 id = 2; }
message outer.example {
  int32 count = 1;
  outer.mode state = 2;
  optional string unused = 3;
  repeated sint64 ids = 4 [packed = false];
  map<int32, int> entries = 5;
  oneof extra { int detail = 6; bool flag = 7; }
}
message int { bytes data = 1; }
enum outer.mode { ZERO = 0; ACTIVE = 3; NEGATIVE = -3; }
'''


def mapping():
    return {
        'stableNamespace': 'Jondo.Unity.Protocol.Game',
        'generatedNamespace': 'Jondo.Unity.Protocol.Game.Wire',
        'className': 'GameBindings', 'conversionException': 'GameConversionException',
        'messages': {'outer.example': {'name': 'ExampleRequest', 'kind': 'request',
                                      'fields': {'count': 'Count', 'state': 'State'}}},
        'enums': {'outer.mode': {'name': 'ExampleState', 'values': {'ZERO': 'None', 'ACTIVE': 'Active'}}},
        'gameEnvelope': {
            'Message': {'alias': 'outer.root', 'fields': {'notice': 'event', 'ask': 'request', 'reply': 'response'}},
            'Event': {'alias': 'outer.event', 'fields': {'content': 'content'}},
            'Request': {'alias': 'outer.request', 'fields': {'content': 'content', 'id': 'uid'}},
            'Response': {'alias': 'outer.response', 'fields': {'content': 'content', 'id': 'uid'}}},
        'wireAliases': {'outer.example': 'public_example'}
    }


def inputs(root, bindings=None):
    schema, bindings_file = root / 'input.proto', root / 'bindings.json'
    schema.write_text(SOURCE, encoding='utf-8')
    bindings_file.write_text(json.dumps(mapping() if bindings is None else bindings), encoding='utf-8')
    return schema, bindings_file


class ImportTests(unittest.TestCase):
    def test_normalization_preserves_structure_presence_and_attributes(self):
        result = module.Schema(SOURCE).normalized()
        self.assertIn('message int_', result)
        self.assertIn('optional string unused = 3', result)
        self.assertIn('repeated sint64 ids = 4 [ packed = false ]', result)
        self.assertIn('map<int32, int_> entries = 5', result)
        self.assertIn('oneof extra', result)
        self.assertIn('int_ detail = 6', result)
        self.assertIn('google.protobuf.Any content = 1', result)
        self.assertIn('NEGATIVE = -3', result)
        self.assertEqual(result, module.Schema(result).normalized())

    def test_flat_collisions_duplicate_mapping_keys_and_unsupported_syntax_fail(self):
        with self.assertRaisesRegex(ValueError, 'collision'):
            module.Schema('message a.x {} message b.x {}').normalized()
        with self.assertRaisesRegex(ValueError, 'collision'):
            module.Schema('message int {} message int_ {}').normalized()
        with self.assertRaisesRegex(ValueError, 'Duplicate'):
            json.loads('{"messages": {}, "Messages": {}}', object_pairs_hook=module.unique)
        with self.assertRaises(ValueError):
            module.Schema('syntax = "proto2";')
        with self.assertRaises(ValueError):
            module.Schema('option java_package = "other";')

    def test_explicit_file_import_maintains_models_and_normalizes_mapping_references(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            schema, bindings_file = inputs(root)
            destination = root / 'wire'
            model = root / 'Jondo.Unity.Protocol.Game/Messages.cs'
            model.parent.mkdir()
            model.write_text('// independently maintained source', encoding='utf-8')
            module.import_sources(schema, bindings_file, destination, VERSION)
            result = json.loads((destination / f'Mappings/game-{VERSION}.json').read_text())
            self.assertEqual({'count': 'Count', 'state': 'State'}, result['messages']['example']['fields'])
            self.assertNotIn('ignoredWireFields', result['messages']['example'])
            self.assertNotIn('int_', result['messages'])
            self.assertEqual('root', result['gameEnvelope']['Message']['alias'])
            self.assertEqual('event_', result['gameEnvelope']['Event']['alias'])
            self.assertEqual('public_example', result['wireAliases']['example'])
            self.assertEqual('int', result['wireAliases']['int_'])
            installed_schema = destination / f'Schemas/game-{VERSION}.proto'
            raw = module.Schema(installed_schema.read_text())
            self.assertEqual(7, len(raw.messages['example']))
            self.assertIn('int_', raw.messages)
            self.assertEqual('// independently maintained source', model.read_text())

            # Already normalized files are valid inputs; aliases/case bindings are not lost.
            other = root / 'second-output'
            module.import_sources(installed_schema, destination / f'Mappings/game-{VERSION}.json', other, VERSION)
            self.assertEqual(installed_schema.read_bytes(), (other / f'Schemas/game-{VERSION}.proto').read_bytes())
            self.assertEqual(result, json.loads((other / f'Mappings/game-{VERSION}.json').read_text()))

    def test_invalid_mapping_leaves_all_previous_outputs_intact(self):
        for mutation in ('field', 'case', 'policy', 'alias'):
            with self.subTest(mutation=mutation), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                bindings = mapping()
                message = bindings['messages']['outer.example']
                if mutation == 'field':
                    message['fields']['missing'] = 'Count'
                elif mutation == 'case':
                    message['oneofs'] = {'extra': {'member': 'Extra', 'cases': {'count': {'type': 'ExampleCase'}}}}
                elif mutation == 'policy':
                    message['unexpectedPolicy'] = True
                else:
                    bindings['wireAliases']['int'] = 'public_example'
                schema, bindings_file = inputs(root, bindings)
                destination = root / 'wire'
                previous = [destination / f'Schemas/game-{VERSION}.proto', destination / f'Mappings/game-{VERSION}.json']
                for path in previous:
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_text('previous input')
                with self.assertRaises(ValueError):
                    module.import_sources(schema, bindings_file, destination, VERSION)
                for path in previous:
                    self.assertEqual('previous input', path.read_text())

    def test_versions_must_be_numeric_protocol_identifiers(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            schema, bindings_file = inputs(root)
            for version in ('2026-01-01', '../escape', 'latest', '3.6.10'):
                with self.subTest(version=version), self.assertRaisesRegex(ValueError, 'Protocol version'):
                    module.import_sources(schema, bindings_file, root / 'wire', version)
            self.assertFalse((root / 'wire').exists())


def reviewed_mapping():
    return {
        'messages': {
            'outer.root': {'name': 'Message', 'kind': 'envelope',
                           'fields': {'notice': 'event', 'ask': 'request', 'reply': 'response'},
                           'oneofs': {'route': 'kind'}},
            'outer.event': {'name': 'Event', 'kind': 'envelope', 'fields': {'content': 'content'}},
            'outer.request': {'name': 'Request', 'kind': 'envelope', 'fields': {'content': 'content', 'id': 'uid'}},
            'outer.response': {'name': 'Response', 'kind': 'envelope', 'fields': {'content': 'content', 'id': 'uid'}},
            'outer.example': {'name': 'ExampleRequest', 'kind': 'request',
                              'fields': {'count': 'count', 'state': 'state', 'unused': 'unused',
                                         'ids': 'identifiers', 'entries': 'entries', 'detail': 'detail', 'flag': 'flag'},
                              'oneofs': {'extra': 'extra'}},
            'int': {'name': 'ExtraDetail', 'fields': {'data': 'data'}}},
        'enums': {'outer.mode': {'name': 'ExampleState', 'values': {
            'ZERO': 'None', 'ACTIVE': 'Active', 'NEGATIVE': 'Negative'}}}}


class RemapImportTests(unittest.TestCase):
    def test_throw_and_drop_keep_their_reviewed_payload_names(self):
        schema = module.Schema(SOURCE + 'message a {} message b {}')
        reviewed = reviewed_mapping()
        reviewed['messages']['a'] = {'name': 'FightActionThrowCharacter', 'fields': {}}
        reviewed['messages']['b'] = {'name': 'FightActionDropCharacter', 'fields': {}}
        previous = mapping()
        previous['wireAliases']['outer.example'] = 'outer.example'
        messages = module.adapt(schema, reviewed, previous)['messages']
        self.assertEqual('FightActionThrowCharacter', messages['a']['name'])
        self.assertEqual('FightActionDropCharacter', messages['b']['name'])

    def test_adaptation_preserves_local_names_policies_aliases_and_oneof_absence(self):
        previous = mapping()
        previous['wireAliases']['outer.example'] = 'outer.example'
        previous['messages']['outer.example']['fields'].update(count='ExistingCount', unused='Unused')
        previous['messages']['outer.example'].update(
            ignoredStableMembers=['LocalPolicy'], defaultOnAbsence=['unused'])
        original = copy.deepcopy(previous)
        result = module.adapt(module.Schema(SOURCE), reviewed_mapping(), previous)
        message = result['messages']['example']
        self.assertEqual('ExistingCount', message['fields']['count'])
        self.assertEqual('Identifiers', message['fields']['ids'])
        self.assertEqual(['LocalPolicy'], message['ignoredStableMembers'])
        self.assertEqual(['unused'], message['defaultOnAbsence'])
        self.assertEqual('ExampleRequestCaseNone', message['oneofs']['extra']['noneType'])
        self.assertEqual({'type': 'ExampleRequestCaseDetail', 'member': 'Value'},
                         message['oneofs']['extra']['cases']['detail'])
        self.assertEqual('outer.example', result['wireAliases']['example'])
        self.assertEqual('int', result['wireAliases']['int_'])
        self.assertEqual('ExtraDetail', result['messages']['int_']['name'])
        self.assertEqual('Negative', result['enums']['mode']['values']['NEGATIVE'])
        self.assertEqual(original, previous)
        self.assertEqual(result, module.adapt(module.Schema(module.Schema(SOURCE).normalized()),
                                              reviewed_mapping(), result))

    def test_identity_scope_and_policy_conflicts_require_explicit_migration(self):
        for mutation in ('identity', 'kind', 'field', 'enum', 'envelope', 'default', 'branch', 'unknown', 'alias'):
            with self.subTest(mutation=mutation):
                source, previous = reviewed_mapping(), mapping()
                previous['wireAliases']['outer.example'] = 'outer.example'
                target = source['messages']['outer.example']
                if mutation == 'identity':
                    target['name'] = 'OtherRequest'
                elif mutation == 'kind':
                    target['kind'] = 'event'
                elif mutation == 'field':
                    del target['fields']['count']
                elif mutation == 'enum':
                    source['enums']['outer.mode']['values']['ZERO'] = 'Changed'
                elif mutation == 'envelope':
                    source['messages']['outer.request']['fields']['id'] = 'other'
                elif mutation == 'default':
                    previous['messages']['outer.example']['defaultOneofs'] = {'extra': 'detail'}
                elif mutation == 'branch':
                    previous['messages']['outer.example']['oneofs'] = {'extra': {
                        'member': 'Extra', 'cases': {'detail': {'type': 'MaintainedCase', 'member': 'Value'}}}}
                elif mutation == 'alias':
                    previous['wireAliases']['outer.example'] = 'changed'
                else:
                    target['fields']['unknown'] = 'unknown'
                with self.assertRaises(ValueError):
                    module.adapt(module.Schema(SOURCE), source, previous)

    def test_reviewed_import_is_repeatable(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            previous = mapping()
            previous['wireAliases']['outer.example'] = 'outer.example'
            schema, bindings = inputs(root, previous)
            source = root / 'reviewed.json'
            source.write_text(json.dumps(reviewed_mapping()), encoding='utf-8')
            destination = root / 'wire'
            module.import_sources(schema, source, destination, VERSION, bindings)
            installed = destination / f'Mappings/game-{VERSION}.json'
            before = installed.read_bytes()
            module.import_sources(schema, source, destination, VERSION, installed)
            self.assertEqual(before, installed.read_bytes())

    def test_bindings_only_preserves_correlated_response_and_schema(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            previous = mapping()
            previous['messages']['outer.example'].update(name='MapRunningFightsResponse', kind='response')
            previous['wireAliases']['outer.example'] = 'outer.example'
            schema, bindings = inputs(root, previous)
            source = reviewed_mapping()
            entry = source['messages']['outer.example']
            entry.update(name='MapRunningFightsEvent', kind='event')
            reviewed = root / 'reviewed.json'
            reviewed.write_text(json.dumps(source), encoding='utf-8')
            schema_before = schema.read_bytes()
            module.refresh_bindings(schema, reviewed, bindings)
            before = bindings.read_bytes()
            mapped = json.loads(before)['messages']['example']
            self.assertEqual(('MapRunningFightsResponse', 'response'), (mapped['name'], mapped['kind']))
            module.refresh_bindings(schema, reviewed, bindings)
            self.assertEqual(before, bindings.read_bytes())
            self.assertEqual(schema_before, schema.read_bytes())

            entry['kind'] = 'request'
            reviewed.write_text(json.dumps(source), encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'correlated-response override'):
                module.refresh_bindings(schema, reviewed, bindings)
            self.assertEqual(before, bindings.read_bytes())


if __name__ == '__main__':
    unittest.main()
