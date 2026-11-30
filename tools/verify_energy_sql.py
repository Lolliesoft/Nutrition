"""SQLite migration regression test; development-only, no Python app dependency."""
import sqlite3,re, pathlib, hashlib, zipfile, xml.etree.ElementTree as ET
root=pathlib.Path(__file__).resolve().parents[1]
store=(root/'src/NutritionDiary.Wpf/Store.cs').read_text()
con=sqlite3.connect(':memory:')
con.executescript("CREATE TABLE exercises(id INTEGER PRIMARY KEY,day TEXT NOT NULL,name TEXT NOT NULL,minutes REAL NOT NULL,calories REAL NOT NULL); INSERT INTO exercises VALUES(1,'2026-11-29','Walking',30,300); CREATE TABLE settings(key TEXT PRIMARY KEY,value REAL NOT NULL); INSERT INTO settings VALUES('calorie_target',2000); CREATE TABLE favorites(food_id INTEGER,kind TEXT); INSERT INTO favorites VALUES(10,'Exercise');")
for _ in range(2):
    existing={r[1] for r in con.execute('PRAGMA table_info(exercises)')}
    for name,definition in re.findall(r'\("(energy_method|estimate_weight|estimate_rate|estimate_met)","([^"\n]+)"\)',store):
        if name not in existing: con.execute(f'ALTER TABLE exercises ADD COLUMN {name} {definition}')
assert con.execute('SELECT minutes,calories,energy_method FROM exercises').fetchone()==(30,300,'unspecified')
assert con.execute("SELECT value FROM settings WHERE key='exercise_credit_percent'").fetchone() is None
for method in ['AddExercise','ChangeExercise']:
    sql=re.search(r'public void '+method+r'\([^\n]+?=>Execute\(local,"([^\"]+)"',store).group(1)
    con.execute(sql,dict(d='2026-11-29',n='Walking',m=60,c=200,method='met',w=154.32,r=None,met=3.8,id=1 if method=='ChangeExercise' else 2))
assert con.execute('SELECT minutes,calories,energy_method,estimate_met FROM exercises WHERE id=1').fetchone()==(60,200,'met',3.8)
assert con.execute('SELECT SUM(calories) FROM exercises').fetchone()[0]==400
assert con.execute('SELECT * FROM favorites').fetchone()==(10,'Exercise')
assert con.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
print('SQLite exercise migration, repeat migration, insert/edit, existing values and favorites: PASS')
for p in list(root.rglob('*.xaml'))+list(root.rglob('*.csproj')): ET.parse(p)
print('Project and XAML XML: PASS')
cat=root/'src/NutritionDiary.Wpf/Data/catalog.sqlite'
with sqlite3.connect(f'file:{cat}?mode=ro',uri=True) as c:
    assert c.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
    count=c.execute('select count(*) from foods').fetchone()[0]
    assert count==62263
print('Bundled catalog integrity:',count,'foods')
