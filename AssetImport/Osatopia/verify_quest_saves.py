"""Check recorded Temporis quest IDs against local, offline world saves.

No character names or account identifiers are selected or printed.
"""
import argparse
import json
from pathlib import Path
import sqlite3

SEASONS = {
    7: ("9217317bf5f5320d2cb33336f29e9298cb661544", {2462}),
    8: ("086f8d6372a84511006e31d569b79f15efa2b7de", {2456, *range(2490, 2498)}),
}


def check_world(path, season):
    revision, ids = SEASONS[season]
    db = sqlite3.connect(path.resolve(strict=True).as_uri() + "?mode=ro", uri=True)
    try:
        if db.execute("SELECT Season, Revision FROM OsatopiaProfile").fetchall() != [(season, revision)]:
            raise ValueError(f"Incorrect profile for Temporis {season}")
        placeholders = ",".join("?" for _ in ids)
        result = db.execute(
            f"SELECT COUNT(DISTINCT QuestId) FROM CharacterQuests "
            f"WHERE Completed = 1 AND QuestId IN ({placeholders}) "
            "GROUP BY CharacterId ORDER BY COUNT(DISTINCT QuestId) DESC LIMIT 1",
            sorted(ids)).fetchone()
        if result != (len(ids),):
            raise ValueError(f"No character has all {len(ids)} completions for Temporis {season}")
    finally:
        db.close()


def verify(repo, vii, viii):
    catalogue = json.loads((repo / "datos/quests_3.6.10.10.json").read_bytes())["quests"]
    category = {int(i) for i, quest in catalogue.items() if quest["category"] == 47}
    evidence = json.loads((repo / "docs/validation/temporis/quest-completions.json").read_bytes())
    if evidence["catalogue"] != "quests_3.6.10.10" or evidence["category"] != 47:
        raise ValueError("Wrong validation catalogue")
    recorded = sorted((world["season"], sorted(world["completed"])) for world in evidence["worlds"])
    if recorded != [(season, sorted(ids)) for season, (_, ids) in SEASONS.items()]:
        raise ValueError("Recorded IDs differ from the expected season lists")
    if len(category) != 10 or category != SEASONS[7][1] | SEASONS[8][1]:
        raise ValueError("The season lists do not exactly cover category 47")
    check_world(vii, 7)
    check_world(viii, 8)
    print("Temporis VII 1/1, VIII 9/9. Category 47 matches the recorded quest IDs.")
    print("Save-state check only. This does not verify how the quests were played.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("repo", "vii", "viii"):
        parser.add_argument(key, type=Path)
    verify(**vars(parser.parse_args()))
