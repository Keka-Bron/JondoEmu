"""Optional Osatopia trainer and Mobedex data for a local season catalogue."""
import json
from pathlib import Path
from zipfile import ZipFile
import argparse


def extend(z, data):
    from osatopia_catalogue import read as eight, BASE
    from osatopia_vii import read as seven, read_json
    if data["revision"] != z.comment.decode():
        raise ValueError("Wrong season archive")
    vii = data.get("season") == 7
    read = seven if vii else eight
    spells, levels = read(z, "Spells"), read(z, "SpellLevels")
    classes = list(read(z, "CustomModeBreedSpells").values())
    if len(classes) != (77 if vii else 105):
        raise ValueError("Unexpected class spell list")
    data["trainers"] = classes
    present = {s["id"] for s in data["spells"]}
    # These shared support spells are already in the 3.6 SQLite and Unity catalogues.
    present.update((23656,23324))
    pending = {c["id"] for c in classes}
    while pending:
        sid = pending.pop()
        if sid in present:
            continue
        present.add(sid)
        spell = spells[sid]
        data["spells"].append(spell)
        for lid in spell["spellLevels"]:
            level = levels[lid]
            data["levels"].append(level)
            for effect in level["effects"] + level["criticalEffect"]:
                sub = effect["diceNum"]
                if (effect["effectId"] in (792,1160,1045,1091,400,1017,402,1018,2794,2960,290,281,292,280)
                        and not effect.get("forClientOnly") and sub >= 21000 and sub in spells):
                    pending.add(sub)
    if not vii:
        bonuses = read(z,"Alterations")
        present_ids = {row["id"] for row in data["alterations"]}
        data["alterations"].extend(bonuses[i] for i in range(32,50) if i not in present_ids)
    # Resolve map names from this season, since subarea ids can be retired or reused.
    areas = read(z, "SubAreas")
    lang_path = "C/translations_json/i18n_fr"
    fr = read_json(z, lang_path) if vii else json.loads(z.read(BASE.split("B/entities_json/")[0]+lang_path+".json"))
    monsters = {row["id"]:row for row in data["monsters"]}
    regions = dict(data.get("regions", {}))
    if not vii:
        regions["7557"] = data["variants"]
    habitats = {}
    for monster, pools in regions.items():
        labels = {fr.get(str(areas[a]["nameId"])) for a in monsters[int(monster)]["subareas"] if a in areas}
        for pool in pools:
            for outcome in pool["outcomes"]:
                habitats.setdefault(str(outcome["item"]),set()).update(filter(None, labels))
    data["habitatNames"] = {k:sorted(names) for k,names in habitats.items() if names}
    ids = {x["item"] for x in data["deck"]}
    data["mobedex"] = sorted((x for x in read(z, "Modsters").values() if x["itemId"] in ids),
                            key=lambda x:x["order"])
    texts = {str(k):v for k,v in data["translations"].items()}
    keys = {str(s[k]) for s in data["spells"]+data["alterations"] for k in ("nameId","descriptionId")}
    for lang in ("fr","en","es","pt"):
        path = "C/translations_json/i18n_"+lang
        table = read_json(z,path) if vii else json.loads(z.read(BASE.split("B/entities_json/")[0]+path+".json"))
        for k in sorted(keys):
            if k != "0" and table.get(k):
                texts.setdefault(k,{})[lang] = table[k]
    data["translations"] = {k:v for k,v in texts.items() if "fr" in v}
    for row in data["spells"]:
        for key in ("nameId","descriptionId"):
            if 0 < row[key] < 100000000 and str(row[key]) in data["translations"]:
                row[key] += 100000000


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("archive","catalogue","output"):
        parser.add_argument(key,type=Path)
    args = parser.parse_args()
    data = json.loads(args.catalogue.read_bytes())
    with ZipFile(args.archive) as source:
        extend(source,data)
    with args.output.open("x", encoding="utf-8") as out:
        json.dump(data,out,allow_nan=False,ensure_ascii=False,separators=(",",":"))
