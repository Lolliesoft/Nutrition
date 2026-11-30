"""Offline SQL verification for 0.5.5; no user databases are opened."""
import sqlite3, tempfile, pathlib, hashlib, re, xml.etree.ElementTree as ET
from contextlib import closing
root=pathlib.Path(__file__).resolve().parents[1]
seed=root/'src/NutritionDiary.Wpf/Data/catalog.sqlite'
before=hashlib.sha256(seed.read_bytes()).hexdigest()
with closing(sqlite3.connect(seed.as_uri()+'?mode=ro',uri=True)) as c:
    assert c.execute('pragma integrity_check').fetchone()[0]=='ok'
    assert c.execute('select count(*) from foods').fetchone()[0]==62263
with tempfile.TemporaryDirectory() as d:
    cat=pathlib.Path(d)/'catalog.sqlite'; idx=pathlib.Path(d)/'index.sqlite'; diary=pathlib.Path(d)/'diary.sqlite'
    fields='calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium'.split(',')
    with closing(sqlite3.connect(cat)) as c, c:
        c.executescript('CREATE TABLE foods(id INTEGER PRIMARY KEY,name TEXT,kind TEXT,unit TEXT,reference REAL,'+','.join(f+' REAL' for f in fields)+'); CREATE TABLE metadata(key TEXT PRIMARY KEY,value TEXT); INSERT INTO foods(id,name,kind,unit,reference,calories) VALUES(10000000001,\'Test cereal\',\'Branded\',\'g\',100,200),(10000000002,\'Test cereal revised\',\'Branded\',\'g\',100,250),(20000000001,\'Test cereal generic\',\'Generic\',\'g\',100,200);')
        schema=re.search(r'w.Exec\("(CREATE TABLE IF NOT EXISTS product_metadata[^"\n]+)"\)',(root/'src/NutritionDiary.Wpf/CatalogUpdater.cs').read_text()).group(1)
        c.executescript(schema)
        c.executemany('insert into product_stage values(?,?,?)',[(10000000001,'00036000291452','2024-01-01'),(10000000002,'00036000291452','2026-01-01'),(10000000003,'00036000291452','2026-01-01')])
        sql=re.search(r'w.Exec\("(INSERT INTO product_metadata\(food_id,gtin,published\)[^"\n]+)"\)',(root/'src/NutritionDiary.Wpf/CatalogUpdater.cs').read_text()).group(1)
        c.execute(sql); c.execute(sql)
        assert c.execute('select count(*) from product_metadata').fetchone()[0]==2
        assert c.execute('select sum(calories) from foods').fetchone()[0]==650
    with closing(sqlite3.connect(idx)) as c, c:
        c.execute('attach database ? as src',(str(cat),));c.execute('create virtual table food_fts using fts5(name)');c.execute('insert into food_fts(rowid,name) select id,name from src.foods')
    with closing(sqlite3.connect(diary)) as c, c:
        c.executescript("create table favorites(food_id integer,kind text);create table recent_foods(food_id integer,kind text,name text,used integer);insert into favorites values(10000000001,'Branded');insert into recent_foods values(10000000001,'Branded','Test cereal',1);")
    with closing(sqlite3.connect(cat.as_uri()+'?mode=ro',uri=True)) as c:
        c.execute('pragma query_only=on');c.execute('attach database ? as idx',(str(idx),));c.execute('attach database ? as diary',(str(diary),));
        select='SELECT f.id,f.name,f.kind,f.unit,f.reference,'+','.join('f.'+x for x in fields)+',m.gtin,m.published'
        q=select+' FROM product_metadata m JOIN foods f ON f.id=m.food_id WHERE m.gtin=$code ORDER BY m.published DESC,f.id DESC LIMIT 500'
        rows=c.execute(q,{'code':'00036000291452'}).fetchall();assert [r[0] for r in rows]==[10000000002,10000000001];assert rows[0][15]=='00036000291452';assert rows[0][16]=='2026-01-01'
        plan=c.execute('explain query plan '+q,{'code':'00036000291452'}).fetchall();assert any('product_gtin' in x[3] for x in plan),plan
        join=' LEFT JOIN product_metadata m ON m.food_id=f.id'
        assert len(c.execute(select+' FROM idx.food_fts JOIN foods f ON f.id=food_fts.rowid'+join+' WHERE food_fts MATCH $m ORDER BY rank LIMIT 2000',{'m':'"test"* AND "cereal"*'}).fetchall())==3
        assert len(c.execute(select+' FROM foods f'+join+' WHERE 1=1 AND instr(lower(f.name),lower($w0))>0 ORDER BY f.name COLLATE NOCASE LIMIT 2000',{'w0':'cereal'}).fetchall())==3
        assert len(c.execute(select+' FROM diary.recent_foods h JOIN foods f ON f.id=h.food_id AND f.kind=h.kind AND f.name=h.name'+join+' WHERE 1=1 ORDER BY h.used DESC LIMIT 500').fetchall())==1
        assert len(c.execute(q.replace(' ORDER BY',' AND EXISTS (SELECT 1 FROM diary.favorites a WHERE a.food_id=f.id AND a.kind=f.kind) ORDER BY'),{'code':'00036000291452'}).fetchall())==1
        assert c.execute('pragma integrity_check').fetchone()[0]=='ok'
for f in list(root.rglob('*.xaml'))+list(root.rglob('*.csproj')): ET.parse(f)
assert hashlib.sha256(seed.read_bytes()).hexdigest()==before
print('PASS: seed integrity/count, metadata merge/idempotence, orphan exclusion, nutrient preservation, indexed exact GTIN query, FTS/fallback/recent/favorites joins, project XML.')
print('Barcode query plan:', plan)
