import importlib.util
import copy
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location('compare', Path(__file__).with_name('compare-profiles.py'))
compare = importlib.util.module_from_spec(spec)
spec.loader.exec_module(compare)
retarget_spec = importlib.util.spec_from_file_location('retarget', Path(__file__).with_name('retarget-remap.py'))
retarget = importlib.util.module_from_spec(retarget_spec)
retarget_spec.loader.exec_module(retarget)


def schema(body):
    return compare.game.Schema('syntax = "proto3";\n' + body)


def mapping(messages=None, enums=None):
    return dict(messages=messages or {}, enums=enums or {})


class ProfileComparisonTests(unittest.TestCase):
    def test_native_review_overlay_retargets_members_and_rejects_stale_anchors(self):
        canonical = mapping({'old': dict(name='Reviewed', kind='event', fields={'price': 'Amount'})})
        target = schema('message fresh { int64 changed = 3; int32 raw = 2; }')
        bridges = [dict(name='Reviewed', oldAlias='old', newAlias='fresh', fields={'price': 'changed'})]
        output = retarget.apply_reviewed_candidates(mapping(), target, canonical, bridges)
        self.assertEqual({'changed': 'Amount'}, output['messages']['fresh']['fields'])
        self.assertEqual('event', output['messages']['fresh']['kind'])
        with self.assertRaisesRegex(ValueError, 'already bound'):
            retarget.apply_reviewed_candidates(output, target, canonical, bridges)
        broken = copy.deepcopy(bridges)
        broken[0]['fields']['price'] = 'absent'
        with self.assertRaisesRegex(ValueError, 'target candidate fields'):
            retarget.apply_reviewed_candidates(mapping(), target, canonical, broken)

    def test_reviewed_type_identity_does_not_invent_missing_target_fields(self):
        old, new = schema('message a { int64 price = 1; }'), schema('message b {}')
        a = mapping({'a': dict(name='Reprice', kind='request', fields={'price': 'Price'})})
        review = {'Reprice': dict(alias='b', kind='request', expectedFieldCount=0, evidence=['independent-reviewed-export'])}
        report = compare.compare_scope(old, a, new, mapping(), review)
        self.assertEqual('reviewed_type_only', report['types'][0]['status'])
        self.assertEqual('b', report['types'][0]['newAlias'])
        self.assertFalse(report['types'][0]['usableAsSemanticBinding'])
        self.assertIsNone(report['fields'][0]['new'])
        with self.assertRaisesRegex(ValueError, 'type-only schema'):
            compare.compare_scope(old, a, schema('message b { int64 unknown = 1; }'), mapping(), review)

    def test_rotated_tags_follow_stable_members_and_not_wire_positions(self):
        old = schema('message old { string a = 1; int32 b = 2; }')
        new = schema('message fresh { int32 x = 1; string y = 7; }')
        a = mapping({'old': dict(name='Request', fields={'a': 'Text', 'b': 'Count'})})
        b = mapping({'fresh': dict(name='Request', fields={'x': 'Count', 'y': 'Text'})})
        report = compare.compare_scope(old, a, new, b)
        fields = {r['member']: r for r in report['fields']}
        self.assertEqual((1, 7), (fields['Text']['old']['tag'], fields['Text']['new']['tag']))
        self.assertEqual((2, 1), (fields['Count']['old']['tag'], fields['Count']['new']['tag']))
        self.assertEqual(['tag'], fields['Count']['changes'])

    def test_reused_alias_does_not_create_a_semantic_pair(self):
        s = schema('message same { }')
        report = compare.compare_scope(s, mapping({'same': dict(name='Before')}), s, mapping({'same': dict(name='After')}))
        self.assertEqual({'not_bound_in_target', 'target_only_binding'}, {r['status'] for r in report['types']})

    def test_oneof_branches_match_by_member_and_case_type_with_presence(self):
        old = schema('message a { oneof pick { int32 zero = 1; string text = 2; } }')
        new = schema('message b { oneof changed { string word = 3; int32 number = 4; } }')
        a = mapping({'a': dict(name='Union', oneofs={'pick': dict(member='Value', cases={
            'zero': dict(type='Numeric', member='Id'), 'text': dict(type='Words', member='Text')})})})
        b = mapping({'b': dict(name='Union', oneofs={'changed': dict(member='Value', cases={
            'number': dict(type='Numeric', member='Id'), 'word': dict(type='Words', member='Text')})})})
        rows = {r['member']: r for r in compare.compare_scope(old, a, new, b)['fields']}
        self.assertEqual(4, rows['Value:Numeric:Id']['new']['tag'])
        self.assertEqual('changed', rows['Value:Numeric:Id']['new']['group'])
        self.assertNotIn('oneof_membership', rows['Value:Numeric:Id']['changes'])

    def test_enum_zero_and_renumbering_are_preserved_by_semantic_identity(self):
        old, new = schema('enum a { off = 0; on = 8; }'), schema('enum b { yes = 0; no = 3; }')
        a = mapping(enums={'a': dict(name='State', values={'off': 'Disabled', 'on': 'Enabled'})})
        b = mapping(enums={'b': dict(name='State', values={'no': 'Disabled', 'yes': 'Enabled'})})
        rows = {r['member']: r for r in compare.compare_scope(old, a, new, b)['enumValues']}
        self.assertEqual((8, 0), (rows['Enabled']['old']['number'], rows['Enabled']['new']['number']))

    def test_empty_messages_stay_ambiguous_and_never_become_bindings(self):
        a, b = schema('message a {} message b {}'), schema('message x {} message y {}')
        groups = compare.structural_candidates(a, mapping(), b, mapping())['groups']
        self.assertEqual(1, len(groups))
        self.assertEqual('ambiguous', groups[0]['status'])
        self.assertFalse(groups[0]['usableAsSemanticBinding'])

    def test_anchors_can_find_a_unique_shape_but_cannot_prove_its_semantics(self):
        old = schema('message root { child value = 1; } message child { int32 a = 1; }')
        new = schema('message outer { detail value = 9; } message detail { int32 z = 8; }')
        a, b = mapping({'root': dict(name='Root')}), mapping({'outer': dict(name='Root')})
        group, = compare.structural_candidates(old, a, new, b)['groups']
        self.assertEqual(('unique_structural_candidate', ['child'], ['detail']), (group['status'], group['old'], group['new']))
        self.assertFalse(group['usableAsSemanticBinding'])

    def test_unprojected_fields_and_optional_presence_remain_visible(self):
        old = schema('message a { int32 v = 1; }')
        new = schema('message b { optional int32 n = 1; bytes opaque = 2; }')
        a = mapping({'a': dict(name='Value', fields={'v': 'Count'})})
        b = mapping({'b': dict(name='Value', fields={'n': 'Count'})})
        report = compare.compare_scope(old, a, new, b)
        self.assertEqual(['presence_or_repetition'], report['fields'][0]['changes'])
        self.assertEqual('opaque', report['types'][0]['newUnprojectedFields'][0]['name'])

    def test_legacy_dump_validation_accepts_presence_enrichment_but_rejects_bad_tags(self):
        maintained = schema('message a { optional int32 n = 1; }')
        raw = schema('message a { int32 n = 1; }')
        self.assertEqual(1, compare.validate_legacy_game(maintained, raw)['optionalPresenceEnrichments'])
        with self.assertRaisesRegex(ValueError, 'field structure differs'):
            compare.validate_legacy_game(maintained, schema('message a { int32 n = 2; }'))

    def test_invalid_or_duplicate_binding_is_rejected(self):
        s = schema('message a { int32 n = 1; int32 m = 2; }')
        with self.assertRaisesRegex(ValueError, 'Duplicate stable field'):
            compare.compare_scope(s, mapping({'a': dict(name='A', fields={'n': 'Count', 'm': 'Count'})}), s, mapping())
        with self.assertRaisesRegex(ValueError, 'mapped field'):
            compare.compare_scope(s, mapping({'a': dict(name='A', fields={'missing': 'Count'})}), s, mapping())


if __name__ == '__main__':
    unittest.main()
