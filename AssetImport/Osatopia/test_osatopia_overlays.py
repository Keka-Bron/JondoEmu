"""Run with python -B test_osatopia_overlays.py. No game files required."""
import unittest

from verify_osatopia import HERE, check_signatures, read


class OverlayReferences(unittest.TestCase):
    def setUp(self):
        self.original = read(HERE / "overlays.json")
        self.changes = read(HERE / "overlays-restorations.json")

    def test_complete_references(self):
        self.assertEqual(check_signatures(self.original), "original")
        self.assertEqual(check_signatures(self.original | self.changes), "restorations")

    def test_league_overlays_stay_together(self):
        league = read(HERE / "overlays-league.json")
        self.assertEqual(check_signatures(self.original | league), "league")
        for key in league:
            with self.subTest(key=key), self.assertRaises(ValueError):
                check_signatures(self.original | league | {key:self.original[key]})

    def test_partial_upgrades_fail_in_both_directions(self):
        changes = list(self.changes.items())
        for mask in range(1, (1 << len(changes)) - 1):
            partial = dict(item for i, item in enumerate(changes) if mask & (1 << i))
            with self.subTest(mask=mask), self.assertRaises(ValueError):
                check_signatures(self.original | partial)

    def test_extra_missing_or_modified_files_fail(self):
        key = next(k for k in self.original if k not in self.changes)
        for reference in (self.original, self.original | self.changes):
            missing = reference.copy()
            del missing[key]
            for bad in (missing, reference | {"unlisted": "x"}, reference | {key: "x"}):
                with self.assertRaises(ValueError):
                    check_signatures(bad)


if __name__ == "__main__":
    unittest.main()
