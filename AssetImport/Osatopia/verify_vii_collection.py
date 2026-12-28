"""Cross-check a local VII collection against a clean world and optional audit."""
import argparse
import json
import sqlite3
from pathlib import Path
from zipfile import ZipFile

from osatopia_stage import stage
from osatopia_vii import build


def require(condition, label):
    if not condition:
        raise ValueError(label)


def verify(data, base, audit):
    deck = {x["item"]: x["name"] for x in data["deck"]}
    require(len(deck) == len(data["deck"]) == 151, "Duplicate or missing form")
    if audit:
        rows = json.loads(audit.read_bytes())["Temporis VII"]["items"]
        # 27382 is an unnamed placeholder in the historical client.
        require(deck == {x["id"]: x["fr"] for x in rows
                         if x["type"] == "Altérés" and x["id"] != 27382}, "Audit mismatch")
    outcomes = [o for groups in data["regions"].values() for g in groups for o in g["outcomes"]]
    require(len(data["regions"]) == 21 and len(outcomes) == 224, "Regional profiles")
    require(all(o["weight"] > 0 for o in outcomes), "Invalid encounter weight")
    wild = {o["item"] for o in outcomes}
    recipes = data["bestiology"]
    evolved = {r["target"] for r in recipes if "target" in r}
    scores = {r["score"]: r["item"] for r in data["tempotons"]}
    require(sorted(scores) == [20, 120, 540, 1160, 1860], "Milestones")
    require(len(wild) == 115 and len(evolved) == 30 and len(recipes) == 59, "Source counts")
    require(wild | evolved | set(scores.values()) | {data["collectionReward"]} == set(deck),
            "Overlapping sources or unobtainable forms")
    spells = {x["spellId"] for x in data["levels"]}
    monsters = {x["id"] for x in data["monsters"]}
    require(all(x["spell"] in spells and x["monster"] in monsters for x in data["deck"]),
            "Dangling summon")
    looks = {x["id"]: int(x["look"][1:].split("|")[0]) for x in data["monsters"]}
    expected = {6992:6915, 7023:6916, 7150:6932, 7151:6933, 7148:6934, 7149:6935}
    require(expected.items() <= looks.items(), "Missing or swapped VII model")
    db = sqlite3.connect(":memory:")
    source = sqlite3.connect(base.resolve().as_uri() + "?mode=ro", uri=True)
    try:
        source.backup(db)
        stage(db, data)
        require(db.execute("pragma quick_check").fetchall() == [("ok",)], "World integrity")
        results = dict(db.execute("select ResultId,SkillId from Recipes where JobId=78"))
        require(all(results.get(r["result"]) == r["skill"] for r in recipes), "Recipe mismatch")
        for mid, model in expected.items():
            look, = db.execute("select Look from MonsterTemplates where Id=?", (mid,)).fetchone()
            require(look.startswith("{" + str(model) + "|"), "Staged VII appearance")
        for mid in data["regions"]:
            raw, = db.execute("select Data from MonsterTemplates where Id=?", (mid,)).fetchone()
            require(not json.loads(raw)["drops"]["Array"], "Duplicate wild drop")
    finally:
        source.close()
        db.close()
    print("OK: 151 forms, 224 outcomes, 59 recipes, 5 milestones, in-memory world")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("base", type=Path)
    parser.add_argument("--missing", type=Path)
    args = parser.parse_args()
    with ZipFile(args.archive) as z:
        verify(build(z, full=True), args.base, args.missing)
