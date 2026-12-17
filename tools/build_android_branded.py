"""Stage all branded FDC products by barcode, using only CalorieContext label fields."""
import argparse
import csv
import io
import math
import sqlite3
from contextlib import closing
from pathlib import Path
from zipfile import ZipFile

from build_android_offline_catalogs import FDC_FIELDS, require_unit


def records(archive, filename):
    path, = (s for s in archive.namelist() if Path(s).name == filename)
    with archive.open(path) as stream, io.TextIOWrapper(stream, "utf-8-sig", newline="") as lines:
        reader = csv.reader(lines)
        next(reader)
        yield from reader


def clean(text):
    return " ".join(text.split())


def amount(text):
    if not text:
        return ""
    n = float(text)
    if not math.isfinite(n) or n < 0:
        return ""
    return str(int(n)) if n.is_integer() else str(n)


def stage(archive, db):
    # The USDA CSV tables are not ordered by FDC ID. Stage in a scratch DB.
    db.executescript("""
        PRAGMA journal_mode=OFF;
        PRAGMA synchronous=OFF;
        PRAGMA cache_size=-280000;
        DROP TABLE IF EXISTS product;
        CREATE TABLE product(id INTEGER PRIMARY KEY, name TEXT, code INTEGER, brand TEXT,
            unit TEXT, serving TEXT, discontinued INTEGER, facts TEXT, published TEXT, household TEXT, ingredients TEXT);
    """)
    names = ((int(row[0]), clean(row[2]), row[4]) for row in records(archive, "food.csv") if row[1] == "branded_food")
    db.executemany("INSERT INTO product(id,name,published) VALUES(?,?,?)", names)
    count, = db.execute("SELECT count(*) FROM product").fetchone()
    print(count, "product names", flush=True)

    def metadata():
        units = {"G": "g", "GRM": "g", "ML": "mL", "MLT": "mL"}
        for row in records(archive, "branded_food.csv"):
            code = row[4].strip()
            # Validate full GTIN lengths and check digits in the app before matching.
            gtin = int(code) if len(code) in (8, 12, 13, 14) and code.isascii() and code.isdecimal() else 0
            unit = units.get(row[8].strip().upper(), "")
            serving = amount(row[7]) if unit else ""
            yield gtin, clean(row[2]) or clean(row[1]), unit, serving, int(bool(row[16])), clean(row[9]), clean(row[5]), int(row[0])
    db.executemany("UPDATE product SET code=?,brand=?,unit=?,serving=?,discontinued=?,household=?,ingredients=? WHERE id=?", metadata())
    if db.execute("SELECT COUNT(*) FROM product WHERE code IS NULL").fetchone()[0]:
        raise ValueError("Missing branded product metadata")
    db.commit()
    print("Product metadata complete", flush=True)
    fields = (*FDC_FIELDS, (1062, "energy_kj", "KJ"))
    units = {int(r[0]): r[2] for r in records(archive, "nutrient.csv")}
    for key, _, unit in fields:
        require_unit(units[key], unit, key)
    columns = {str(key): i for i, (key, _, _) in enumerate(fields)}
    # Store all available nutrients, never substituting zero for a blank.
    # IDs can reappear in later CSV rows, so merge by ID and nutrient.
    ids = {row[0] for row in db.execute("SELECT id FROM product")}
    facts = {}
    for row in records(archive, "food_nutrient.csv"):
        column = columns.get(row[2])
        if column is None:
            continue
        key = int(row[1])
        if key not in ids:
            continue
        value = amount(row[3])
        if not value:
            continue
        if key not in facts:
            facts[key] = [""] * len(fields)
        facts[key][column] = facts[key][column] or value
    print(len(facts), "records with nutrients", flush=True)
    db.executemany("UPDATE product SET facts=? WHERE id=?",
                   ((",".join(data).rstrip(","), key) for key, data in facts.items()))
    db.execute("CREATE INDEX bycode ON product(code,published DESC,id DESC)")
    db.commit()


def export(db, dest):
    rows = db.execute("SELECT code,id,name,brand,unit,serving,discontinued,coalesce(facts,''),published,household,ingredients "
                      "FROM product ORDER BY code,published DESC,id DESC")
    with dest.open("w", encoding="utf-8", newline="\n") as out:
        for row in rows:
            print(*row, sep="\t", file=out)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("archive", type=Path)
    p.add_argument("scratch", type=Path)
    args = p.parse_args()
    args.scratch.mkdir(exist_ok=True, parents=True)
    with ZipFile(args.archive) as archive, closing(sqlite3.connect(args.scratch / "branded.stage.db")) as db:
        stage(archive, db)
        export(db, args.scratch / "branded.tsv")
