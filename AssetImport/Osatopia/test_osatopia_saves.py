"""Synthetic save checks. No Jondo installation or real saves required."""
from pathlib import Path
import sqlite3
import tempfile
import unittest

from verify_quest_saves import check_world, SEASONS


class QuestSaves(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path = Path(tmp.name) / "world.db"
        db = sqlite3.connect(self.path)
        try:
            db.execute("CREATE TABLE OsatopiaProfile (Season, Revision)")
            db.execute("INSERT INTO OsatopiaProfile VALUES (8, ?)", (SEASONS[8][0],))
            db.execute("CREATE TABLE CharacterQuests (CharacterId, QuestId, Completed)")
            db.executemany("INSERT INTO CharacterQuests VALUES (1, ?, 1)",
                           [(q,) for q in SEASONS[8][1] if q != 2456])
            db.executemany("INSERT INTO CharacterQuests VALUES (?, ?, ?)",
                           [(1, 2456, 0), (1, 2490, 1), (2, 2456, 1), (1, 2462, 1)])
            db.commit()
        finally:
            db.close()

    def test_duplicates_unfinished_and_other_characters_cannot_fill_the_gap(self):
        with self.assertRaisesRegex(ValueError, "No character"):
            check_world(self.path, 8)

    def test_wrong_profile_is_rejected_even_with_the_requested_quest(self):
        with self.assertRaisesRegex(ValueError, "Incorrect profile"):
            check_world(self.path, 7)

    def test_a_complete_run_passes_without_touching_the_save(self):
        db = sqlite3.connect(self.path)
        try:
            db.execute("UPDATE CharacterQuests SET Completed = 1 WHERE QuestId = 2456")
            db.commit()
        finally:
            db.close()
        before = self.path.read_bytes()
        check_world(self.path, 8)
        self.assertEqual(self.path.read_bytes(), before)


if __name__ == "__main__":
    unittest.main()
