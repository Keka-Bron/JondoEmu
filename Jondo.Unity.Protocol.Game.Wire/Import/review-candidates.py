#!/usr/bin/env python3
"""Audit a frozen candidate list. Context agreement never automatically adds a binding."""
import argparse
import csv
import hashlib
import importlib.util
import json
import re
from collections import Counter, defaultdict
from pathlib import Path

spec = importlib.util.spec_from_file_location('compare', Path(__file__).with_name('compare-profiles.py'))
compare = importlib.util.module_from_spec(spec)
spec.loader.exec_module(compare)


def consumers(index, alias):
    return sorted({s['Method'].split('::')[0] for s in index.get(alias, {}).get('Sightings', [])
                   if s['Hops'] == 0 and s['Assembly'] == 'Core'})


def consumer_anchors(index, mapping):
    result = defaultdict(set)
    for alias, binding in mapping['messages'].items():
        for owner in consumers(index, alias):
            result[owner].add(binding['name'])
    return result


def rank_owners(old, new):
    result = {}
    for owner, names in old.items():
        ranked = sorted(((len(names & targets) / len(names | targets), len(names & targets), target)
                         for target, targets in new.items() if names & targets), reverse=True)
        if ranked and ranked[0][0] >= 0.5 and ranked[0][1] >= 3:
            if len(ranked) == 1 or ranked[0][0] - ranked[1][0] >= 0.1:
                result[owner] = dict(target=ranked[0][2], jaccard=round(ranked[0][0], 4), sharedAnchors=ranked[0][1])
    return result


def parents(schema, alias):
    return sorted({name for name, fields in schema.messages.items() for field in fields
                   if alias in re.findall(r'[A-Za-z_][\w.]*', field['type'])})


def audit(args):
    source = compare.load_json(args.candidates)
    groups = [g for g in source['protocols']['game']['structuralReview']['groups']
              if g['status'] == 'unique_structural_candidate']
    old_index, new_index = compare.load_json(args.old_index), compare.load_json(args.new_index)
    root = args.root.resolve()
    project = root / 'Jondo.Unity.Protocol.Game.Wire'
    old_schema = compare.load_schema(project / 'Schemas/game-3.6.10.10.proto')
    old_native = compare.load_schema(root / 'datos/protocolo_3.6.10.11.proto')
    new_schema = compare.load_schema(project / 'Profiles/3.8.2.5/game.proto')
    native = compare.load_json(args.new_metadata)
    old_mapping = compare.load_json(project / 'Mappings/game-3.6.10.10.json')
    new_mapping = compare.load_json(project / 'Profiles/3.8.2.5/game.json')
    bridges = compare.load_json(Path(__file__).with_name('reviewed-candidate-bindings.json'))['messages']
    reviewed = {(b['oldAlias'], b['newAlias']): b for b in bridges}
    # Keep consumer rankings independent of the candidates being reviewed.
    reviewed_names = {bridge['name'] for bridge in bridges}
    def anchors(index, mapping):
        return consumer_anchors(index, dict(messages={alias: entry for alias, entry in mapping['messages'].items()
                                                      if entry['name'] not in reviewed_names}))
    owners = rank_owners(anchors(old_index, old_mapping), anchors(new_index, new_mapping))
    native_messages = {m['name']: m for m in native['messages']}
    native_enums = {e['name']: e for e in native['enums']}
    rows = []
    def type_key(value):
        return re.sub(r'\s+', '', value).split('.')[-1]
    for group in groups:
        old, new, section = group['old'][0], group['new'][0], group['section']
        before, after = getattr(old_schema, section)[old], getattr(new_schema, section)[new]
        old_body = getattr(old_native, section)[old]
        if section == 'messages':
            new_body = native_messages[new]['fields']
            normalize = lambda fields: sorted((f['name'], int(f.get('tag', f.get('number'))), type_key(f['type']),
                                               f.get('label') == 'repeated' or f.get('repeated', False)) for f in fields)
            physical = normalize(before) == normalize(old_body) and normalize(after) == normalize(new_body)
        else:
            physical = before == old_body and [(n, int(v)) for n, v in after] == [(v['name'], int(v['value'])) for v in native_enums[new]['values']]
        old_parents, new_parents = parents(old_schema, old), parents(new_schema, new)
        old_context = sorted({c for name in [old, *old_parents] for c in consumers(old_index, name)})
        new_context = sorted({c for name in [new, *new_parents] for c in consumers(new_index, name)})
        expected = {c: owners[c] for c in old_context if c in owners}
        agreement = sorted(set(new_context) & {r['target'] for r in expected.values()})
        bridge = reviewed.get((old, new))
        if bridge:
            if not physical:
                raise ValueError(f'Confirmed candidate schema differs from extraction: {old} -> {new}')
            for mapping, alias in ((old_mapping, old), (new_mapping, new)):
                if mapping['messages'].get(alias, {}).get('name') != bridge['name']:
                    raise ValueError(f'Confirmed binding is missing: {alias}')
            before_binding, after_binding = old_mapping['messages'][old], new_mapping['messages'][new]
            if set(before_binding['fields']) != set(bridge['fields']):
                raise ValueError(f'Canonical candidate fields changed: {old}')
            expected_fields = {bridge['fields'][field]: member for field, member in before_binding['fields'].items()}
            if after_binding['fields'] != expected_fields or before_binding['kind'] != after_binding['kind']:
                raise ValueError(f'Target candidate binding differs from native-reviewed bridge: {new}')
            status, reason = 'confirmed_and_mapped', bridge['evidence']
        elif not physical:
            status, reason = 'not_confirmed', 'Schema/extraction discrepancy: needs a fresh native field review.'
        elif section == 'enums':
            status, reason = 'not_confirmed', 'Matching enum size/numbers does not establish value meanings. No reviewed semantic value table.'
        elif expected and new_context and not agreement:
            status, reason = 'not_confirmed', 'Independent consumer anchors diverge. Shape alone is insufficient; a service split/move must be reviewed natively.'
        elif agreement:
            status, reason = 'not_confirmed', 'Consumer context supports the pair, but does not establish every field meaning or envelope role.'
        else:
            status, reason = 'not_confirmed', 'No independent consumer/field semantics sufficient to promote this structural pair.'
        rows.append(dict(section=section, oldAlias=old, newAlias=new, status=status,
                         semantic=bridge['name'] if bridge else None, physicalSchemaVerified=physical,
                         reason=reason, oldConsumers=old_context, newConsumers=new_context,
                         anchoredConsumerMatches=expected, agreeingConsumers=agreement,
                         oldParents=old_parents, newParents=new_parents,
                         nativeConsumers=bridge.get('nativeConsumers') if bridge else None))
    if len(rows) != len(groups) or len({(r['section'], r['oldAlias']) for r in rows}) != len(rows):
        raise ValueError('Candidate audit coverage is incomplete or ambiguous')
    inputs = [args.candidates, args.old_index, args.new_index, args.new_metadata,
              project / 'Import/reviewed-candidate-bindings.json', root / 'datos/protocolo_3.6.10.11.proto',
              project / 'Schemas/game-3.6.10.10.proto', project / 'Profiles/3.8.2.5/game.proto',
              project / 'Mappings/game-3.6.10.10.json', project / 'Profiles/3.8.2.5/game.json', Path(__file__)]
    return dict(summary=dict(candidates=len(rows), statuses=dict(Counter(r['status'] for r in rows)),
                             physicalSchemaVerified=sum(r['physicalSchemaVerified'] for r in rows)),
                physicalCheckScope='Field aliases/numbers/types/repetition and enum declarations against extraction; not a proof of semantic meanings or wire scalar encodings.',
                policy='Context rankings are review evidence, not automatic semantic confirmation. Only explicit native-reviewed bridges are promoted.',
                inputs={str(p): hashlib.sha256(p.read_bytes()).hexdigest() for p in inputs}, candidates=rows)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument('--candidates', type=Path, required=True)
    parser.add_argument('--old-index', type=Path, required=True)
    parser.add_argument('--new-index', type=Path, required=True)
    parser.add_argument('--new-metadata', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    result = audit(args)
    args.output.mkdir(parents=True, exist_ok=True)
    (args.output / 'revue.json').write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    with (args.output / 'revue.tsv').open('w', encoding='utf-8', newline='') as stream:
        columns = ['section', 'oldAlias', 'newAlias', 'status', 'semantic', 'physicalSchemaVerified', 'reason']
        writer = csv.DictWriter(stream, fieldnames=columns, delimiter='\t', lineterminator='\n', extrasaction='ignore')
        writer.writeheader()
        writer.writerows(result['candidates'])
    print(json.dumps(result['summary'], indent=2))
