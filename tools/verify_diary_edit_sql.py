"""Independent SQLite verification of the actual diary edit UPDATE, not C# execution."""
import pathlib, re, sqlite3, hashlib, zipfile, math
root=pathlib.Path(__file__).resolve().parents[1]; p=root/'src/NutritionDiary.Wpf'; s=(p/'Store.cs').read_text()
fields=re.search(r'const string Fields="([^"]+)"',s)[1]; defs=re.search(r'const string Defs="([^"]+)"',s)[1]
c=sqlite3.connect(':memory:'); c.executescript(re.search(r'Execute\(local,\$"""(.*?)"""\);',s,re.S)[1].replace('{Defs}',defs))
for col,sql in re.findall(r'if\(!columns.Contains\("([^"]+)"\)\)Execute\(local,"([^"]+)"\)',s):c.execute(sql)
c.execute("insert into entries(day,meal,name,serving,quantity,calories,carbs,fat,protein,food_id,food_kind) values('2026-11-27','Afternoon snack','Macaroni & Beef','container (8 oz)',1,260,36,7,13.5,123,'Branded')")
c.execute("insert into entries(day,meal,name,serving,quantity,calories) values('2026-11-27','Dinner','Other','g',1,50)")
c.execute("insert into favorites values(123,'Branded')")
parts=re.search(r'Cmd\(local,"(UPDATE entries SET meal=\$m,serving=\$s,quantity=\$q,food_id=\$fid,food_kind=\$kind,)"\+string.Join\(",",Fields.Split\(\',\'\).Select\(\(f,i\)=>f\+"=\$n"\+i\)\)\+"( WHERE id=\$id AND day=\$d)"',s)
assert parts
sql=parts[1]+','.join(f+'=$n'+str(i) for i,f in enumerate(fields.split(',')))+parts[2]
def update(q,label,factor,meal='Afternoon snack'):
 vals=[260,36,7,13.5,None,None,None,None,None,None];args={f'n{i}':None if v is None else v*factor for i,v in enumerate(vals)};args.update(m=meal,s=label,q=q,fid=123,kind='Branded',id=1,d='2026-11-27');return c.execute(sql,args).rowcount
assert update(.5,'container (8 oz)',.5)==1
assert c.execute('select quantity,calories,carbs,fat,protein,sodium,food_id,food_kind from entries where id=1').fetchone()==(.5,130,18,3.5,6.75,None,123,'Branded')
assert c.execute('select sum(calories) from entries').fetchone()==(180,)
assert update(1,'100 g',100/226.8,'Lunch')==1
r=c.execute('select serving,meal,calories,sodium from entries where id=1').fetchone();assert r[:2]==('100 g','Lunch') and math.isclose(r[2],260*100/226.8) and r[3] is None
assert c.execute('select calories from entries where id=2').fetchone()==(50,)
assert c.execute('select * from favorites').fetchall()==[(123,'Branded')]
cat=p/'Data/catalog.sqlite'; db=sqlite3.connect(f'file:{cat}?mode=ro',uri=True);assert db.execute('pragma integrity_check').fetchone()==('ok',); assert db.execute('select count(*) from foods').fetchone()==(62263,)
print('PASS: exact UPDATE SQL; half portion 260→130 Calories, all nutrients scaled, unknowns preserved, totals, serving + meal change, identity/favorites and other entries intact; seed catalog integrity.')
