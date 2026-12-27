"""Check the supplied VIII recipes, all summon ranks and an in-memory world copy."""
import argparse
import json
import sqlite3
from pathlib import Path
from zipfile import ZipFile

from osatopia_catalogue import read
from osatopia_deck import build
from osatopia_stage import stage


def verify(archive, world):
    with ZipFile(archive) as source:
        original = read(source, 'Recipes', 'resultId')
        data = build(source, bestiology=True)
    data = json.loads(json.dumps(data, allow_nan=False))
    db = sqlite3.connect(':memory:')
    src = sqlite3.connect(world.resolve().as_uri() + '?mode=ro', uri=True)
    try:
        src.backup(db)
    finally:
        src.close()
    try:
        stage(db, data)
        for row in data['bestiology']:
            key = row['result']
            recipe = original[key]
            ingredients = db.execute('select IngredientId, Quantity from RecipeIngredients '
                                     'where ResultId=? order by Position', (key,)).fetchall()
            if ingredients != list(zip(recipe['ingredientIds'], recipe['quantities'], strict=True)):
                raise ValueError(f'Ingredient mismatch for {key}')
            skill = db.execute('select SkillId from SkillCraftableItems where ItemId=? and SkillId in (402,403)',
                               (key,)).fetchall()
            if skill != [(recipe['skillId'],)]:
                raise ValueError(f'Incorrect workshop list for {key}')
            if row['skill'] == 403:
                if row['source'] == row['target'] or (row['source'], 1) not in ingredients:
                    raise ValueError(f'Incorrect precursor for {key}')
        if db.execute('pragma quick_check').fetchall() != [('ok',)]:
            raise ValueError('World integrity check failed')
        print(len(data['deck']), 'forms,', len(data['levels']), 'spell levels,',
              len(data['bestiology']), 'recipes,', len(data['unplacedForms']), 'forms with no documented source')
    finally:
        db.close()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('world', type=Path)
    args = parser.parse_args()
    verify(args.archive, args.world)
