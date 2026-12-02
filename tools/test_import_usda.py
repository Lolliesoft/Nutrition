"""Synthetic CSV fixture; no claim to actual USDA food values."""
import tempfile, pathlib, zipfile, sqlite3, shutil
from contextlib import closing
from import_usda import import_zip, ROOT, BASE
with tempfile.TemporaryDirectory() as d:
    d=pathlib.Path(d); dbpath=d/'catalog.sqlite'; shutil.copy2(ROOT/'src/NutritionDiary.Wpf/Data/catalog.sqlite',dbpath)
    archive=d/'fixture.zip'
    with zipfile.ZipFile(archive,'w') as z:
        z.writestr('fixture/food.csv','fdc_id,data_type,description,food_category_id,publication_date\n123,branded_food,Test cereal,1,2026-10-29\n124,foundation_food,Test fruit,1,2026-10-29\n125,foundation_food,No energy,1,2026-10-29\n')
        z.writestr('fixture/food_category.csv','id,description\n1,Fruit\n')
        z.writestr('fixture/branded_food.csv','fdc_id,brand_name,brand_owner,branded_food_category,serving_size,serving_size_unit,household_serving_fulltext,gtin_upc,ingredients,market_country\n123,Test Brand,,Cereal,30,g,1 cup,036000291452,"Milk, oats, ""crème""",United States\n')
        z.writestr('fixture/food_nutrient.csv','fdc_id,nutrient_id,amount\n123,1008,400\n123,1003,10\n123,1093,250\n123,1235,36\n123,1092,0\n123,1091,-2\n124,2048,90\n124,1005,22\n124,1092,285\n124,1091,18\n124,2000,12\n125,1003,1\n125,1092,50\n')
    with closing(sqlite3.connect(dbpath)) as db, db:
        db.execute('PRAGMA foreign_keys=ON')
        db.execute('CREATE TABLE product_metadata(food_id INTEGER PRIMARY KEY REFERENCES foods(id),gtin TEXT,published TEXT)')
        import_zip(db,archive);import_zip(db,archive)
        assert db.execute('SELECT count(*) FROM foods WHERE id>=?',(BASE,)).fetchone()==(2,)
        assert db.execute('SELECT calories,protein,sodium,sugar FROM foods WHERE id=?',(BASE+123,)).fetchone()==(400,10,250,None)
        assert db.execute('SELECT calories FROM foods WHERE id=?',(BASE+124,)).fetchone()==(90,)
        assert db.execute('SELECT f.calories*s.amount/f.reference FROM foods f JOIN servings s ON f.id=s.food_id WHERE f.id=? AND s.ordinal=0',(BASE+123,)).fetchone()==(120,)
        assert db.execute('SELECT count(*) FROM foods WHERE id<?',(BASE,)).fetchone()==(62263,)
        assert db.execute('SELECT count(*) FROM catalog_tree WHERE library="food" AND item_id=?',(BASE+123,)).fetchone()==(1,)
        assert db.execute('SELECT food_id,gtin,published,ingredients,market_country FROM product_metadata').fetchall()==[
            (BASE+123, '00036000291452', '2026-10-29', 'Milk, oats, "crème"', 'United States')]
        assert db.execute('SELECT food_id,added_sugars,potassium,phosphorus,published FROM usda_nutrient_values ORDER BY food_id').fetchall()==[
            (BASE+123, 36, 0, None, '2026-10-29'), (BASE+124, None, 285, 18, '2026-10-29')]
        assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
        assert not db.execute('PRAGMA foreign_key_check').fetchone()
print('PASS: synthetic USDA CSV import, product labels, repeat import, missing nutrients, serving conversion, legacy data and tree integrity.')
