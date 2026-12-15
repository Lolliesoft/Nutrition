"""Extract Android label nutrients and food-safety evidence from USDA's SR Legacy CSV ZIP."""

import argparse
import csv
import re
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
    (1162, "vitamin_c_mg", "MG"),
    (1178, "vitamin_b12_mcg", "UG"),
    (1177, "total_folate_mcg", "UG"),
    (1098, "copper_mg", "MG"),
    (1101, "manganese_mg", "MG"),
)
MEAT_CATEGORIES = {"0500", "0700", "1000", "1300"}
PROCESSED_MEAT_NAMES = re.compile(
    r"\b(?:bacon|ham|salami|pepperoni|bologna|prosciutto|pastrami|corned beef|jerky|hot\s?dogs?|"
    r"frankfurters?|franks|wieners?|sausages?|bratwurst|chorizo|longaniza)\b"
)
BREWED_COFFEE = re.compile(r"^beverages, coffee, brewed, (breakfast blend|prepared with tap water|espresso, restaurant-prepared)$")
BREWED_TEA = re.compile(
    r"^beverages, tea, (black, brewed, prepared with (tap|distilled) water|green, brewed, regular|oolong, brewed)$"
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


def export_health_evidence(archive_path: Path, catalog_path: Path, output_path: Path) -> int:
    with catalog_path.open(encoding="utf-8", newline="") as catalog:
        ids = {row["fdc_id"] for row in csv.DictReader(catalog, delimiter="\t")}
    with ZipFile(archive_path) as archive:
        categories = {row["id"]: row for row in rows(archive, "food_category.csv")}
        evidence = []
        for food in rows(archive, "food.csv"):
            if food["fdc_id"] not in ids:
                continue
            category = categories[food["food_category_id"]]
            name = food["description"].casefold()
            food_category = ""
            drink = ""
            if category["code"] in MEAT_CATEGORIES and PROCESSED_MEAT_NAMES.search(name):
                food_category = category["description"]
            elif category["code"] in ("1400", "1410"):
                if (category["code"] == "1410" or name.startswith(("alcoholic beverage,", "alcoholic beverages,"))) \
                        and not name.startswith("alcoholic beverage, wine, cooking"):
                    food_category = "Alcoholic Beverages"
                elif BREWED_COFFEE.fullmatch(name):
                    drink = "coffee"
                elif BREWED_TEA.fullmatch(name):
                    drink = "tea"
            if food_category or drink:
                evidence.append((food["fdc_id"], food_category or "-", drink or "-"))
    with output_path.open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output, delimiter="\t", lineterminator="\n")
        writer.writerow(["fdc_id", "food_safety_category", "regular_brewed_drink"])
        writer.writerows(sorted(evidence))
    return len(evidence)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--catalog", type=Path, default=ASSETS / "usda-sr-legacy.tsv")
    parser.add_argument("--output", type=Path, default=ASSETS / "usda-sr-legacy-facts.tsv")
    parser.add_argument("--health-output", type=Path, default=ASSETS / "usda-sr-legacy-evidence.tsv")
    args = parser.parse_args()
    count = export_facts(args.archive, args.catalog, args.output)
    print(f"Exported Nutrition Facts for {count:,} USDA foods.")
    evidence_count = export_health_evidence(args.archive, args.catalog, args.health_output)
    print(f"Exported food-safety evidence for {evidence_count:,} USDA foods.")
