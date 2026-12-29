#!/usr/bin/env python3
"""Retarget maintained C# bindings by joining two reviewed reports on semantic identity."""
import argparse
import copy
import hashlib
import importlib.util
import json
from pathlib import Path

spec = importlib.util.spec_from_file_location('game_import', Path(__file__).with_name('import-game.py'))
game = importlib.util.module_from_spec(spec)
spec.loader.exec_module(game)

REMAP_BUILD = '18-11-2026'
DECEMBER = '08-12-2026'
PROFILES = {REMAP_BUILD: '3.8.1.2', DECEMBER: '3.8.2.5'}


def reviewed_candidates():
    review = read_json(Path(__file__).with_name('reviewed-candidate-bindings.json'))
    if (review['sourceProfile'], review['targetProfile']) != ('3.6.10.10', '3.8.2.5'):
        raise ValueError('Native-reviewed candidates belong to a different profile pair')
    return review['messages']


def apply_reviewed_candidates(output, schema, canonical, bridges):
    """Overlay native-reviewed additions absent from the upstream Remap report."""
    for bridge in bridges:
        source = canonical['messages'][bridge['oldAlias']]
        if source['name'] != bridge['name'] or set(source.get('fields', {})) != set(bridge['fields']):
            raise ValueError(f'Review the canonical candidate binding: {bridge["name"]}')
        alias = bridge['newAlias']
        fields = {f['name'] for f in schema.messages[schema.resolve(alias, schema.messages)]}
        if not set(bridge['fields'].values()) <= fields:
            raise ValueError(f'Review the target candidate fields: {bridge["name"]}')
        if alias in output['messages']:
            raise ValueError(f'Target candidate alias is already bound: {alias}')
        binding = copy.deepcopy(source)
        binding['fields'] = {bridge['fields'][field]: member for field, member in source['fields'].items()}
        output['messages'][alias] = binding
    return output


def read_json(path):
    return json.loads(path.read_bytes(), object_pairs_hook=game.unique)


def index(entries, key):
    result = {}
    for alias, entry in entries.items():
        identity = key(alias, entry)
        if identity in result:
            raise ValueError(f'Ambiguous reviewed identity: {identity}')
        result[identity] = (alias, entry)
    return result


def invert(fields):
    return {name: alias for name, (alias, _) in index(fields, lambda _, name: name).items()}


def binding_contract(mapping):
    """The generator treats missing and empty field/case/policy collections identically."""
    empty = {'fields': {}, 'oneofs': {}, 'defaultOneofs': {}, 'ignoredStableMembers': [], 'defaultOnAbsence': []}
    return {**mapping, 'messages': {alias: {k: v for k, v in entry.items() if k not in empty or v != empty[k]}
                                    for alias, entry in mapping['messages'].items()}}


def missing_roles(before, after, allowed, name):
    for role in allowed:
        if role not in before.values() or role in after:
            raise ValueError(f'Review omission of {name}.{role}')
    return set(allowed)


def retarget(local, donor, target, schema, policy=None):
    policy = policy or {}
    game.check_keys(policy, ('supplement', 'supplementFields', 'absentTypes', 'endpoints', 'absentFields', 'addedFields',
                             'scalarMembers', 'ignoreMembers', 'absentValues', 'addedValues', 'addedMessages', 'addedRequests',
                             'addedResponses', 'addedCases', 'corrections', 'typeOnly', 'correlatedResponses', 'localBindings'))
    candidate_names = {entry['name'] for entry in reviewed_candidates()} if 'gameEnvelope' in local else set()
    output = copy.deepcopy(local)
    type_only = {}
    for section in ('messages', 'enums'):
        old = index(donor[section], lambda alias, _: game.wire_name(alias))
        new = index(target[section], lambda _, entry: entry['name'])
        output[section] = {}
        for alias, original in local[section].items():
            name = original['name']
            # Native-reviewed additions without a published donor are overlaid for December.
            if alias not in donor[section] and name in candidate_names:
                continue
            _, before = old[alias]
            identity = before['name']
            if name in policy.get('absentTypes', []):
                if identity in new:
                    raise ValueError(f'Review the omission of newly resolved {name}')
                continue
            endpoint = policy.get('endpoints', {}).get(name)
            if endpoint:
                if identity in new or before.get('kind') != endpoint[0] or original.get('kind') != endpoint[0]:
                    raise ValueError(f'Review endpoint transition for {name}')
                identity = endpoint[1]
            if identity not in new:
                raise ValueError(f'No reviewed target for {identity}')
            dest, after = new[identity]
            dest = game.wire_name(dest)
            binding = copy.deepcopy(original)
            if section == 'enums':
                values = invert(after['values'])
                absent = missing_roles(before['values'], values, policy.get('absentValues', {}).get(name, []), name)
                binding['values'] = {values[before['values'][f]]: member for f, member in original['values'].items()
                                     if before['values'][f] not in absent}
                for role in policy.get('addedValues', {}).get(name, []):
                    if values[role] in binding['values']:
                        raise ValueError(f'Enum value already bound: {name}.{role}')
                    binding['values'][values[role]] = role
            else:
                expected_kind = endpoint[2] if endpoint else before.get('kind')
                if expected_kind != after.get('kind'):
                    raise ValueError(f'Endpoint kind changed for {name}')
                if endpoint:
                    binding.update(name=identity, kind=expected_kind)
                elif original.get('kind') != expected_kind and not (
                    expected_kind == 'event' and original.get('kind') == 'response' and
                    policy.get('correlatedResponses', {}).get(identity) == name
                ):
                    raise ValueError(f'Unreviewed local endpoint kind for {name}')
                if name in policy.get('typeOnly', []):
                    if after['fields'] or after.get('oneofs'):
                        raise ValueError(f'Review newly resolved fields of {name}')
                    type_only[dest] = expected_kind
                    continue
                roles = before['fields']
                fields = invert(after['fields'])
                absent = missing_roles(roles, fields, policy.get('absentFields', {}).get(name, []), name)
                def rename(f):
                    role = roles.get(f)
                    if role not in fields:
                        raise ValueError(f'No reviewed target field for {name}.{role or f}')
                    return fields[role]
                wire_fields = {f['name']: f for f in schema.messages[schema.resolve(dest, schema.messages)]}
                binding['fields'] = {}
                for field, member in original.get('fields', {}).items():
                    if roles[field] in absent:
                        continue
                    dest_field = rename(field)
                    scalar = policy.get('scalarMembers', {}).get(name, {}).get(roles[field])
                    if scalar:
                        if wire_fields[dest_field]['type'] != scalar[0]:
                            raise ValueError(f'Review the scalar policy for {name}.{member}')
                        member = scalar[1]
                        if member is None:
                            continue
                    binding['fields'][dest_field] = member
                for role, member in policy.get('addedFields', {}).get(name, {}).items():
                    if fields[role] in binding['fields'] or member in binding['fields'].values():
                        raise ValueError(f'Field already bound: {name}.{member}')
                    binding['fields'][fields[role]] = member
                    if member in binding.get('ignoredStableMembers', []):
                        binding['ignoredStableMembers'].remove(member)
                for member in policy.get('ignoreMembers', {}).get(name, []):
                    binding.setdefault('ignoredStableMembers', []).append(member)
                if 'defaultOnAbsence' in original:
                    binding['defaultOnAbsence'] = [rename(f) for f in original['defaultOnAbsence']]
                if original.get('defaultOneofs'):
                    raise ValueError(f'Review the default oneof anchors for {name}')
                if 'oneofs' in original:
                    binding['oneofs'] = {}
                    for union in original['oneofs'].values():
                        cases = {rename(f): case for f, case in union['cases'].items() if roles[f] not in absent}
                        for role, case in policy.get('addedCases', {}).get(name, {}).get(union['member'], {}).items():
                            if fields[role] in cases or case in cases.values():
                                raise ValueError(f'Case already bound: {name}.{role}')
                            cases[fields[role]] = case
                        groups = {wire_fields[f]['group'] for f in cases}
                        if len(groups) != 1 or None in groups or groups & binding['oneofs'].keys():
                            raise ValueError(f'Cannot identify target oneof for {name}.{union["member"]}')
                        binding['oneofs'][groups.pop()] = {**union, 'cases': cases}
            if dest in output[section]:
                raise ValueError(f'Duplicate target wire identity for {name}: {dest}')
            output[section][dest] = binding
    if 'gameEnvelope' in local:
        target_messages = index(target['messages'], lambda _, entry: entry['name'])
        for name in policy.get('addedRequests', []):
            alias, entry = target_messages[name]
            wire = game.wire_name(alias)
            if wire in output['messages'] or entry.get('kind') != 'request' or entry.get('fields') or entry.get('oneofs'):
                raise ValueError(f'Review added empty request {name}')
            output['messages'][wire] = {'name': name, 'kind': 'request'}
        for additions, kind in [('addedMessages', None), ('addedResponses', 'response')]:
            for name in policy.get(additions, []):
                alias, entry = target_messages[name]
                wire = game.wire_name(alias)
                if wire in output['messages'] or entry.get('kind') != kind:
                    raise ValueError(f'Review added {kind or "common message"} {name}')
                binding = {'name': game.local_name(name)}
                if kind:
                    binding['kind'] = kind
                game.merge_fields(schema, wire, entry, binding)
                output['messages'][wire] = binding
        # Target-only contracts have no donor. Only an explicitly skipped, fieldless
        # endpoint of the same kind may share an alias with the published report.
        additions = policy.get('localBindings', {})
        game.check_keys(additions, ('messages', 'enums'))
        for section, entries in additions.items():
            published = {game.wire_name(alias) for alias in target[section]}
            names = {entry['name'] for table in (output, target) for entry in table[section].values()}
            for alias, entry in entries.items():
                replacement = section == 'messages' and alias in type_only and type_only[alias] == entry.get('kind')
                if alias in output[section] or entry['name'] in names or (alias in published and not replacement):
                    raise ValueError(f'Review local binding for {alias}: {entry["name"]}')
                output[section][alias] = entry
                names.add(entry['name'])
        output['gameEnvelope'] = {
            entry['name']: {'alias': game.wire_name(alias), 'fields': entry['fields']}
            for alias, entry in target['messages'].items() if entry.get('kind') == 'envelope'
        }
        output.pop('wireAliases', None)
        output = game.normalize_mapping(schema, output)
    return output


def published_reader(remap, build):
    out = remap / 'out' / build
    manifest = read_json(out / 'manifest.json')
    if manifest['version'] != build:
        raise ValueError(f'Expected remap manifest for {build}')

    def published(path, stage):
        identity = path.relative_to(remap).as_posix()
        record = manifest['stages'][stage]
        data = path.read_bytes()
        if (record['status'] != 'complete' or identity not in record['outputs'] or
                hashlib.sha256(data).hexdigest() != manifest['identities'][identity]['sha256']):
            raise ValueError(f'Missing, incomplete or stale remap artifact: {identity}')
        return data

    return published


def import_target(remap, root, build=REMAP_BUILD, selected_scope=None):
    out = remap / 'out' / build
    published = published_reader(remap, build)
    policies = read_json(Path(__file__).with_name('retarget-policy.json'))
    files = {}
    for scope, version, report in [('game', '3.6.10.10', 'mapping'),
                                   ('connection', '3.6.10.11', 'connection-mapping')]:
        if selected_scope and scope != selected_scope:
            continue
        project = root / f'Jondo.Unity.Protocol.{scope.title()}.Wire'
        dest = project / 'Profiles' / PROFILES[build]
        schema = game.Schema(published(out / 'graph' / f'{scope}.proto', 'graph').decode('utf-8'))
        if scope == 'connection':
            schema.imports.remove('"google/protobuf/any.proto"')
        policy = policies.get('shared', {}).get(scope, {}) | policies[build].get(scope, {})
        if build == DECEMBER:
            local = read_json(project / 'Profiles' / PROFILES[REMAP_BUILD] / f'{scope}.json')
            donor_path = remap / 'out' / REMAP_BUILD / 'reports' / f'{report}.json'
            donor = json.loads(published_reader(remap, REMAP_BUILD)(donor_path, report), object_pairs_hook=game.unique)
            donor = game.with_supplement(donor, policies[REMAP_BUILD].get(scope, {}))
        else:
            local = read_json(project / 'Mappings' / f'{scope}-{version}.json')
            donor = read_json(remap / 'data/bootstrap' / f'{scope}-11-08-2026.json')
            donor = game.with_supplement(donor, policies.get('11-08-2026', {}).get(scope, {}))
        target = json.loads(published(out / 'reports' / f'{report}.json', report), object_pairs_hook=game.unique)
        bindings = retarget(local, donor, game.with_supplement(target, policy), schema, policy)
        if scope == 'game' and build == DECEMBER:
            canonical = read_json(project / 'Mappings' / 'game-3.6.10.10.json')
            bridges = reviewed_candidates()
            for bridge in bridges:
                alias = bridge['newAlias']
                if alias in bindings['messages']:
                    expected = apply_reviewed_candidates({'messages': {}}, schema, canonical, [bridge])
                    if binding_contract(expected)['messages'][alias] != binding_contract(bindings)['messages'][alias]:
                        raise ValueError(f'Review the upstream candidate binding: {alias}')
            bindings = apply_reviewed_candidates(bindings, schema, canonical,
                                                  [b for b in bridges if b['newAlias'] not in bindings['messages']])
            bindings = game.normalize_mapping(schema, bindings)

        files[dest / f'{scope}.proto'] = schema.normalized(f'Jondo.Unity.Protocol.{scope.title()}.Wire.Messages')
        path = dest / f'{scope}.json'
        if not path.exists() or binding_contract(read_json(path)) != binding_contract(bindings):
            files[path] = json.dumps(bindings, indent=2) + '\n'

    for path, contents in files.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(contents, encoding='utf-8', newline='\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--remap', type=Path, required=True, help='Remap checkout with the reviewed exports')
    parser.add_argument('--build', choices=PROFILES, required=True)
    parser.add_argument('--scope', choices=('game', 'connection'), help='Import only this published protocol (default: both)')
    args = parser.parse_args()
    try:
        import_target(args.remap, Path(__file__).resolve().parents[2], args.build, args.scope)
    except (OSError, KeyError, ValueError) as ex:
        parser.exit(1, f'Remap retarget error: {ex}\n')
