#!/usr/bin/env python3
"""Export reviewed semantic correspondences, with separate structural review candidates.

Uses the maintained Remap-derived bindings; never assigns semantics by alias or tag.
Does not modify schemas, mappings, generated code, saves or the running server.
"""
import argparse
import csv
import hashlib
import importlib.util
import json
import re
from collections import Counter, defaultdict
from pathlib import Path

spec = importlib.util.spec_from_file_location('game_import', Path(__file__).with_name('import-game.py'))
game = importlib.util.module_from_spec(spec)
spec.loader.exec_module(game)

SCALARS = set('double float int32 int64 uint32 uint64 sint32 sint64 fixed32 fixed64 sfixed32 sfixed64 bool string bytes'.split())


def load_json(path):
    return json.loads(path.read_bytes(), object_pairs_hook=game.unique)


def load_schema(path):
    # Schema's parser accepts the Game namespace; the grammar is shared by Connection.
    text = re.sub(r'option csharp_namespace = "[^"]+";', '', path.read_text(encoding='utf-8-sig'))
    return game.Schema(text)


def identities(mapping, section):
    result = {}
    for alias, binding in mapping.get(section, {}).items():
        name = binding['name']
        if name in result:
            raise ValueError(f'Duplicate stable {section} identity: {name}')
        result[name] = (alias, binding)
    if section == 'messages':
        for role, binding in mapping.get('gameEnvelope', {}).items():
            name = '$envelope.' + role
            result[name] = (binding['alias'], dict(name=name, kind='envelope', fields=binding['fields']))
    return result


def semantic_fields(binding):
    result = {}
    for alias, member in binding.get('fields', {}).items():
        if member in result:
            raise ValueError(f'Duplicate stable field identity: {member}')
        result[member] = alias
    for union in binding.get('oneofs', {}).values():
        for alias, branch in union['cases'].items():
            member = union['member'] + ':' + branch['type'] + ':' + branch.get('member', '')
            if member in result:
                raise ValueError(f'Duplicate oneof identity: {member}')
            result[member] = alias
    if len(set(result.values())) != len(result):
        raise ValueError('A wire field has multiple semantic identities')
    return result


def field_info(schema, alias, field):
    fields = schema.messages[schema.resolve(alias, schema.messages)]
    matches = [f for f in fields if f['name'] == field]
    if len(matches) != 1:
        raise ValueError(f'Missing or duplicate mapped field: {alias}.{field}')
    return dict(matches[0], tag=int(matches[0]['tag']))


def typename(schema, name, anchors):
    if name.startswith('map<'):
        return 'map<' + ','.join(typename(schema, x.strip(), anchors) for x in name[4:-1].split(',')) + '>'
    if name in SCALARS:
        return name
    if name == 'Any' or name.endswith('.Any'):
        return 'google.protobuf.Any'
    resolved = schema.resolve(name, schema.messages | schema.enums)
    return anchors.get(game.wire_name(resolved), 'raw:' + resolved)


def compare_scope(old_schema, old_mapping, new_schema, new_mapping, type_only=None):
    anchors = []
    for mapping in (old_mapping, new_mapping):
        anchors.append({alias: section + ':' + name for section in ('messages', 'enums')
                        for name, (alias, _) in identities(mapping, section).items()})
    records, fields, values = [], [], []
    for section in ('messages', 'enums'):
        before, after = identities(old_mapping, section), identities(new_mapping, section)
        if section == 'messages':
            for name, identity in (type_only or {}).items():
                if name in after or name not in before or identity['alias'] in {alias for alias, _ in after.values()}:
                    raise ValueError(f'Conflicting reviewed type-only identity: {name}')
                if before[name][1].get('kind') != identity['kind']:
                    raise ValueError(f'Endpoint kind differs for type-only identity: {name}')
                body = new_schema.messages[new_schema.resolve(identity['alias'], new_schema.messages)]
                if len(body) != identity['expectedFieldCount'] or not identity['evidence']:
                    raise ValueError(f'Review the type-only schema or evidence: {name}')
                after[name] = (identity['alias'], dict(name=name, kind=identity['kind'], typeOnly=True))
        for name in sorted(before.keys() | after.keys()):
            old_alias, old = before.get(name, (None, {}))
            new_alias, new = after.get(name, (None, {}))
            paired = old_alias is not None and new_alias is not None
            status = 'reviewed_type_only' if new.get('typeOnly') else 'reviewed' if paired else 'not_bound_in_target' if old_alias else 'target_only_binding'
            record = dict(section=section, semantic=name, status=status,
                          oldAlias=old_alias, newAlias=new_alias,
                          oldAnyIdentity=old_mapping.get('wireAliases', {}).get(old_alias, old_alias),
                          newAnyIdentity=new_mapping.get('wireAliases', {}).get(new_alias, new_alias),
                          oldKind=old.get('kind'), newKind=new.get('kind'))
            if new.get('typeOnly'):
                record['typeOnlyReview'] = type_only[name]
                record['usableAsSemanticBinding'] = False
            if section == 'messages':
                record['oldPolicies'] = {k: old[k] for k in ('ignoredStableMembers', 'defaultOnAbsence', 'defaultOneofs') if old.get(k)}
                record['newPolicies'] = {k: new[k] for k in ('ignoredStableMembers', 'defaultOnAbsence', 'defaultOneofs') if new.get(k)}
                left, right = semantic_fields(old), semantic_fields(new)
                bound = []
                for member in sorted(left.keys() | right.keys()):
                    a = field_info(old_schema, old_alias, left[member]) if member in left else None
                    b = field_info(new_schema, new_alias, right[member]) if member in right else None
                    changes = []
                    if a and b:
                        for key, label in (('tag', 'tag'), ('label', 'presence_or_repetition'), ('attrs', 'attributes')):
                            if a[key] != b[key]:
                                changes.append(label)
                        if typename(old_schema, a['type'], anchors[0]) != typename(new_schema, b['type'], anchors[1]):
                            changes.append('type_or_unresolved_reference')
                        if bool(a['group']) != bool(b['group']):
                            changes.append('oneof_membership')
                        bound.append(member)
                    row = dict(semantic=name, member=member, old=a, new=b,
                               status='reviewed' if a and b else 'not_bound_in_target' if a else 'target_only_binding',
                               changes=changes)
                    fields.append(row)
                for key, schema, alias, binding in (('oldUnprojectedFields', old_schema, old_alias, old),
                                                     ('newUnprojectedFields', new_schema, new_alias, new)):
                    record[key] = [] if alias is None else [f for f in schema.messages[schema.resolve(alias, schema.messages)]
                                                            if f['name'] not in semantic_fields(binding).values()]
                record['pairedFields'] = len(bound)
            else:
                left = invert_values(old_schema, old_alias, old)
                right = invert_values(new_schema, new_alias, new)
                for member in sorted(left.keys() | right.keys()):
                    a, b = left.get(member), right.get(member)
                    values.append(dict(semantic=name, member=member, old=a, new=b,
                                       status='reviewed' if a and b else 'not_bound_in_target' if a else 'target_only_binding'))
            records.append(record)
    counts = Counter((r['section'], r['status']) for r in records)
    return dict(summary={section: {status: counts[section, status] for status in
                                 ('reviewed', 'reviewed_type_only', 'not_bound_in_target', 'target_only_binding')}
                         for section in ('messages', 'enums')},
                types=records, fields=fields, enumValues=values)


def invert_values(schema, alias, binding):
    if alias is None:
        return {}
    numbers = dict(schema.enums[schema.resolve(alias, schema.enums)])
    result = {}
    for wire, semantic in binding.get('values', {}).items():
        if semantic in result:
            raise ValueError(f'Duplicate semantic enum value: {alias}.{semantic}')
        result[semantic] = dict(name=wire, number=int(numbers[wire]))
    return result


def structural_candidates(old_schema, old_mapping, new_schema, new_mapping):
    """Strict graph-shape groups, exclusively for review. Even unique is not semantic proof.

    Field tags and aliases are deliberately excluded. Reviewed types are fixed
    semantic anchors; outgoing and incoming references refine unbound shapes.
    """
    schemas = (old_schema, new_schema)
    nodes, anchors = {}, {}
    for side, (schema, mapping) in enumerate(zip(schemas, (old_mapping, new_mapping))):
        for section in ('messages', 'enums'):
            declarations = getattr(schema, section)
            for name, body in declarations.items():
                nodes[side, section, name] = body
            for semantic, (alias, _) in identities(mapping, section).items():
                if semantic in identities((new_mapping, old_mapping)[side], section):
                    name = schema.resolve(alias, declarations)
                    anchors[side, section, name] = section + ':' + semantic
    colors = {key: anchors.get(key, key[1]) for key in nodes}
    def type_color(side, ty, current):
        if ty.startswith('map<'):
            return ['map'] + [type_color(side, x.strip(), current) for x in ty[4:-1].split(',')]
        if ty in SCALARS or ty == 'Any' or ty.endswith('.Any'):
            return 'google.protobuf.Any' if ty == 'Any' or ty.endswith('.Any') else ty
        schema = schemas[side]
        section = 'messages' if ty in schema.messages else 'enums' if ty in schema.enums else None
        if section is None:
            name = schema.resolve(ty, schema.messages | schema.enums)
            section = 'messages' if name in schema.messages else 'enums'
        else:
            name = ty
        return current[side, section, name]
    def references(schema, ty):
        if ty.startswith('map<'):
            return [n for x in ty[4:-1].split(',') for n in references(schema, x.strip())]
        if ty in SCALARS or ty == 'Any' or ty.endswith('.Any'):
            return []
        name = schema.resolve(ty, schema.messages | schema.enums)
        return [('messages' if name in schema.messages else 'enums', name)]
    def canonical(value):
        return json.dumps(value, sort_keys=True, separators=(',', ':'))
    partition = None
    for iteration in range(12):
        incoming = defaultdict(list)
        for (side, section, name), body in nodes.items():
            if section != 'messages':
                continue
            for field in body:
                for kind, ref in references(schemas[side], field['type']):
                    incoming[side, kind, ref].append((colors[side, section, name], field['label'], bool(field['group'])))
        signatures = {}
        for key, body in nodes.items():
            side, section, name = key
            if key in anchors:
                signatures[key] = 'anchor:' + anchors[key]
                continue
            if section == 'enums':
                shape = sorted(int(number) for _, number in body)
            else:
                plain, groups = [], defaultdict(list)
                for f in body:
                    shape_field = canonical([f['label'], f['attrs'], type_color(side, f['type'], colors)])
                    (groups[f['group']] if f['group'] else plain).append(shape_field)
                shape = [sorted(plain), sorted(canonical(sorted(x)) for x in groups.values())]
            signatures[key] = canonical([section, shape, sorted(incoming[key])])
        colors = {key: hashlib.sha256(value.encode()).hexdigest() for key, value in signatures.items()}
        groups = defaultdict(list)
        for key, color in colors.items():
            if key not in anchors:
                groups[color].append(key)
        next_partition = frozenset(frozenset(group) for group in groups.values())
        if partition == next_partition:
            break
        partition = next_partition
    result = []
    for color, group in sorted(groups.items()):
        left = sorted(name for side, _, name in group if side == 0)
        right = sorted(name for side, _, name in group if side == 1)
        result.append(dict(section=group[0][1], old=left, new=right,
                           status='unique_structural_candidate' if len(left) == len(right) == 1 else
                                  'ambiguous' if left and right else 'no_structural_candidate',
                           usableAsSemanticBinding=False))
    return dict(iterations=iteration + 1, groups=result)


def validate_legacy_game(canonical, raw):
    """The .11 raw dump fixed .10's getter-only HasX fields. Never use the stale .10 dump.

    Maintained inputs additionally restore optional presence. Verify every field's
    actual number/type/repetition against the .11 client extraction.
    """
    native = {game.wire_name(name): body for name, body in raw.messages.items()}
    optional = 0
    for name, fields in canonical.messages.items():
        extracted = {f['name']: f for f in native[game.wire_name(name)]}
        if set(extracted) != {f['name'] for f in fields}:
            raise ValueError(f'Legacy client field coverage differs: {name}')
        for field in fields:
            other = extracted[field['name']]
            if (field['tag'] != other['tag'] or
                    typename(canonical, field['type'], {}) != typename(raw, other['type'], {}) or
                    (field['label'] == 'repeated') != (other['label'] == 'repeated')):
                raise ValueError(f'Legacy client field structure differs: {name}.{field["name"]}')
            optional += field['label'] == 'optional' and other['label'] == ''
    raw_enums = {game.wire_name(name): body for name, body in raw.enums.items()}
    for name, values in canonical.enums.items():
        if values != raw_enums[game.wire_name(name)]:
            raise ValueError(f'Legacy client enum differs: {name}')
    return dict(messages=len(canonical.messages), enums=len(canonical.enums),
                optionalPresenceEnrichments=optional, fieldNumbersTypesAndRepetitionVerified=True)


def build_report(root):
    reviews_path = root / 'Jondo.Unity.Protocol.Game.Wire/Import/reviewed-type-identities.json'
    reviews = load_json(reviews_path)
    if (reviews['oldClient'], reviews['newClient']) != ('3.6.10.11', '3.8.2.5'):
        raise ValueError('Reviewed type identities belong to a different profile pair')
    result = dict(oldClient='3.6.10.11', newClient='3.8.2.5',
                  basis='Maintained Remap-derived semantic bindings plus explicit native/live-client-reviewed additions; not alias/tag similarity',
                  structuralCandidatesAreReviewed=False, inputs={}, protocols={})
    result['inputs'][reviews_path.relative_to(root).as_posix()] = hashlib.sha256(reviews_path.read_bytes()).hexdigest()
    native_review_path = reviews_path.with_name('reviewed-candidate-bindings.json')
    native_reviews = load_json(native_review_path)['messages']
    result['inputs'][native_review_path.relative_to(root).as_posix()] = hashlib.sha256(native_review_path.read_bytes()).hexdigest()
    for scope, version in (('game', '3.6.10.10'), ('connection', '3.6.10.11')):
        project = root / f'Jondo.Unity.Protocol.{scope.title()}.Wire'
        paths = [project / 'Schemas' / f'{scope}-{version}.proto',
                 project / 'Mappings' / f'{scope}-{version}.json',
                 project / 'Profiles/3.8.2.5' / f'{scope}.proto',
                 project / 'Profiles/3.8.2.5' / f'{scope}.json']
        for path in paths:
            result['inputs'][path.relative_to(root).as_posix()] = hashlib.sha256(path.read_bytes()).hexdigest()
        old_schema, old_mapping, new_schema, new_mapping = load_schema(paths[0]), load_json(paths[1]), load_schema(paths[2]), load_json(paths[3])
        report = compare_scope(old_schema, old_mapping, new_schema, new_mapping, reviews[scope])
        if scope == 'game':
            for entry in native_reviews:
                row = next(r for r in report['types'] if r['section'] == 'messages' and r['semantic'] == entry['name'])
                if (row['oldAlias'], row['newAlias']) != (entry['oldAlias'], entry['newAlias']):
                    raise ValueError(f'Native review alias mismatch: {entry["name"]}')
                row['nativeReview'] = entry
        candidate_mapping = dict(new_mapping, messages=dict(new_mapping['messages']))
        for name, identity in reviews[scope].items():
            candidate_mapping['messages'][identity['alias']] = dict(name=name)
        report['structuralReview'] = structural_candidates(old_schema, old_mapping, new_schema, candidate_mapping)
        report['wireDeclarations'] = {side: dict(messages=len(schema.messages), enums=len(schema.enums))
                                      for side, schema in (('old', old_schema), ('new', new_schema))}
        report['unboundWireTypes'] = {side: {section: len(getattr(schema, section)) - len(identities(mapping, section))
                                            for section in ('messages', 'enums')}
                                     for side, schema, mapping in (('old', old_schema, old_mapping), ('new', new_schema, new_mapping))}
        result['protocols'][scope] = report
        if scope == 'game':
            native = root / 'datos/protocolo_3.6.10.11.proto'
            result['inputs'][native.relative_to(root).as_posix()] = hashlib.sha256(native.read_bytes()).hexdigest()
            result['legacyGameValidation'] = validate_legacy_game(old_schema, load_schema(native))
    return result


def write_report(report, destination):
    destination.mkdir(parents=True, exist_ok=True)
    (destination / 'correspondance.json').write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    tables = {
        'messages.tsv': (['protocol', 'semantic', 'status', 'oldAlias', 'newAlias', 'oldAnyIdentity', 'newAnyIdentity', 'oldKind', 'newKind'], []),
        'champs.tsv': (['protocol', 'semantic', 'member', 'status', 'oldName', 'oldTag', 'oldType', 'oldLabel', 'oldOneof', 'newName', 'newTag', 'newType', 'newLabel', 'newOneof', 'changes'], []),
        'enums.tsv': (['protocol', 'semantic', 'member', 'status', 'oldEnum', 'oldName', 'oldNumber', 'newEnum', 'newName', 'newNumber'], []),
        'a-revoir.tsv': (['protocol', 'section', 'status', 'oldAliases', 'newAliases', 'usableAsSemanticBinding'], []),
    }
    lines = ['CORRESPONDANCE 3.6.10.11 -> 3.8.2.5', '',
             'Sources : profils Remap maintenus et ajouts verifies par lectures natives ou essais client traces.',
             'Les tags ne servent pas a deviner le sens.',
             'Game 3.6.10.11 utilise le profil canonique 3.6.10.10 ; tous ses champs ont ete verifies',
             'contre datos/protocolo_3.6.10.11.proto (le vieux dump .10 contient des champs HasX parasites).', '',
             'messages.tsv : types et enveloppes ; champs.tsv : membres et branches de oneof ;',
             'enums.tsv : valeurs semantiques et numeros ; correspondance.json : detail integral et politiques.',
             'a-revoir.tsv : groupes de candidats bruts, sans validation semantique.',
             'Les candidats structurels du JSON restent a examiner, meme lorsqu\'ils sont uniques.',
             'not_bound_in_target signifie non lie dans le profil cible, pas preuve de suppression.',
             'reviewed_type_only identifie le type mais laisse ses champs non resolus ; aucun dispatch possible.',
             'Les candidats encore bruts ne modifient aucun binding ni handler automatiquement.',
             'Les preuves des ajouts confirmes figurent dans nativeReview ; voir ../Revue-97-candidats et ../Tests-Jeu-20261212.', '']
    for scope, data in report['protocols'].items():
        lines += [scope.upper() + ' : ' + json.dumps(data['summary'], ensure_ascii=False), '']
        lines += ['Types bruts sans liaison maintenue : ' + json.dumps(data['unboundWireTypes']), '']
        aliases = {r['semantic']: r for r in data['types']}
        for r in data['types']:
            if r['section'] == 'messages':
                tables['messages.tsv'][1].append(dict(protocol=scope, **{key: r.get(key) for key in tables['messages.tsv'][0][1:]}))
            if r['status'] != 'reviewed':
                lines.append(r['status'] + ' : ' + r['semantic'])
        for r in data['fields']:
            row = dict(protocol=scope, semantic=r['semantic'], member=r['member'], status=r['status'], changes=','.join(r['changes']))
            for side in ('old', 'new'):
                for field, column in (('name', 'Name'), ('tag', 'Tag'), ('type', 'Type'), ('label', 'Label'), ('group', 'Oneof')):
                    row[side + column] = (r[side] or {}).get(field)
            tables['champs.tsv'][1].append(row)
        for r in data['enumValues']:
            row = dict(protocol=scope, semantic=r['semantic'], member=r['member'], status=r['status'])
            for side in ('old', 'new'):
                row[side + 'Enum'] = aliases[r['semantic']][side + 'Alias']
                row[side + 'Name'] = (r[side] or {}).get('name')
                row[side + 'Number'] = (r[side] or {}).get('number')
            tables['enums.tsv'][1].append(row)
        for r in data['structuralReview']['groups']:
            tables['a-revoir.tsv'][1].append(dict(protocol=scope, section=r['section'], status=r['status'],
                                                 oldAliases=','.join(r['old']), newAliases=','.join(r['new']),
                                                 usableAsSemanticBinding=False))
        lines += ['Champs communs : ' + str(sum(r['status'] == 'reviewed' for r in data['fields'])),
                  'Candidats structurels : ' + str(dict(Counter(r['status'] for r in data['structuralReview']['groups']))), '']
    for filename, (columns, rows) in tables.items():
        with (destination / filename).open('w', encoding='utf-8', newline='') as stream:
            writer = csv.DictWriter(stream, fieldnames=columns, delimiter='\t', lineterminator='\n')
            writer.writeheader()
            writer.writerows(rows)
    (destination / 'LIRE-MOI.txt').write_text('\n'.join(lines) + '\n', encoding='utf-8')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    try:
        report = build_report(args.root.resolve())
        write_report(report, args.output.resolve())
        print(json.dumps({scope: data['summary'] for scope, data in report['protocols'].items()}, indent=2))
    except (OSError, KeyError, ValueError) as error:
        parser.exit(1, f'Profile comparison error: {error}\n')
