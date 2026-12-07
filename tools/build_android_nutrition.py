"""Extract the additional Android label nutrients from USDA's SR Legacy CSV ZIP."""

import argparse
import csv
from pathlib import Path
from zipfile import ZipFile

from import_usda import number, rows

ASSETS = Path(__file__).resolve().parents[1] / "src/CalorieContext.Mobile/Resources/Raw"
NUTRIENTS = (
    (1258, "saturated_fat_g", "G"),
    (1257, "trans_fat_g", "G"),
    (1253, "cholesterol_mg", "MG"),
    (1093, "sodium_mg", "MG"),
    (1079, "fiber_g", "G"),
    (2000, "total_sugars_g", "G"),
    (1235, "added_sugars_g", "G"),
    (1114, "vitamin_d_mcg", "UG"),
    (1087, "calcium_mg", "MG"),
    (1089, "iron_mg", "MG"),
    (1092, "potassium_mg", "MG"),
    (1091, "phosphorus_mg", "MG"),
    (1090, "magnesium_mg", "MG"),
    (1095, "zinc_mg", "MG"),
    (1103, "selenium_mcg", "UG"),
)


def export_facts(archive_path: Path, catalog_path: Path, output_path: Path) -> int:
    with catalog_path.open(encoding="utf-8", newline="") as catalog:
        food_ids = [row["fdc_id"] for row in csv.DictReader(catalog, delimiter="\t")]

    with ZipFile(archive_path) as archive:
        legacy_foods = {row["fdc_id"] for row in rows(archive, "food.csv") if row["data_type"] == "sr_legacy_food"}
        if not food_ids or not legacy_foods.issuperset(food_ids):
            raise ValueError("Use the SR Legacy archive that matches the Android catalog.")
        units = {int(row["id"]): row["unit_name"] for row in rows(archive, "nutrient.csv")}
        expected_units = {nutrient_id: unit for nutrient_id, _, unit in NUTRIENTS}
        for nutrient_id, unit in expected_units.items():
            if units.get(nutrient_id) != unit:
                raise ValueError(f"Unexpected unit for USDA nutrient {nutrient_id}.")

        amounts = {}
        for row in rows(archive, "food_nutrient.csv"):
            food_id = row["fdc_id"]
            nutrient_id = int(row["nutrient_id"])
            if food_id in legacy_foods and nutrient_id in expected_units and number(row["amount"]) is not None:
                amounts.setdefault(food_id, {}).setdefault(nutrient_id, row["amount"])

    with output_path.open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output, delimiter="\t", lineterminator="\n")
        writer.writerow(["fdc_id", *(name for _, name, _ in NUTRIENTS)])
        for food_id in food_ids:
            facts = amounts.get(food_id, {})
            writer.writerow([food_id, *(facts.get(nutrient_id, "-") for nutrient_id, _, _ in NUTRIENTS)])
    return len(food_ids)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--catalog", type=Path, default=ASSETS / "usda-sr-legacy.tsv")
    parser.add_argument("--output", type=Path, default=ASSETS / "usda-sr-legacy-facts.tsv")
    args = parser.parse_args()
    count = export_facts(args.archive, args.catalog, args.output)
    print(f"Exported Nutrition Facts for {count:,} USDA foods.")
