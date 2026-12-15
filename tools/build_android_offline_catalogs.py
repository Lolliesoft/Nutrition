"""Build the Android USDA Survey Foods, Foundation Foods, and Canadian Nutrient File assets."""

import argparse
import csv
import io
import json
import unicodedata
from decimal import Decimal, InvalidOperation
from pathlib import Path
from zipfile import ZipFile

from build_android_nutrition import ASSETS, NUTRIENTS


FDC_FIELDS = (
    (1008, "calories_kcal", "KCAL"),
    (1003, "protein_g", "G"),
    (1005, "carbohydrates_g", "G"),
    (1004, "fat_g", "G"),
    *NUTRIENTS,
)
FDC_UNITS = {nutrient_id: unit for nutrient_id, _, unit in FDC_FIELDS}
CNF_CODES = (208, 203, 205, 204, 606, 605, 601, 307, 291, 269, None, 328, 301, 303, 306, 305, 304, 309, 317,
             401, 418, 417, 312, 315)


def member(archive, filename):
    name, = (path for path in archive.namelist() if Path(path).name.casefold() == filename.casefold())
    return archive.read(name)


def canada_rows(archive, filename):
    raw = member(archive, filename)
    try:
        text = raw.decode("utf-8-sig")
    except UnicodeDecodeError:
        text = raw.removeprefix(b"\xef\xbb\xbf").decode("cp1252")
    return csv.DictReader(io.StringIO(text, newline=""))


def unit_name(text):
    normalized = unicodedata.normalize("NFKC", text.strip()).upper().replace("Μ", "U")
    return {
        "GRAM": "G", "MILLIGRAM": "MG", "MICROGRAM": "UG",
        "KILOCALORIE": "KCAL", "KILOJOULE": "KJ",
    }.get(normalized, normalized)


def require_unit(value, expected, description):
    if unit_name(value) != expected:
        raise ValueError(f"Expected {expected} for {description}. Found {value!r}.")


def clean(text):
    return " ".join(text.split())


def amount(value, *, allow_negative=False):
    if value is None or value == "":
        return None
    try:
        numeric = Decimal(value)
    except InvalidOperation as error:
        raise ValueError(f"Unreadable amount {value!r}") from error
    if not numeric.is_finite() or (numeric < 0 and not allow_negative):
        raise ValueError(f"Invalid amount {value!r}")
    return numeric


def format_amount(value):
    if value is None:
        return "-"
    if not value:
        return "0"
    return format(value.normalize(), "f")


def fdc_nutrients(food, expected_units):
    values = {}
    for nutrient in food["foodNutrients"]:
        definition = nutrient["nutrient"]
        nutrient_id = definition["id"]
        if nutrient_id in expected_units:
            require_unit(definition["unitName"], expected_units[nutrient_id], f"USDA nutrient {nutrient_id}")
            if nutrient_id in values:
                raise ValueError(f"USDA food {food['fdcId']} repeats nutrient {nutrient_id}.")
            value = amount(nutrient.get("amount"), allow_negative=True)
            # USDA's subtraction-based carbohydrate calculation can be negative.
            if value is not None and value < 0:
                value = None
            # Foundation uses zero plus a positive LOQ for amounts below quantification.
            values[nutrient_id] = None if value == 0 and amount(nutrient.get("loq")) else value
    return values


def survey_foods(path):
    with ZipFile(path) as archive:
        release = json.loads(member(archive, "surveyDownload.json"), parse_float=Decimal)["SurveyFoods"]
    for food in release:
        if food["dataType"] != "Survey (FNDDS)":
            raise ValueError(f"Unexpected USDA source for food {food['fdcId']}.")
        values = fdc_nutrients(food, FDC_UNITS)
        portions = []
        for portion in sorted(food.get("foodPortions", ()), key=lambda item: item.get("sequenceNumber", 0)):
            label = clean(portion.get("portionDescription", ""))
            grams = amount(portion.get("gramWeight"))
            if label and grams and not label.casefold().startswith(("quantity not specified", "guideline amount")):
                portions.append((label, grams))
        yield food["fdcId"], clean(food["description"]), [values.get(key) for key, _, _ in FDC_FIELDS], portions


def foundation_portions(food):
    household, reference = [], []
    for portion in sorted(food.get("foodPortions", ()), key=lambda item: item.get("sequenceNumber", 0)):
        grams = amount(portion.get("gramWeight"))
        if not grams:
            continue
        unit = clean((portion.get("measureUnit") or {}).get("name", "")).casefold()
        if unit == "racc":
            reference.append(("Reference amount (RACC)", grams))
            continue
        quantity = amount(portion.get("amount"))
        if not unit or not quantity or unit == "paired cooked w":
            continue
        label_unit = {"milliliter": "mL", "tablespoon": "tbsp", "teaspoon": "tsp"}.get(unit, unit)
        modifier = clean(portion.get("modifier") or portion.get("portionDescription") or "")
        label = f"{format_amount(quantity)} {label_unit}"
        if modifier:
            label += f", {modifier}"
        household.append((label, grams))
    return household + reference


def foundation_foods(path):
    # Prefer the specific Atwater calculation, then the general calculation, then legacy energy.
    energy_ids = (2048, 2047, 1008)
    expected_units = FDC_UNITS | {key: "KCAL" for key in energy_ids}
    with ZipFile(path) as archive:
        name, = (name for name in archive.namelist() if name.lower().endswith(".json"))
        release = json.loads(archive.read(name), parse_float=Decimal)["FoundationFoods"]
    for food in release:
        if food["dataType"] != "Foundation":
            raise ValueError(f"Unexpected USDA source for food {food['fdcId']}.")
        values = fdc_nutrients(food, expected_units)
        values[1008] = next((values[key] for key in energy_ids if values.get(key) is not None), None)
        yield food["fdcId"], clean(food["description"]), [values.get(key) for key, _, _ in FDC_FIELDS], foundation_portions(food)


def canadian_foods(path):
    expected_units = {code: field[2] for code, field in zip(CNF_CODES, FDC_FIELDS) if code is not None}
    with ZipFile(path) as archive:
        definitions = {int(row["Nutrient_Code"]): row["Nutrient_Unit"] for row in canada_rows(archive, "Nutrient_Name.csv")}
        for code, expected in expected_units.items():
            require_unit(definitions[code], expected, f"Health Canada nutrient {code}")
        values = {}
        for row in canada_rows(archive, "Nutrient_Amount.csv"):
            code = int(row["Nutrient_Code"])
            if code in expected_units:
                food_values = values.setdefault(int(row["Food_Code"]), {})
                if code in food_values:
                    raise ValueError(f"Canadian food {row['Food_Code']} repeats nutrient {code}.")
                food_values[code] = amount(row["Nutrient_Amount"])
        descriptions = {row["Measure_Code"]: clean(row["Measure_Description_and_Unit_EN"])
                        for row in canada_rows(archive, "Measure_Name.csv")}
        portions = {}
        for row in canada_rows(archive, "Measure_Weight_Conversion.csv"):
            if row["Measure_Type_Code"] != "6":  # Edible household measures.
                continue
            label = descriptions.get(row["Measure_Code"], "")
            # The 2026 release reports grams directly, as documented in the CNF database guide.
            grams = amount(row["Measure_Weight_Conversion"])
            if label and grams:
                portions.setdefault(int(row["Food_Code"]), []).append((label, grams))
        for row in canada_rows(archive, "Food_Name.csv"):
            food_id = int(row["Food_Code"])
            nutrients = values.get(food_id, {})
            yield food_id, clean(row["Food_Description_EN"]), [nutrients.get(code) for code in CNF_CODES], portions.get(food_id, ())


def export_catalog(output, name, foods):
    ids = set()
    portion_count = 0
    with (output / f"{name}.tsv").open("w", encoding="utf-8", newline="\n") as catalog, \
         (output / f"{name}-portions.tsv").open("w", encoding="utf-8", newline="\n") as portions:
        catalog.write("\t".join(("source_id", "description", *(field for _, field, _ in FDC_FIELDS))) + "\n")
        portions.write("source_id\tdescription\tgrams\n")
        for food_id, description, nutrients, measures in sorted(foods, key=lambda food: food[0]):
            if food_id <= 0 or food_id in ids or not description:
                raise ValueError(f"Invalid or duplicate food record {food_id} in {name}.")
            ids.add(food_id)
            catalog.write("\t".join((str(food_id), description, *(format_amount(value) for value in nutrients))) + "\n")
            for label, grams in dict.fromkeys(measures):
                portions.write(f"{food_id}\t{label}\t{format_amount(grams)}\n")
                portion_count += 1
    print(f"{name}: {len(ids):,} foods and {portion_count:,} portions")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("survey_archive", type=Path, help="USDA FNDDS 2021–2023 JSON ZIP")
    parser.add_argument("canada_archive", type=Path, help="Health Canada 2026 Canadian Nutrient File CSV ZIP")
    parser.add_argument("--foundation-archive", type=Path, help="USDA Foundation Foods JSON ZIP")
    parser.add_argument("--output", type=Path, default=ASSETS)
    args = parser.parse_args()
    survey = list(survey_foods(args.survey_archive))
    canada = list(canadian_foods(args.canada_archive))
    foundation = list(foundation_foods(args.foundation_archive)) if args.foundation_archive else []
    export_catalog(args.output, "usda-fndds", survey)
    export_catalog(args.output, "health-canada-cnf", canada)
    if args.foundation_archive:
        export_catalog(args.output, "usda-foundation", foundation)
