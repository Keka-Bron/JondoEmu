#!/usr/bin/env python3
"""Import one Game profile from JondoEmu bindings or a reviewed Remap export.

This maintenance command is independent of normal MSBuild generation. Stable
C# models remain maintained source; the subsequent build validates their types.
"""
import argparse
import copy
import json
import re
from pathlib import Path


def wire_name(name):
    alias = name.split('.')[-1]
    keywords = set('abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while'.split())
    return alias + '_' if alias in keywords else alias


def unique(pairs):
    result, seen = {}, set()
    for key, value in pairs:
        if key.casefold() in seen:
            raise ValueError(f'Duplicate mapping key: {key}')
        seen.add(key.casefold())
        result[key] = value
    return result


class Schema:
    """The schema subset used by Game: messages, enums, maps, oneofs and presence.

    Dotted declarations are flattened with collision checks. Unsupported syntax
    is rejected rather than silently discarded. Field attributes are retained.
    """
    def __init__(self, text):
        text = re.sub(r'//[^\n]*', '', text)
        self.tokens = re.findall(r'"[^"\n]*"|[A-Za-z_][\w.]*|-?\d+|[^\s]', text)
        self.i = 0
        self.messages, self.enums = {}, {}
        self.imports = []
        self.package = ''
        while self.i < len(self.tokens):
            token = self.take()
            if token == 'syntax':
                self.expect('=')
                self.expect('"proto3"')
                self.expect(';')
            elif token == 'package':
                self.package = self.take()
                self.expect(';')
            elif token == 'option':
                self.expect('csharp_namespace')
                self.expect('=')
                self.expect('"Jondo.Unity.Protocol.Game.Wire.Messages"')
                self.expect(';')
            elif token == 'import':
                self.imports.append(self.take())
                self.expect(';')
            elif token in ('message', 'enum'):
                self.declaration(token)
            else:
                raise ValueError(f'Unsupported schema token {token}')

    def take(self):
        if self.i == len(self.tokens):
            raise ValueError('Unexpected end of schema')
        value = self.tokens[self.i]
        self.i += 1
        return value

    def expect(self, value):
        actual = self.take()
        if actual != value:
            raise ValueError(f'Expected {value}, got {actual}')

    def declaration(self, kind, parent=''):
        name = self.take()
        if parent and '.' not in name:
            name = parent + '.' + name
        self.expect('{')
        if name in self.messages or name in self.enums:
            raise ValueError(f'Duplicate declaration {name}')
        fields = (self.messages if kind == 'message' else self.enums)[name] = []
        while True:
            token = self.take()
            if token == '}':
                break
            if token in ('message', 'enum'):
                self.declaration(token, name)
            elif token == 'oneof':
                group = self.take()
                self.expect('{')
                while True:
                    token = self.take()
                    if token == '}':
                        break
                    fields.append(self.field(token, group))
            elif kind == 'enum':
                self.expect('=')
                fields.append((token, self.take()))
                self.expect(';')
            else:
                fields.append(self.field(token, None))

    def field(self, token, group):
        label = token if token in ('optional', 'repeated') else ''
        ty = self.take() if label else token
        if ty == 'map':
            self.expect('<')
            key = self.take()
            self.expect(',')
            value = self.take()
            self.expect('>')
            ty = f'map<{key}, {value}>'
        name = self.take()
        self.expect('=')
        tag = self.take()
        attrs = []
        while True:
            token = self.take()
            if token == ';':
                break
            attrs.append(token)
        return dict(name=name, type=ty, label=label, tag=tag, attrs=' '.join(attrs), group=group)

    def resolve(self, alias, declarations):
        alias = alias.lstrip('.')
        if self.package and alias.startswith(self.package + '.'):
            alias = alias[len(self.package) + 1:]
        if alias in declarations:
            return alias
        matches = [name for name in declarations if wire_name(name) == alias]
        if len(matches) != 1:
            raise ValueError(f'Unknown or ambiguous wire type: {alias}')
        return matches[0]

    def normalized(self, csharp_namespace='Jondo.Unity.Protocol.Game.Wire.Messages'):
        declarations = self.messages | self.enums
        aliases = {name: wire_name(name) for name in declarations}
        if len(set(aliases.values())) != len(aliases):
            raise ValueError('Flat protobuf name collision')
        def typename(name):
            if name in ('google.protobuf.wellknowntypes.Any', 'google.protobuf.Any'):
                return 'google.protobuf.Any'
            if name.startswith('map<'):
                return 'map<' + ', '.join(typename(x.strip()) for x in name[4:-1].split(',')) + '>'
            if name in {'double', 'float', 'int32', 'int64', 'uint32', 'uint64', 'sint32', 'sint64',
                        'fixed32', 'fixed64', 'sfixed32', 'sfixed64', 'bool', 'string', 'bytes'}:
                return name
            return aliases[self.resolve(name, declarations)]
        lines = ['syntax = "proto3";', f'option csharp_namespace = "{csharp_namespace}";']
        lines += [f'import {x};' for x in self.imports]
        for name, fields in self.enums.items():
            lines += [f'enum {aliases[name]} {{'] + [f'  {n} = {v};' for n, v in fields] + ['}']
        for name, fields in self.messages.items():
            lines.append(f'message {aliases[name]} {{')
            for group in dict.fromkeys(f['group'] for f in fields):
                if group:
                    lines.append(f'  oneof {group} {{')
                for f in fields:
                    if f['group'] == group:
                        lines.append(f"    {f['label']} {typename(f['type'])} {f['name']} = {f['tag']} {f['attrs']};")
                if group:
                    lines.append('  }')
            lines.append('}')
        return '\n'.join(lines) + '\n'


def check_keys(value, allowed):
    if not isinstance(value, dict) or set(value) - set(allowed):
        raise ValueError(f'Unknown mapping keys; expected only {", ".join(allowed)}')


def normalize_mapping(schema, mapping):
    """Check wire references; Roslyn/descriptor validation remains the build's job."""
    check_keys(mapping, ('stableNamespace', 'generatedNamespace', 'className', 'conversionException',
                         'messages', 'enums', 'gameEnvelope', 'wireAliases'))
    expected = {'stableNamespace': 'Jondo.Unity.Protocol.Game',
                'generatedNamespace': 'Jondo.Unity.Protocol.Game.Wire',
                'className': 'GameBindings', 'conversionException': 'GameConversionException'}
    if any(mapping.get(key) != value for key, value in expected.items()):
        raise ValueError('Expected a Jondo Game C# binding mapping; see docs/game-protocol.md')

    def fields_for(alias):
        name = schema.resolve(alias, schema.messages)
        return name, {f['name']: f for f in schema.messages[name]}

    messages = {}
    for alias, binding in mapping['messages'].items():
        check_keys(binding, ('name', 'kind', 'fields', 'oneofs', 'ignoredStableMembers', 'defaultOnAbsence', 'defaultOneofs'))
        name, fields = fields_for(alias)
        if set(binding.get('fields', {})) - fields.keys() or set(binding.get('defaultOnAbsence', [])) - fields.keys():
            raise ValueError(f'Unknown mapped wire field in {alias}')
        for field in binding.get('fields', {}):
            if fields[field]['group']:
                raise ValueError(f'{alias}.{field} must be bound through its oneof')
        groups = {f['group'] for f in fields.values() if f['group']}
        oneofs, defaults = binding.get('oneofs', {}), binding.get('defaultOneofs', {})
        if (set(oneofs) | set(defaults)) - groups or set(oneofs) & set(defaults):
            raise ValueError(f'Unknown or conflicting oneof policies in {alias}')
        for group, oneof in oneofs.items():
            check_keys(oneof, ('member', 'noneType', 'cases'))
            for field, case in oneof.get('cases', {}).items():
                if field not in fields or fields[field]['group'] != group:
                    raise ValueError(f'Unknown oneof branch in {alias}.{group}: {field}')
                check_keys(case, ('type', 'member'))
        for group, branch in defaults.items():
            if branch not in fields or fields[branch]['group'] != group:
                raise ValueError(f'Invalid default branch in {alias}.{group}')
        if wire_name(name) in messages:
            raise ValueError(f'Duplicate message binding: {name}')
        messages[wire_name(name)] = binding

    enums = {}
    for alias, binding in mapping.get('enums', {}).items():
        check_keys(binding, ('name', 'values'))
        name = schema.resolve(alias, schema.enums)
        if set(binding['values']) - {n for n, _ in schema.enums[name]}:
            raise ValueError(f'Unknown mapped enum value in {alias}')
        if wire_name(name) in enums:
            raise ValueError(f'Duplicate enum binding: {name}')
        enums[wire_name(name)] = binding

    envelopes = mapping['gameEnvelope']
    if set(envelopes) != {'Message', 'Request', 'Response', 'Event'}:
        raise ValueError('Expected all four Game envelope roles')
    for binding in envelopes.values():
        check_keys(binding, ('alias', 'fields'))
        name, fields = fields_for(binding['alias'])
        if set(binding['fields']) - fields.keys():
            raise ValueError(f'Unknown mapped envelope field in {name}')
        binding['alias'] = wire_name(name)

    aliases = {wire_name(name): name for name in schema.messages if wire_name(name) != name}
    for alias, original in mapping.get('wireAliases', {}).items():
        name = schema.resolve(alias, schema.messages)
        if not isinstance(original, str) or not re.fullmatch(r'[A-Za-z_][\w]*(?:\.[A-Za-z_][\w]*)*', original):
            raise ValueError(f'Invalid wire alias: {original}')
        aliases[wire_name(name)] = original
    identities = [aliases.get(wire_name(name), wire_name(name)) for name in schema.messages]
    if len(set(identities)) != len(identities):
        raise ValueError('Duplicate original wire aliases')
    return {**mapping, 'messages': messages, 'enums': enums, 'wireAliases': aliases}


# Reviewed identities with different public C# names, including flattened nested types.
LOCAL_NAMES = {
    'HouseToSell': 'HouseForSale',
    'HavenBagInvitationEvent': 'HavenBagInvitationAnswerEvent',
    'HavenBagInvitationOfferedEvent': 'HavenBagInvitationEvent',
    'HavenBagEditStartEvent': 'HavenBagEditStartedEvent',
    'GuildHouseRemoveEvent': 'GuildHouseRemovedEvent',
    'GuildLogbookEntry.ChestActivity.ChestEventType': 'GuildChestEventType',
    'GuildLogbookEntry.PlayerFlowActivity.PlayerFlowEventType': 'GuildPlayerFlowEventType',
    'GuildLogbookEntry.RankActivity.RankActivityType': 'GuildRankActivityType',
    'GuildShopBoostState.Unavailable.Reason': 'GuildShopBoostUnavailableReason',
    'ExchangeRequestedTradeEvent': 'ExchangePlayerRequestedEvent',
    'TeleportDestination.Anomaly': 'TeleportDestinationAnomaly',
    'CompassUpdateEvent.PartyMember': 'CompassPartyMember',
    'ArenaStateModeEvent.Mode': 'ArenaStateMode',
    'ArenaStateModeEvent.Mode.Configuration': 'ArenaStateModeConfiguration',
    'SurrenderInfoResponse.SurrenderResponse': 'SurrenderAvailability',
    'SurrenderAvailable': 'SurrenderAvailabilityCaseAvailable',
    'SurrenderInfoResponse.SurrenderVoteResponse': 'SurrenderVoteAvailability',
    'SurrenderVoteAvailable': 'SurrenderVoteAvailabilityCaseAvailable',
    'PurchasableDialogEvent.Action': 'PurchasableDialogAction',
    'LockableCodeResultEvent.LockableResult': 'LockableCodeResult',
    'LockableShowCodeDialogEvent.Action': 'LockableCodeDialogAction',
    'SocialFightInformation.Type': 'SocialFightType',
    'FightPhaseInfo.FightPhase': 'FightPhase',
    'BlockEvent.Error': 'BlockError',
    'BlockEvent.Success': 'BlockSuccess',
    'UnBlockEvent.Error': 'UnBlockError',
    'UnBlockEvent.Success': 'UnBlockSuccess',
    'IgnoreEvent.Error': 'IgnoreError',
    'IgnoreEvent.Success': 'IgnoreSuccess',
    'UnIgnoreEvent.Error': 'UnIgnoreError',
    'UnIgnoreEvent.Success': 'UnIgnoreSuccess',
    'ChatErrorEvent.Error': 'ChatErrorReason',
    'SetMoodEvent.Result': 'SetMoodResult',
    'ConsoleMessage.Type': 'ConsoleMessageType',
    'PlayerCardResponse.Success': 'PlayerCardSuccess',
    'PlayerCardResponse.Error': 'PlayerCardError',
    'PlayerCardResponse.Error.Reason': 'PlayerCardErrorReason',
    'PlayerCardTabResponse.Success': 'PlayerCardTabSuccess',
    'PlayerCardTabResponse.Error': 'PlayerCardTabError',
    'PlayerCardTabResponse.Error.Reason': 'PlayerCardTabErrorReason',
    'PlayerCardBackgroundUpdateEvent.Success': 'PlayerCardBackgroundSuccess',
    'PlayerCardBackgroundUpdateEvent.Error': 'PlayerCardBackgroundError',
    'PlayerCardBackgroundUpdateEvent.Error.Reason': 'PlayerCardBackgroundErrorReason',
}
# These three replies carry the request UID (docs/game-protocol.md).
CORRELATED_RESPONSES = {
    'MapRunningFightsEvent': 'MapRunningFightsResponse',
    'MapRunningFightDetailsEvent': 'MapRunningFightDetailsResponse',
    'ArenaStateModeEvent': 'ArenaStateModeResponse',
}


def pascal(name):
    if not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*', name):
        raise ValueError(f'Invalid reviewed semantic name: {name}')
    return ''.join(part[:1].upper() + part[1:] for part in name.split('_'))


def local_name(name):
    return LOCAL_NAMES.get(name, name.replace('.', ''))


def merge_fields(schema, wire, source, binding):
    """Use the same field and case conventions for donor and target-only messages."""
    name = binding['name']
    fields = {f['name']: f for f in schema.messages[schema.resolve(wire, schema.messages)]}
    maintained = set(binding.get('oneofs', {}))
    existing = set(binding.get('fields', {})) | {
        field for union in binding.get('oneofs', {}).values() for field in union['cases']}
    if existing - source['fields'].keys():
        raise ValueError(f'Reviewed export would remove mapped fields from {source["name"]}')
    for alias, semantic in source['fields'].items():
        field = fields.get(alias)
        if field is None:
            raise ValueError(f'Unknown reviewed field: {wire}.{alias}')
        group = field['group']
        if group is None:
            binding.setdefault('fields', {}).setdefault(alias, pascal(semantic))
            continue
        if group in binding.get('defaultOneofs', {}):
            raise ValueError(f'Reviewed field conflicts with default oneof policy: {wire}.{group}')
        union = binding.setdefault('oneofs', {}).get(group)
        if union is None:
            member = source.get('oneofs', {}).get(group)
            if member is None:
                raise ValueError(f'Missing reviewed oneof name: {wire}.{group}')
            union = {'member': pascal(member), 'noneType': name + 'CaseNone', 'cases': {}}
            binding['oneofs'][group] = union
        if alias not in union['cases']:
            if group in maintained:
                raise ValueError(f'New branch in maintained oneof: {wire}.{group}; add its C# case explicitly')
            union['cases'][alias] = {'type': name + 'Case' + pascal(semantic), 'member': 'Value'}


def adapt(schema, reviewed, previous):
    """Merge reviewed identities without replacing existing C# names or construction policies."""
    check_keys(reviewed, ('messages', 'enums'))
    previous = normalize_mapping(schema, copy.deepcopy(previous))
    # Identify the installed canonical donor by its envelope, even for staged
    # copies. Never apply August aliases to another profile or a test schema.
    aliases = {role: entry['alias'] for role, entry in previous['gameEnvelope'].items()}
    if aliases == {'Message': 'hea', 'Request': 'hdy', 'Response': 'hdw', 'Event': 'hdx'}:
        policies = read_mapping(Path(__file__).with_name('retarget-policy.json'))
        reviewed = with_supplement(reviewed, policies['11-08-2026']['game'])
    result = copy.deepcopy(previous)
    source_messages, source_enums, envelopes = {}, {}, {}
    for alias, source in reviewed['messages'].items():
        check_keys(source, ('name', 'kind', 'fields', 'oneofs'))
        if source.get('kind') not in (None, 'event', 'request', 'response', 'envelope'):
            raise ValueError(f'Unknown reviewed message kind: {source.get("kind")}')
        wire = wire_name(schema.resolve(wire_name(alias), schema.messages))
        if wire in source_messages or any(e['alias'] == wire for e in envelopes.values()):
            raise ValueError(f'Duplicate reviewed message: {alias}')
        if source.get('kind') == 'envelope':
            if source['name'] in envelopes:
                raise ValueError(f'Duplicate reviewed envelope: {source["name"]}')
            envelopes[source['name']] = {'alias': wire, 'fields': source['fields']}
        else:
            source_messages[wire] = source
            if wire in result['wireAliases'] and result['wireAliases'][wire] != alias:
                raise ValueError(f'Reviewed dispatch alias changed for {wire}; explicitly migrate it first')
            if wire != alias:
                result['wireAliases'][wire] = alias
    if envelopes != result['gameEnvelope']:
        raise ValueError('Reviewed envelopes differ; explicitly migrate the local envelope contract first')
    if set(result['messages']) - source_messages.keys():
        raise ValueError('Reviewed export would remove existing message bindings')

    for wire, source in source_messages.items():
        name, kind = local_name(source['name']), source.get('kind')
        if source['name'] in CORRELATED_RESPONSES:
            if kind != 'event':
                raise ValueError(f'Review the correlated-response override for {name}')
            name, kind = CORRELATED_RESPONSES[name], 'response'
        binding = result['messages'].get(wire)
        if binding is None:
            binding = {'name': name}
            if kind:
                binding['kind'] = kind
            result['messages'][wire] = binding
        if binding['name'] != name or binding.get('kind') != kind:
            raise ValueError(f'Reviewed identity/kind changed for {wire}; explicitly migrate the stable API first')
        merge_fields(schema, wire, source, binding)

    for alias, source in reviewed['enums'].items():
        check_keys(source, ('name', 'values'))
        wire = wire_name(schema.resolve(wire_name(alias), schema.enums))
        if wire in source_enums:
            raise ValueError(f'Duplicate reviewed enum: {alias}')
        source_enums[wire] = source
        old = result['enums'].get(wire)
        name = local_name(source['name'])
        if old is not None and (old['name'] != name or any(
                source['values'].get(key) != value for key, value in old['values'].items())):
            raise ValueError(f'Reviewed enum changed for {wire}; explicitly migrate its stable values first')
        result['enums'][wire] = {**copy.deepcopy(source), 'name': name}
    if set(previous['enums']) - source_enums.keys():
        raise ValueError('Reviewed export would remove existing enum bindings')
    result['wireAliases'] = {wire: alias for wire, alias in result['wireAliases'].items() if wire != alias}
    return normalize_mapping(schema, result)


def read_mapping(path):
    return json.loads(path.read_bytes(), object_pairs_hook=unique)


def with_supplement(report, policy):
    messages = dict(report['messages'])
    # A reviewed client-flow correction can replace only the exact stale entry.
    for alias, (stale, reviewed) in policy.get('corrections', {}).items():
        if messages.get(alias) not in (stale, reviewed):
            raise ValueError(f'Review the local report correction for {alias}')
        messages[alias] = reviewed
    for alias, entry in policy.get('supplement', {}).items():
        # Permit additional reviewed fields; never overwrite a published field or endpoint.
        if alias in messages and (messages[alias] | {'fields': entry['fields']} != entry or
                                  not messages[alias]['fields'].items() <= entry['fields'].items()):
            raise ValueError(f'Review the local report supplement for {alias}')
        messages[alias] = entry
    # Keep local field evidence separate from the published fields on shared owners.
    for alias, (name, additions) in policy.get('supplementFields', {}).items():
        entry = messages.get(alias)
        if not entry or entry['name'] != name:
            raise ValueError(f'Review the local field owner for {alias}: {name}')
        fields = entry['fields'].copy()
        for field, role in additions.items():
            if fields.get(field) != role and (field in fields or role in fields.values()):
                raise ValueError(f'Review the local field supplement for {alias}.{field}')
            fields[field] = role
        messages[alias] = {**entry, 'fields': fields}
    return {**report, 'messages': messages}


def refresh_bindings(schema_path, mapping_path, bindings_path):
    """Refresh only the bindings of an installed (already normalized) profile."""
    schema = Schema(schema_path.read_text(encoding='utf-8'))
    previous = read_mapping(bindings_path)
    result = adapt(schema, read_mapping(mapping_path), previous)
    if result != previous:
        bindings_path.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8', newline='\n')


def import_sources(schema_path, mapping_path, destination, version, bindings_path=None):
    if not re.fullmatch(r'\d+\.\d+\.\d+\.\d+', version):
        raise ValueError('Protocol version must have four numeric components, e.g. 3.6.10.10')
    schema = Schema(schema_path.read_text(encoding='utf-8'))
    normalized = schema.normalized()
    source = read_mapping(mapping_path)
    mapping = (adapt(schema, source, read_mapping(bindings_path)) if bindings_path is not None
               else normalize_mapping(schema, source))
    bindings = json.dumps(mapping, indent=2) + '\n'
    schema_name, mapping_name = f'Schemas/game-{version}.proto', f'Mappings/game-{version}.json'
    files = {destination / schema_name: normalized, destination / mapping_name: bindings}
    # Read and validate both inputs before replacing any output. Stable model
    # source is not an import output.
    for path, text in files.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding='utf-8', newline='\n')
    print(f'Imported Game {version}: {len(schema.messages)} wire messages, {len(mapping["messages"])} mapped payload/common types.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--schema', type=Path, required=True, help='Input proto3 schema')
    parser.add_argument('--mapping', type=Path, required=True, help='JondoEmu mapping, or reviewed Remap export when --bindings is supplied')
    parser.add_argument('--bindings', type=Path, help='Existing Jondo bindings to preserve when importing a reviewed export')
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--version', help='Game protocol version, e.g. 3.6.10.10')
    mode.add_argument('--bindings-only', action='store_true', help='Refresh --bindings in place without rewriting the installed schema')
    parser.add_argument('--destination', type=Path, help='Game wire project directory (defaults to this project)')
    args = parser.parse_args()
    try:
        if args.bindings_only:
            if args.bindings is None or args.destination is not None:
                parser.error('--bindings-only requires --bindings and cannot be used with --destination')
            refresh_bindings(args.schema, args.mapping, args.bindings)
        else:
            import_sources(args.schema, args.mapping, args.destination or Path(__file__).resolve().parents[1],
                           args.version, args.bindings)
    except (OSError, ValueError, KeyError, TypeError) as ex:
        parser.exit(1, f'Game import error: {ex}\n')
