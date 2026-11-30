"""Independent SQL checks using exact statements from Store and FoodSearch, not C# runtime tests."""
import sqlite3,re,pathlib,xml.etree.ElementTree as ET
root=pathlib.Path(__file__).resolve().parents[1]; p=root/'src/NutritionDiary.Wpf'
s=(p/'Store.cs').read_text(); f=(p/'FoodSearch.cs').read_text()
fields=re.search(r'const string Fields="([^"]+)"',s)[1]; defs=re.search(r'const string Defs="([^"]+)"',s)[1]; params=re.search(r'const string Params="([^"]+)"',s)[1]
c=sqlite3.connect(':memory:'); c.executescript(re.search(r'Execute\(local,\$"""(.*?)"""\);',s,re.S)[1].replace('{Defs}',defs))
c.execute("insert into entries(day,meal,name,serving,quantity,calories) values('2026-11-27','Breakfast','Old food','g',2,10)")
c.execute("insert into favorites values(7,'Custom')")
for _ in range(2):
 cols={x[1] for x in c.execute('pragma table_info(entries)')}
 for col,sql in re.findall(r'if\(!columns.Contains\("([^"]+)"\)\)Execute\(local,"([^"]+)"\)',s):
  if col not in cols:c.execute(sql)
assert c.execute('select calories,food_id,food_kind from entries').fetchall()==[(10,None,None)]
assert c.execute('select * from favorites').fetchall()==[(7,'Custom')]
insert=re.search(r'\$"(INSERT INTO entries\(day,meal,name,serving,quantity,\{Fields\},food_id,food_kind\) VALUES[^\"]+)"',s)[1].replace('{Fields}',fields).replace('{Params}',params)
a=dict(d='2026-11-28',m='Dinner',name='New food',s='serving',q=1,fid=7,kind='Generic');a.update({f'n{i}':12 if i==0 else None for i in range(10)});c.execute(insert,a)
copy=re.search(r'\$"(INSERT INTO entries\(day,meal,name,serving,quantity,\{Fields\},food_id,food_kind\) SELECT[^\"]+)"',s)[1].replace('{Fields}',fields);c.execute(copy,dict(to='2026-11-29',**{'from':'2026-11-28'}));assert c.execute("select food_id,food_kind,calories,sodium from entries where day='2026-11-29'").fetchall()==[(7,'Generic',12,None)]
add=re.search(r'"(INSERT OR IGNORE INTO favorites[^\"]+)"',s)[1]; remove=re.search(r'"(DELETE FROM favorites WHERE food_id=\$id AND kind=\$k)"',s)[1]
for _ in range(2):c.execute(add,dict(id=7,k='Generic'))
assert c.execute('select count(*) from favorites').fetchone()==(2,)
for _ in range(2):c.execute(remove,dict(id=7,k='Generic'))
assert c.execute('select * from favorites').fetchall()==[(7,'Custom')]
# favorite-driven lookup: index by catalog identity, distinguish custom and catalog ID collisions.
c.execute("attach ':memory:' as diary");c.executescript("create table diary.favorites(food_id integer,kind text,primary key(food_id,kind)); insert into diary.favorites values(7,'Generic'),(7,'Custom'); create table foods(id integer primary key,name text,kind text);");c.execute("insert into foods values(7,'New food','Generic')")
q=re.search(r'\$"(\{select\} FROM diary.favorites a CROSS JOIN foods f\{join\}[^\"]+)"',f)[1].replace('{select}','SELECT f.id,f.name,f.kind').replace('{join}','').replace('{SourceFilter(filter)}','')
assert c.execute(q).fetchall()==[(7,'New food','Generic')];assert any('INTEGER PRIMARY KEY' in row[3] for row in c.execute('explain query plan '+q))
print('PASS: additive migration, repeated migration, legacy nutrient snapshot, new ID, copy identity, idempotent favorites, custom ID collision, indexed favorites list.')
