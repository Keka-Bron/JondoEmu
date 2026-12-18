"""Synthetic Unity type trees; these tests do not require a client install."""
import json
import sqlite3
import unittest

import catalogue
from november_assets import breed_spell_catalog, map_geometry, normalized, table_rows


class Tables(catalogue.Tables):
    """Tables written in the test instead of read from a client."""

    def __init__(self, **tables):
        self.read = {name: (catalogue.renamed(rows, catalogue.RENAMED.get(name, {})), refs)
                     for name, (rows, refs) in tables.items()}


class NovemberAssetsTests(unittest.TestCase):
    def test_lineages_and_recursive_children_are_included_without_treating_damage_as_spell_ids(self):
        def rank(spell, effects=()):
            return dict(spell_id=spell, effects=list(effects), critical_effect=[])
        def effect(action, value):
            return dict(action_id=action, dice_num=value)
        spells = {str(n): {'id': n} for n in (10, 11, 12, 13, 14, 99)}
        levels = {'1': rank(10, [effect(1160, 13), effect(97, 99)]), '2': rank(11),
                  '3': rank(12, [effect(792, 14)]), '4': rank(13, [effect(406, 10)]),
                  '5': rank(14), '6': rank(99)}
        selected, ranks = breed_spell_catalog(21, {'1': dict(breed_id=21, spell_ids=[10, 11])},
            spells, levels, {'4': dict(breed_id=21, lineage_spells=[dict(spell_level_id=3)])})
        self.assertEqual(set(selected), {'10', '11', '12', '13', '14'})
        self.assertEqual(set(ranks), {'1', '2', '3', '4', '5'})
        levels['5']['effects'] = [effect(792, 500)]
        with self.assertRaisesRegex(ValueError, 'Missing breed spell or ranks: 500'):
            breed_spell_catalog(21, {'1': dict(breed_id=21, spell_ids=[10, 11])}, spells,
                levels, {'4': dict(breed_id=21, lineage_spells=[dict(spell_level_id=3)])})

    def test_table_joins_by_reference_id_not_position(self):
        root = {'objectsById': {'m_keys': [21, 2], 'm_values': [{'rid': 8}, {'rid': 6}]},
                'references': {'RefIds': [{'rid': 6, 'data': 'second'}, {'rid': 8, 'data': 'first'}]}}
        self.assertEqual(table_rows(root), {'21': 'first', '2': 'second'})
        root['references']['RefIds'].append({'rid': 9, 'data': 'an effect of the first'})
        self.assertEqual(table_rows(root, pointed=True)[1], {9: 'an effect of the first'})

    def test_cell_eligibility_and_border_destination_order(self):
        def cell(number, **fields):
            return dict(cellNumber=number, **({'mov': 1, 'los': 1, 'farmCell': 0,
                        'havenbagCell': 0, 'red': 0, 'blue': 0} | fields))

        row = dict(id=12, topNeighbourId=1, leftNeighbourId=2, bottomNeighbourId=3, rightNeighbourId=4,
                   cellsData=[cell(88, red=1), cell(89, farmCell=1), cell(90, havenbagCell=1),
                              cell(0), cell(91, mov=0, los=0, blue=1)])
        self.assertEqual(map_geometry(row), dict(walk=[88, 90], fight=[88, 0], opaque=[91],
                                                red=[88], blue=[91], neighbors=[4, 3, 2, 1]))
        row['cellsData'].append(cell(88))
        with self.assertRaisesRegex(ValueError, 'duplicate cell'):
            map_geometry(row)

    def test_rows_keep_the_dump_s_arrays_and_numbers(self):
        self.assertEqual(catalogue.unity(dict(m_flags=1, colorable=True, scripts=[dict(id=17, levels=[])])),
                         dict(m_flags=1, colorable=1, scripts={'Array': [dict(id=17, levels={'Array': []})]}))

    def test_renamed_fields_come_under_the_name_the_server_reads(self):
        grade = dict(xp=2112, reductionFire=6, paLostDodge=7, bonusCharacteristics=dict(airDamageBonus=3), initiativeBonus=4)
        tables = Tables(monsters=({31: dict(nameId=5, look='{1}', grades=[grade])}, {}))
        self.assertEqual(tables('monsters')[31]['grades'], [dict(
            gradeXp=2112, fireResistance=6, paDodge=7, bonusCharacteristics=dict(bonusAirDamage=3), initiativeBonus=4)])

    def test_an_item_s_effects_replace_the_ones_it_had(self):
        db = sqlite3.connect(':memory:')
        db.executescript("""CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, NameId, Type, Data);
            CREATE TABLE ItemEffects (Rid INTEGER PRIMARY KEY, EffectId, DiceNum, DiceSide, Value);
            INSERT INTO ItemEffects VALUES (1, 100, 2, 3, 0), (2, 101, 5, 0, 0);""")
        for item, rid in ((44, 1), (45, 2)):
            db.execute('INSERT INTO ItemTemplates VALUES (?, 0, 6, ?)',
                       (item, json.dumps(dict(possibleEffects=dict(Array=[dict(rid=rid)])))))
        tables = Tables(items=({44: dict(nameId='9', typeId=6, possibleEffects=[dict(rid=7)])},
                               {7: dict(effectId=138, diceNum=10, diceSide=20, value=0), 8: dict(itemId=3)}))
        self.assertEqual(catalogue.items(db, tables), 1)
        # 45 is not in this client: it stays, and so does its effect.
        self.assertEqual(db.execute('SELECT * FROM ItemEffects ORDER BY Rid').fetchall(), [(2, 101, 5, 0, 0), (7, 138, 10, 20, 0)])
        self.assertEqual(db.execute('SELECT Id, NameId FROM ItemTemplates ORDER BY Id').fetchall(), [(44, 9), (45, 0)])

    def test_a_set_pays_by_the_pieces_worn(self):
        tables = Tables(itemsets=({9: dict(items=[1, 2], effects=[dict(values=[]), dict(values=[dict(rid=4), dict(rid=5)])])},
                                  {4: dict(effectId=118, diceNum=25, value=0), 5: dict(effectId=125, diceNum=0, value=0)}))
        self.assertEqual(catalogue.item_sets(tables, {}, {}), {'9': dict(items=[1, 2], bonuses={'2': [[118, 25]]})})


if __name__ == '__main__':
    unittest.main()
