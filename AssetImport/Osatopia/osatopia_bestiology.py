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
