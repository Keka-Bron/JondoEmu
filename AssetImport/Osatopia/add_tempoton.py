"""Add the seasonal currency to a separate copy of an existing offline season."""
import argparse
import json
from pathlib import Path
import sqlite3

from osatopia_stage import insert_items


def migrate(source, catalogue, output):
    data = json.loads(catalogue.read_bytes())
    season = data.get("season", 8)
    expected = {7: "9217317bf5f5320d2cb33336f29e9298cb661544",
                8: "086f8d6372a84511006e31d569b79f15efa2b7de"}
    if season not in expected or data["revision"] != expected[season]:
        raise ValueError("Invalid season")
    row, = [item for item in data["items"] if item["id"] == 20763]
    if (row["iconId"] != 148014 or row["typeId"] != 131 or row["exchangeable"] or
            [effect["effectId"] for effect in row["possibleEffects"]] != [981]):
        raise ValueError("Invalid Tempoton")
    with output.open("xb"):
        pass
    try:
        db = sqlite3.connect(output)
        try:
            src = sqlite3.connect(source.resolve().as_uri() + "?mode=ro", uri=True)
            try:
                src.backup(db)
            finally:
                src.close()
            with db:
                if db.execute("SELECT Season,Revision FROM OsatopiaProfile").fetchall() != [(season, expected[season])]:
                    raise ValueError("Wrong season")
                if db.execute("SELECT 1 FROM ItemTemplates WHERE Id=20763").fetchone():
                    raise ValueError("Already installed")
                insert_items(db, [row])
                if db.execute("PRAGMA quick_check").fetchall() != [("ok",)]:
                    raise ValueError("Database check failed")
        finally:
            db.close()
    except BaseException:
        output.unlink()
        raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "catalogue", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    migrate(args.source, args.catalogue, args.output)
