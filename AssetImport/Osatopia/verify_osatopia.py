"""Rebuild two isolated quest configurations from the current Jondo checkout.

Usage: python verify_osatopia.py REPO ARCHIVE_VII ARCHIVE BASE_DB CLIENT
Nothing is installed. REPO is a Jondo checkout without any season installed.
"""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
DATA = ("content/npcs/barters.json", "content/quests/objectives.json", "content/quests/criteria.json",
        "content/interactives/teleports.json", "content/interactives/workshops.json",
        "content/npcs/dialogues.json", "content/npcs/spawns.json",
        "content/fights/npc_fights.json", "datos/quests_3.6.10.10.json",
        "datos/alterations_3.6.10.11.json", "datos/breed_looks.json")


def run(tool, *args):
    subprocess.run([sys.executable, "-B", str(HERE / tool), *map(str, args)], check=True)


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def check_tempoton(db, name_id):
    reward = db.execute("SELECT NameId, Type, Data FROM ItemTemplates WHERE Id=20763").fetchall()
    need(len(reward) == 1 and reward[0][:2] == (name_id, 131), "Missing Tempoton")
    data = json.loads(reward[0][2])
    need(data["iconId"] == 148014 and data["exchangeable"] is False, "Wrong token or binding")
    rid, = data["possibleEffects"]["Array"]
    effects = db.execute("SELECT EffectId FROM ItemEffects WHERE Rid=?", (rid["rid"],)).fetchall()
    need(effects == [(981,)], "Missing account binding")


def need(ok, what):
    if not ok:
        raise ValueError(what)


def check_signatures(signatures):
    original = read(HERE / "overlays.json")
    restored = read(HERE / "overlays-restorations.json")
    need(len(original) == 14 and len(restored) == 5 and restored.keys() < original.keys(),
         "Invalid overlay reference set")
    # Match the entire pair of worlds. Per-file alternatives could hide a partial upgrade.
    league = read(HERE / "overlays-league.json")
    if signatures == original | league:
        return "league"
    if signatures == original:
        return "original"
    if signatures == original | restored:
        return "restorations"
    # Upstream a1db92e1 includes additional dialogues and NPC placements.
    hosted = {
        "VII/content/npcs/dialogues.json": "77913eda74438bb6dcb754f349550f9e84ae147bfbb936cf8c3d8841ddd91278",
        "VIII/content/npcs/dialogues.json": "70f0eba5794ded44b190660a2b73bf07ae33d382b7265f0ef56dc36bff6b8f6b",
        "VIII/content/npcs/spawns.json": "4722e723738c46a7c92307d201ebf8c4e537c44526035543a8149d6c8cc1ac38",
    }
    if signatures == original | restored | league | hosted:
        return "hosted-league"
    ivory = {
        "VII/content/npcs/spawns.json": "61872ab09246f3de409ba39a589880ae5e54ac83bea135dc0e617c30f9fdee55",
        "VIII/content/npcs/spawns.json": "e374a9b8cb1dc69086293cc4b3f8760fcd6df8831e4b24fc379506fd5e87c8b5",
    }
    if signatures == original | restored | ivory:
        return "ivory"
    upgraded = {
        "VIII/content/npcs/spawns.json": "1105a9743a0c71148cda5a2eeaec65372e9dfaae2292a5982b566a802fddea5b",
        "VIII/content/npcs/dialogues.json": "c8ad8693852e533c7adb35c248df0dbf4825f0c45c7ad3945c2a1b3bb61039d1",
    }
    if signatures == original | restored | ivory | league | upgraded:
        return "ivory-league"
    raise ValueError("Generated data differs from every complete QA reference")


def verify(repo, archive_vii, archive, base_db, client):
    with tempfile.TemporaryDirectory(prefix="osatopia-check-") as directory:
        work = Path(directory)
        checkout = work / "source"
        for file in DATA:
            target = checkout / file
            need(target.resolve().is_relative_to(checkout.resolve()), "Unexpected path")
            target.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(repo / file, target)
        catalog = work / "season.json"
        looks = checkout / "datos/breed_looks.json"
        vii = work / "vii.json"
        run("osatopia_vii.py", archive_vii, vii, "--breed-looks", looks)
        first = read(vii)
        need(len(first["spells"]) == len(first["levels"]) == 20, "Expected 20 starter spells")
        changes = first["bodyScales"]
        need([(s["id"],s["flash"],s["unity"]) for s in changes] == [(5552,125,48)], "Orsaine scale")
        early = work / "seven.db"
        run("osatopia_stage.py", base_db, vii, early)
        db7 = sqlite3.connect(early.resolve().as_uri() + "?mode=ro", uri=True)
        try:
            check_tempoton(db7, 100782872)
            need(db7.execute("select Look from NpcTemplates where id=5552").fetchone()[0] ==
                 next(p["look"] for p in first["npcs"] if p["id"]==5552), "Wrong NPC look")
            for row in first["spells"]:
                need(db7.execute("select count(*) from SpellLevels where SpellId=?",
                     (row["id"],)).fetchone() == (1,), "Missing starter spell")
            need(db7.execute("select count(*) from OsatopiaTeam").fetchone()==(0,), "Team not empty")
        finally:
            db7.close()
        run("osatopia_deck.py", archive, catalog, "--breed-looks", looks)
        data = read(catalog)
        need(len(data["teams"]) == 19 and len(data["npcs"]) == 71, "Unexpected catalogue")
        run("osatopia_check.py", archive, catalog, client, work / "audit")
        report = read(work / "audit/dependances-osatopia.json")
        need(len(report["VII"]) == 4 and len(report["VIII"]) == 224, "Unexpected dependencies")
        need({(p["spell"],p["monster"]) for p in report["VII"]} ==
             {(p["spell"],p["monster"]) for p in first["deck"]}, "Mismatched VII imports")
        print("All four missing species supplied by the separate VII archive")
        need(all(p["spellImported"] for p in report["VIII"]), "Missing invocation spell")
        for season in (first, data):
            grades = {(m["id"], g["grade"]): g["bonusCharacteristics"]
                      for m in season["monsters"] for g in m["grades"]}
            for form in season["deck"]:
                for rank in form["grades"]:
                    for choice in rank["choices"]:
                        bonus = grades[form["monster"], choice["grade"]]
                        need(all(bonus[name] == 100 for name in (
                            "lifePoints", "strength", "intelligence", "chance", "agility",
                            "tackleEvade", "tackleBlock", "bonusEarthDamage", "bonusFireDamage",
                            "bonusWaterDamage", "bonusAirDamage")), "Different inheritance in playable grade")
                        need(all(bonus[name + "Resistance"] == 50 for name in (
                            "earth", "fire", "water", "air", "neutral")), "Different resistance inheritance")
        spiritites = {a["id"]: [e["diceNum"] for e in a["possibleEffects"] if e["effectId"] == 2812]
                      for a in data["alterations"] if 400 <= a["id"] <= 405}
        need(spiritites == {400+i: [5*(i+1)] for i in range(6)}, "Unexpected Spiritite bonus")
        deck = data["deck"]
        need(len(deck) == 224 and len(set(f["monster"] for f in deck)) == 112, "Deck size differs")
        need({(p["item"], p["spell"], p["monster"]) for p in report["VIII"]} ==
             {(p["item"], p["spell"], p["monster"]) for p in deck}, "Inconsistent deck")
        for form in deck:
            need([rank["min"] for rank in form["grades"]] == [1, 60, 150], "Unexpected level")
        import_ids = {row["id"] for row in data["spells"]}
        nested = {effect["diceNum"] for row in data["levels"]
                  for effect in row["effects"] + row["criticalEffect"]
                  if effect["effectId"] in (400, 401, 402)}
        need({27671, 27672} <= nested <= import_ids, "Missing trap or glyph effect")
        db = work / "test.db"
        run("osatopia_stage.py", base_db, catalog, db, "--test-incarnam")
        con = sqlite3.connect(db.resolve().as_uri() + "?mode=ro", uri=True)
        try:
            check_tempoton(con, 782872)
            need(con.execute("pragma quick_check").fetchone() == ("ok",), "Bad world database")
            need(con.execute("select count(*) from OsatopiaTeam").fetchone() == (0,),
                 "New team table missing or prepopulated")
            for spell in nested:
                rows = con.execute(
                    "SELECT Grade, EffectsJson FROM SpellLevels WHERE SpellId=? ORDER BY Grade",
                    (spell,)).fetchall()
                expected = sorted(r["grade"] for r in data["levels"] if r["spellId"] == spell)
                need([r[0] for r in rows] == expected and all(json.loads(r[1]) for r in rows),
                     "Missing effects in SQLite for " + str(spell))
            print("Checked", len(nested), "secondary glyph and trap spells in SQLite")
            for row in data["levels"]:
                effects = con.execute(
                    "SELECT EffectsJson, CriticalEffectsJson FROM SpellLevels WHERE Id=? AND SpellId=?",
                    (row["id"], row["spellId"])).fetchone()
                need(effects is not None, "Missing spell level")
                for key, raw in zip(("effects", "criticalEffect"), effects, strict=True):
                    applied = json.loads(raw)
                    expected = [e["effectUid"] for e in row[key] if not e.get("forClientOnly")]
                    need(not any(e.get("forClientOnly") for e in applied), "Client effect on server")
                    need([e["effectUid"] for e in applied] == expected, "Missing or reordered server effect")
                    if row["spellId"] == 27076 and row["grade"] == 3 and key == "effects":
                        need([e["effectId"] for e in applied].count(1048) == 1, "Duplicate HP cost")
            print("Verified server effects at", len(data["levels"]), "spell levels")
            fixtures = [m for m, raw in con.execute(
                "select MapId,MembersJson from MapMobs where mapid in (153878787,153354240,153880835)")
                if json.loads(raw) == [dict(id=7557, grade=0, level=1)]]
            need(153878787 in fixtures, "No test group on the capture map")
        finally:
            con.close()
        signatures = {}
        for season, tool, count in (("VII", "osatopia_vii_preview.py", 4),
                                    ("VIII", "osatopia_content.py", 10)):
            dest = work / season
            run(tool, checkout, vii if season=="VII" else catalog, dest)
            generated = sorted(dest.rglob("*.json"))
            need(len(generated) == count, "Wrong number of generated files for " + season)
            for path in generated:
                key = season + "/" + path.relative_to(dest).as_posix()
                canonical = json.dumps(read(path), sort_keys=True, separators=(",", ":"))
                signatures[key] = hashlib.sha256(canonical.encode()).hexdigest()
        need(len(data["bodyScales"]) == 34, "VIII scaling changed")
        for a in data["bodyScales"] + changes:
            need(abs(a["flash"]*a["referenceUnity"]/a["referenceFlash"]-a["unity"]) <= 0.5,
                 "Inconsistent scale")
        tree = read(work / "VII/content/npcs/dialogues.json")["dialogues"]
        for room in (241439745,241441793,241443329):
            grants = {d["npc"]:(x["gives"],x["alsoGives"][0]) for d in tree
                      if d.get("map")==room and d["npc"] in range(6786,6790)
                      for line in d["lines"] for x in line["choices"] if x.get("completes")==18601}
            need(grants == {6786:(27206,26830),6787:(27208,26824),6788:(27209,26828),
                            6789:(27207,26826)}, "Starter rewards")
        tree = read(work / "VIII/content/npcs/dialogues.json")["dialogues"]
        for room in (241441793,241443329):
            grants = {d["npc"]:x["gives"] for d in tree if d.get("map")==room
                      for line in d["lines"] for x in line["choices"]
                      if x.get("quest")==2490 and x.get("afterObjective")==18988
                      and x.get("beforeObjective")==x.get("completes")==18989}
            need(grants == {7197:28700,7198:28702,7199:28704,7200:28706}, "VIII starter rewards")
        reference = check_signatures(signatures)
        print(f"OK: 14 generated JSON files and 2 SQLite worlds ({reference}).")
        print("This checks reconstruction only. It does not start the client or verify gameplay.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("repo", "archive_vii", "archive", "base_db", "client"):
        parser.add_argument(key, type=Path)
    verify(**vars(parser.parse_args()))
