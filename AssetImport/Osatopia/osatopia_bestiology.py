"""Resolve Bestiologist recipes in the 2.69.3.9 data supplied to the importer."""

import math


def extend(data, items, recipes, french):
    def name(i):
        return french[str(items[i]['nameId'])]

    forms = {name(i): i for i, row in items.items() if row['typeId'] == 293
             and any(e['effectId'] == 2875 for e in row['possibleEffects'])}
    if len(forms) != 300:
        raise ValueError('Expected 150 distinct normal and 150 Kroma names')
    existing = {row['id'] for row in data['items']}
    wild = set(forms.values()) & existing
    outputs = set()
    book = []
    for i, recipe in sorted(recipes.items()):
        if recipe['jobId'] != 78:
            continue
        skill = recipe['skillId']
        ids, counts = recipe['ingredientIds'], recipe['quantities']
        if (skill not in (402, 403) or i != recipe['resultId'] or not ids or
                len(set(ids)) != len(ids) or len(ids) != len(counts) or
                any(k not in items for k in ids) or
                any(type(n) is not int or n <= 0 for n in counts)):
            raise ValueError(f'Invalid Bestiologist recipe {i}')
        row = dict(result=i, skill=skill, level=recipe['resultLevel'],
                   ingredients=[dict(item=k, count=n) for k, n in zip(ids, counts)])
        if skill == 403:
            # The output is a certificate with no learn effect. Only the matching
            # form, obtained on redemption, can teach a summon spell.
            prefix = "Certificat d'adoption de "
            target = forms.get(name(i).removeprefix(prefix))
            sources = set(ids) & wild
            if (not name(i).startswith(prefix) or items[i]['typeId'] != 226 or
                    target is None or target in wild or target in outputs or len(sources) != 1):
                raise ValueError(f'Ambiguous adoption {i}')
            source = sources.pop()
            if counts[ids.index(source)] != 1 or name(source).endswith(' Kroma') != name(target).endswith(' Kroma'):
                raise ValueError(f'Inconsistent adoption variant {i}')
            row.update(source=source, target=target)
            outputs.add(target)
        book.append(row)
    if (len(wild), len(book), len(outputs)) != (224, 95, 66):
        raise ValueError('Unexpected Bestiologist catalogue')
    # No encounter table is present for the last five species. Preserve their
    # summon definitions without assigning them an invented spawn or recipe.
    data['unplacedForms'] = sorted(set(forms.values()) - wild - outputs)
    data['bestiology'] = book
    dependencies = {part['item'] for row in book for part in row['ingredients']}
    outputs = {row['result'] for row in book}
    # The target database no longer contains some old resources. Supply
    # their templates only when absent, preserving every current recipe.
    data['legacyIngredients'] = [items[i] for i in sorted(
        dependencies - existing - outputs - set(forms.values()))]
    for row in data['legacyIngredients']:
        date = row.get('tooltipExpirationDate')
        if isinstance(date, float) and math.isnan(date):
            row['tooltipExpirationDate'] = None
    data['items'].extend(items[i] for i in sorted((set(forms.values()) |
                          {row['result'] for row in book}) - existing))


def milestones(data, items, monsters, achievements, objectives, rewards):
    """The five track species have no ordinary capture or adoption recipe."""
    pairs = []
    remaining = set(data.pop('unplacedForms'))
    race = next(r for r in data['races'] if r['id'] == 286)
    for n, (badge, score) in enumerate([(2906, 40), (2914, 190), (2928, 610),
                                         (2942, 1170), (2956, 1850)]):
        proof, opponent, special = 29356 + n, 7718 - n, 7777 + n
        def award(key, conditions):
            entry = achievements[key]
            if [objectives[j]['criterion'] for j in entry['objectiveIds']] != conditions:
                raise ValueError(f'Unexpected Tempoton conditions for {key}')
            reward, = entry['rewardIds']
            if rewards[reward]['itemsQuantityReward'] != [1]:
                raise ValueError(f'Unexpected Tempoton quantity for {key}')
            item, = rewards[reward]['itemsReward']
            remaining.remove(item)
            return item
        normal = award(badge, [f'PO>20763,{score-1}&SC=5'])
        kroma = award(special, [f'PO={proof}', f'OA={badge}'])
        mob = monsters[opponent]
        drop, = mob['drops']
        if (drop['objectId'] != proof or drop['criteria'] != f'PO!{proof}' or
                mob['race'] != 286 or not mob['subareas'] or
                any(drop[f'percentDropForGrade{i}'] != 100 for i in range(1,6))):
            raise ValueError(f'Unexpected Kroma proof for {opponent}')
        pairs.append(dict(badge=badge, score=score, item=normal, special=special,
                          kroma=kroma, proof=proof, opponent=opponent, areas=mob['subareas']))
        data['items'].append(items[proof])
        data['monsters'].append(mob)
        race['monsters'].append(opponent)
    if remaining:
        raise ValueError('Unresolved Tempoton forms')
    data['milestones'] = pairs
