#!/usr/bin/env python3
"""Retarget Jondo's maintained bindings to a manifest-verified Remap export."""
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
CLIENT_VERSION = '3.8.1.2'
DECEMBER = '08-12-2026'
# These types are absent from the target export. Never carry an old alias forward.
OMIT_MESSAGES = {
    'TagStoragesRefreshEvent', 'TagStorageData', 'TagObjectData', 'TagInformation',
    'ConfigurationEvent', 'GuildConfiguration', 'GuildContributionConfiguration', 'GuildActivityConfiguration',
}
OMIT_ENUMS = {'SubEntityBindingPointCategory', 'CharacterBreed'}
OMIT_ENUM_VALUES = {('ObjectError', 'CannotDropNoPlace')}
# The target fields are int32. There is no reviewed target value table yet.
UNMAPPED_MEMBERS = {'SubEntityInformation': 'BindingPointCategory', 'CharacterSummary': 'Breed'}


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


def retarget(local, donor, target, schema, build=REMAP_BUILD):
    output = copy.deepcopy(local)
    is_game = 'gameEnvelope' in local
    candidate_names = {entry['name'] for entry in reviewed_candidates()} if is_game else set()
    for section, excluded in [('messages', OMIT_MESSAGES), ('enums', OMIT_ENUMS)]:
        old = index(donor[section], lambda alias, _: game.wire_name(alias))
        new = index(target[section], lambda _, entry: entry['name'])
        output[section] = {}
        for alias, original in local[section].items():
            name = original['name']
            # These additions were verified in the Windows clients after the
            # published export. They have no reviewed November donor identity.
            if name in candidate_names:
                continue
            _, before = old[alias]
            if build == REMAP_BUILD and name in excluded:
                if before['name'] in new:
                    raise ValueError(f'Review the omission of newly resolved {name}')
                continue
            dest, after = new[before['name']]
            dest = game.wire_name(dest)
            binding = copy.deepcopy(original)
            if section == 'enums':
                values = invert(after['values'])
                binding['values'] = {}
                for field, member in original['values'].items():
                    semantic = before['values'][field]
                    if build == REMAP_BUILD and (name, member) in OMIT_ENUM_VALUES:
                        if semantic in values:
                            raise ValueError(f'Review the omission of newly resolved {name}.{member}')
                        continue
                    binding['values'][values[semantic]] = member
            else:
                # Local correlated-response overrides are already present in the maintained profile.
                if before.get('kind') != after.get('kind') or (build == REMAP_BUILD and before.get('kind') != original.get('kind')):
                    raise ValueError(f'Endpoint kind changed for {name}')
                fields = invert(after['fields'])
                if build == DECEMBER and name == 'ExchangeObjectModifyPricedRequest':
                    if fields:
                        raise ValueError(f'Review newly resolved repricing fields: {fields}')
                    continue  # Raw-only. A partially constructed request must never change a listing.
                rename = lambda f: fields[before['fields'][f]]
                wire_fields = {f['name']: f for f in schema.messages[schema.resolve(dest, schema.messages)]}
                binding['fields'] = {}
                for field, member in original.get('fields', {}).items():
                    if build == DECEMBER and (name, member) == ('CharacterPresetSetResponse', 'PresetInfo') and 'preset_info' not in fields:
                        binding.setdefault('ignoredStableMembers', []).append(member)
                        continue
                    # Locally reviewed for August only. The November export is type-only.
                    if (name, member) == ('OutfitAuraChangedEvent', 'AuraEmoteId') and not after['fields']:
                        binding.setdefault('ignoredStableMembers', []).append(member)
                        continue
                    dest_field = rename(field)
                    if build == REMAP_BUILD and UNMAPPED_MEMBERS.get(name) == member:
                        if wire_fields[dest_field]['type'] != 'int32':
                            raise ValueError(f'Review the scalar policy for {name}.{member}')
                        binding.setdefault('ignoredStableMembers', []).append(member)
                    else:
                        binding['fields'][dest_field] = member
                if build == DECEMBER and name == 'ChoiceSelectedRequest':
                    binding['fields'][fields['position']] = 'Position'
                    binding['ignoredStableMembers'].remove('Position')
                if 'defaultOnAbsence' in original:
                    binding['defaultOnAbsence'] = [rename(f) for f in original['defaultOnAbsence']]
                if original.get('defaultOneofs'):
                    raise ValueError(f'Review the default oneof anchors for {name}')
                if 'oneofs' in original:
                    binding['oneofs'] = {}
                    for union in original['oneofs'].values():
                        cases = {rename(f): case for f, case in union['cases'].items()}
                        groups = {wire_fields[f]['group'] for f in cases}
                        if len(groups) != 1 or None in groups or groups & binding['oneofs'].keys():
                            raise ValueError(f'Cannot identify target oneof for {name}.{union["member"]}')
                        binding['oneofs'][groups.pop()] = {**union, 'cases': cases}
            if dest in output[section]:
                raise ValueError(f'Duplicate target wire identity for {name}: {dest}')
            output[section][dest] = binding
    if is_game:
        target_messages = index(target['messages'], lambda _, entry: entry['name'])
        extra_messages = ('FightEffectTrigger', 'FightEffectTriggerDetails') if build == REMAP_BUILD else ()
        for name in extra_messages:
            alias, entry = target_messages[name]
            output['messages'][game.wire_name(alias)] = {
                'name': name,
                'fields': {field: ''.join(part.title() for part in member.split('_'))
                           for field, member in entry['fields'].items()},
            }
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


def import_target(remap, root, build=REMAP_BUILD):
    out = remap / 'out' / build
    published = published_reader(remap, build)
    if build == DECEMBER:
        donor_report = published_reader(remap, REMAP_BUILD)

    files = {}
    for scope, version, report in [('game', '3.6.10.10', 'mapping'),
                                   ('connection', '3.6.10.11', 'connection-mapping')]:
        cap = scope.title()
        project = root / f'Jondo.Unity.Protocol.{cap}.Wire'
        dest = project / 'Profiles' / ('3.8.2.5' if build == DECEMBER else CLIENT_VERSION)
        schema = game.Schema(published(out / 'graph' / f'{scope}.proto', 'graph').decode('utf-8'))
        if scope == 'connection':
            schema.imports.remove('"google/protobuf/any.proto"')  # The connection schema has no Any fields.
        if build == DECEMBER:
            local = read_json(project / 'Profiles' / CLIENT_VERSION / f'{scope}.json')
            donor_path = remap / 'out' / REMAP_BUILD / 'reports' / f'{report}.json'
            donor = json.loads(donor_report(donor_path, report), object_pairs_hook=game.unique)
        else:
            local = read_json(project / 'Mappings' / f'{scope}-{version}.json')
            donor = read_json(remap / 'data/bootstrap' / f'{scope}-11-08-2026.json')
        bindings = retarget(local, donor,
                            json.loads(published(out / 'reports' / f'{report}.json', report),
                                        object_pairs_hook=game.unique), schema, build)
        if scope == 'game' and build == DECEMBER:
            canonical = read_json(project / 'Mappings' / 'game-3.6.10.10.json')
            bindings = apply_reviewed_candidates(bindings, schema, canonical, reviewed_candidates())
            # Native CharacterCreation -> dgb/dgg -> ers.hlt/gtw -> llk.ctlw:
            # the selected draconic lineage is optional tag 2 (gfop), not raw tag 3.
            modeling = next(value for value in bindings['messages'].values()
                            if value['name'] == 'CharacterRemodelingInformation')
            modeling['ignoredStableMembers'] = [member for member in modeling.get('ignoredStableMembers', [])
                                                if member != 'LineageId']
            modeling['fields']['gfop'] = 'LineageId'
            # Native eud.zsa/lxp, gl.ncy and PlayerSpellUi -> ggx.bksn (December).
            bindings['messages'].update({
                'kwe': dict(name='CharacterLineagesEvent', kind='event',
                            fields=dict(gdmq='Lineages', gdmr='CurrentLineageId')),
                'kwc': dict(name='CharacterLineage',
                            fields=dict(gdmj='Experience', gdmk='ExperienceBonusPercent', gdmm='Level')),
                'lzi': dict(name='CharacterLineageSetRequest', kind='request', fields=dict(ghyn='LineageId')),
            })
            bindings = game.normalize_mapping(schema, bindings)
        files[dest / f'{scope}.proto'] = schema.normalized(f'Jondo.Unity.Protocol.{cap}.Wire.Messages')
        files[dest / f'{scope}.json'] = json.dumps(bindings, indent=2) + '\n'

    for path, contents in files.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(contents, encoding='utf-8', newline='\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--remap', type=Path, required=True, help='Remap checkout with the reviewed exports')
    parser.add_argument('--build', choices=[REMAP_BUILD, DECEMBER], required=True)
    args = parser.parse_args()
    try:
        import_target(args.remap, Path(__file__).resolve().parents[2], args.build)
    except (OSError, KeyError, ValueError) as ex:
        parser.exit(1, f'Remap retarget error: {ex}\n')
