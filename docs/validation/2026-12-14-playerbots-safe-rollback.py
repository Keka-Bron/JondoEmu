#!/usr/bin/env python3
"""Rollback only playerbot name migrations and seeded starter gear, not real player progress.

Run with --execute only while the affected game service is STOPPED. The command
makes an independent SQLite backup first and never removes ordinary user gear.
"""
import argparse
import datetime
import pathlib
import shutil
import sqlite3
import subprocess
import sys

def has_table(db, name):
    return db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?",
                      (name,)).fetchone() is not None

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--db", type=pathlib.Path,
        default=pathlib.Path("/opt/dofus-pts/shared/bases/world.db"))
    parser.add_argument("--backup-directory", type=pathlib.Path,
        default=pathlib.Path("/opt/dofus-pts/backups"))
    parser.add_argument("--execute", action="store_true")
    args = parser.parse_args()
    dbfile = args.db.resolve(strict=True)
    if args.execute:
        service = subprocess.run(["systemctl", "is-active", "dofus-pts.service"],
                                 capture_output=True, text=True, check=False)
        if service.returncode == 0 and service.stdout.strip() == "active":
            raise RuntimeError("Stop only dofus-pts.service before modifying bot accounts.")
    uri = dbfile.as_uri() + ("?mode=rw" if args.execute else "?mode=ro")
    with sqlite3.connect(uri, uri=True, timeout=30) as db:
        names = db.execute("SELECT CharacterId, OriginalName, DisplayName "
             "FROM PlayerbotNameMigration").fetchall() if has_table(db,"PlayerbotNameMigration") else []
        items = db.execute("SELECT CharacterId, ItemUid "
             "FROM PlayerbotStarterKitItems").fetchall() if has_table(db,"PlayerbotStarterKitItems") else []
        print("Saved name migrations:", len(names), "Starter item tags:", len(items))
        if not args.execute:
            print("DRY RUN ONLY: no changes were made.")
            return 0
        args.backup_directory.mkdir(parents=True, exist_ok=True)
        suffix = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
        snapshot = args.backup_directory / ("before-playerbot-rollback-" + suffix + ".db")
        if snapshot.exists():
            raise RuntimeError("Refusing to overwrite an existing backup.")
        with sqlite3.connect(str(snapshot)) as backup:
            db.backup(backup)
        snapshot.chmod(0o600)
        print("Backup stored:", snapshot)
        names_updated = 0
        items_deleted = 0
        db.execute("BEGIN IMMEDIATE")
        for character, old_name, new_name in names:
            row = db.execute("SELECT Name FROM Characters WHERE Id=?", (character,)).fetchone()
            if row is None or row[0] != new_name:
                continue
            collision = db.execute("SELECT 1 FROM Characters WHERE Name=? AND Id != ?",
                                   (old_name, character)).fetchone()
            if collision:
                raise RuntimeError("Old bot name is now occupied. Rollback aborted atomically.")
            db.execute("UPDATE Characters SET Name=? WHERE Id=? AND Name=?",
                       (old_name, character, new_name))
            names_updated += 1
        for character, uid in items:
            cur = db.execute("DELETE FROM CharacterItems WHERE CharacterId=? AND Uid=?",
                             (character, uid))
            items_deleted += cur.rowcount
        if has_table(db,"PlayerbotStarterKit"):
            db.execute("DELETE FROM PlayerbotStarterKit")
        if has_table(db,"PlayerbotStarterKitItems"):
            db.execute("DELETE FROM PlayerbotStarterKitItems")
        if has_table(db,"PlayerbotNameMigration"):
            db.execute("DELETE FROM PlayerbotNameMigration")
        db.commit()
        print("Rolled back bot names:", names_updated,
              "and initial bot-only items:", items_deleted)
    return 0

if __name__ == "__main__":
    sys.exit(main())
