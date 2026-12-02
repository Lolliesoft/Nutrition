import csv, gzip, pathlib, tempfile, sqlite3, shutil, zipfile
from contextlib import closing
from update_catalog import update, import_cnf, import_off, import_rest, CNF_BASE, OFF_BASE, REST_BASE, FIELDS, usda_url
from import_usda import ROOT
import update_catalog as u
from unittest.mock import patch
import io
with patch.object(u,'request',return_value=io.BytesIO(b'<a href="/fdc-datasets/FoodData_Central_csv_2026-04-30.zip">older</a><a href="/fdc-datasets/FoodData_Central_csv_2026-10-29.zip">latest</a>')):
    assert usda_url().endswith('2026-10-29.zip')
with tempfile.TemporaryDirectory() as tmp:
    d=pathlib.Path(tmp);cat=d/'catalog.sqlite';shutil.copy2(ROOT/'src/NutritionDiary.Wpf/Data/catalog.sqlite',cat)
    cnf=d/'cnf.zip'
    with zipfile.ZipFile(cnf,'w') as z:
        z.writestr('food_name.csv','Food_Code,Food_Description_EN,CNF_Food_Group_Code\n123,Test Canadian food,1\n')
        z.writestr('cnf_food_group.csv','CNF_Food_Group_Code,CNF_Food_Group_Description_EN\n1,Test group\n')
        z.writestr('nutrient_name.csv','Nutrient_Code,Nutrient_Unit\n208,Calorie\n307,mg\n203,Gram\n306,Milligram\n305,Milligram\n')
        z.writestr('nutrient_amount.csv','Food_Code,Nutrient_Code,Nutrient_Amount\n123,208,89\n123,307,10\n123,203,2\n123,306,0\n123,305,42\n')
    off=d/'off.csv.gz'
    with gzip.open(off,'wt',encoding='utf-8') as f:f.write('code\tproduct_name\tcountries_tags\tenergy-kcal_100g\tsodium_100g\tserving_size\n0012345\tTest snack\ten:canada\t300\t0.25\t30 g\n0012346\tTest drink\ten:canada\t40\t0.1\t250 ml\n0012347\tFrance only\ten:france\t100\t0.1\t30 g\n')
    rest=d/'rest.csv'
    with rest.open('w',newline='') as f:
        w=csv.writer(f);w.writerow(['source_id','restaurant','name','source_url','serving_g']+FIELDS);w.writerow(['test','Test restaurant','Test meal','https://example.org/label',200,500,50,20,30,5,2,50,500,3,30])
    for _ in range(2):
        update(cat,'CNF',cnf,import_cnf);update(cat,'OFF',off,import_off);update(cat,'Restaurant',rest,import_rest)
    with closing(sqlite3.connect(cat)) as db:
        assert db.execute('select count(*) from foods').fetchone()==(62266,)
        assert db.execute('select calories,sodium,protein,sugar from foods where id=?',(CNF_BASE+123,)).fetchone()==(89,10,2,None)
        assert db.execute('select potassium,phosphorus from catalog_nutrient_values where food_id=?',(CNF_BASE+123,)).fetchone()==(0,42)
        assert db.execute('select calories,sodium from foods where id=?',(OFF_BASE+12345,)).fetchone()==(300,250)
        assert db.execute('select calories,sodium from foods where id>=?',(REST_BASE,)).fetchone()==(250,250)
        assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
    prev=cat.read_bytes()
    try:update(cat,'Bad',rest,lambda *args:0)
    except ValueError:pass
    else:raise AssertionError('Expected failure')
    assert cat.read_bytes()==prev
    assert cat.with_suffix('.before-update.sqlite').exists()
print('PASS: synthetic multi-source imports, stable IDs, repeat imports, source filtering, sodium conversion, serving scaling, atomic failure, backup, USDA link discovery.')
