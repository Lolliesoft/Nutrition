"""Import official USDA FoodData Central CSV ZIPs into CalorieContext's catalog.
Run with the application closed. No network requests or personal data access.
"""
import argparse, csv, datetime, io, math, pathlib, sqlite3, zipfile, shutil, hashlib, os
ROOT=pathlib.Path(__file__).resolve().parents[1]
BASE=10_000_000_000
ROOT_NODE=90_000_000_000
# USDA nutrient IDs, values in g/mg or kcal per 100 g. Prefer directly reported energy.
NUTRIENTS={1008:'calories',2048:'energy_specific',2047:'energy_general',1005:'carbs',1004:'fat',1003:'protein',1079:'fiber',1258:'satfat',1253:'cholesterol',1093:'sodium',2000:'sugar',1087:'calcium',1235:'added_sugars',1092:'potassium',1091:'phosphorus'}
FIELDS='calories carbs fat protein fiber satfat cholesterol sodium sugar calcium'.split()
def number(v):
    try:
        n=float(v)
        return n if math.isfinite(n) and n>=0 else None
    except (ValueError,TypeError): return None

def rows(z,name,required=True):
    matches=[p for p in z.namelist() if pathlib.PurePosixPath(p).name.lower()==name]
    if len(matches)!=1:
        if not matches and not required:return
        raise ValueError(f'Expected one {name}, found {len(matches)}')
    with z.open(matches[0]) as raw, io.TextIOWrapper(raw,encoding='utf-8-sig',newline='') as stream:
        yield from csv.DictReader(stream)

def gtin(value):
    digits = ''.join(char for char in (value or '') if not char.isspace() and char != '-')
    if len(digits) not in (8, 12, 13, 14) or not digits.isascii() or not digits.isdecimal() or int(digits) == 0:
        return None
    weighted = sum(int(char) * (3 if index % 2 == 0 else 1) for index, char in enumerate(reversed(digits[:-1])))
    return digits.zfill(14) if (10 - weighted % 10) % 10 == int(digits[-1]) else None

def publication(value):
    value = (value or '').strip()
    try:
        date = datetime.date.fromisoformat(value)
        return value if date.isoformat() == value else None
    except ValueError:
        return None

def import_zip(db,path):
    with zipfile.ZipFile(path) as z:
        # stage in SQLite, not in RAM: branded archives can contain millions of nutrient rows.
        db.executescript('''
            DROP TABLE IF EXISTS temp.stage;
            DROP TABLE IF EXISTS temp.nutr;
            CREATE TEMP TABLE stage(id INTEGER PRIMARY KEY, name TEXT, kind TEXT, category TEXT,
                brand TEXT, serving REAL, servinglabel TEXT, gtin TEXT, published TEXT, ingredients TEXT, market_country TEXT);
            CREATE TEMP TABLE nutr(id INTEGER, key TEXT, val REAL, PRIMARY KEY(id,key));
        ''')
        categories={r['id']:r['description'] for r in rows(z,'food_category.csv',False)}
        types={'foundation_food':'Foundation foods','sr_legacy_food':'SR Legacy','survey_fndds_food':'Survey foods','branded_food':'Branded foods'}
        def foods():
            for r in rows(z,'food.csv'):
                typ=r['data_type']; name=r['description'].strip(); fid=int(r['fdc_id'])
                if typ not in types or not name or not 0<fid<BASE:continue
                cat=categories.get(r.get('food_category_id',''), 'Other foods')
                yield (fid,name,'Branded' if typ=='branded_food' else 'Generic',types[typ]+' / '+cat,publication(r.get('publication_date')))
        db.executemany('INSERT INTO stage(id,name,kind,category,published) VALUES(?,?,?,?,?)',foods())
        def brands():
            for r in rows(z,'branded_food.csv',False):
                brand=(r.get('brand_name') or r.get('brand_owner') or '').strip(); cat=(r.get('branded_food_category') or 'Other products').strip(); size=number(r.get('serving_size')); unit=(r.get('serving_size_unit') or '').strip().lower()
                # Only use mass servings; no unverified mL-to-g conversion.
                if unit not in ('g','gram','grams') or not size: size=None
                label=(r.get('household_serving_fulltext') or '').strip()
                if size:label=f'{label} ({size:g} g)' if label else f'Serving ({size:g} g)'
                yield (brand, 'Branded foods / '+cat, size, label, gtin(r.get('gtin_upc')),
                       (r.get('ingredients') or '').strip() or None, (r.get('market_country') or '').strip() or None, int(r['fdc_id']))
        db.executemany('UPDATE stage SET brand=?,category=?,serving=?,servinglabel=?,gtin=?,ingredients=?,market_country=? WHERE id=? AND kind=\'Branded\'',brands())
        def nutrients():
            for r in rows(z,'food_nutrient.csv'):
                key=NUTRIENTS.get(int(r['nutrient_id'])); val=number(r.get('amount'))
                if key and val is not None:yield (int(r['fdc_id']),key,val)
        db.executemany('INSERT OR IGNORE INTO nutr VALUES(?,?,?)',nutrients())
        pivot=','.join(f"MAX(CASE WHEN key='{f}' THEN val END) AS {f}" for f in FIELDS+['energy_specific','energy_general'])
        query=f'''SELECT s.id,s.name,s.kind,s.category,s.brand,s.serving,s.servinglabel,COALESCE(n.calories,n.energy_specific,n.energy_general) AS energy,{','.join('n.'+f for f in FIELDS[1:])} FROM stage s JOIN (SELECT id,{pivot} FROM nutr GROUP BY id) n ON s.id=n.id WHERE COALESCE(n.calories,n.energy_specific,n.energy_general) IS NOT NULL ORDER BY s.id'''
        db.execute('INSERT OR IGNORE INTO catalog_tree VALUES(?,?,?,?,?)',('food',ROOT_NODE,None,'USDA FoodData Central',None))
        count=0
        for fid,name,kind,category,brand,serving,label,*values in db.execute(query):
            food_id=BASE+fid
            node=30_000_000_000+int.from_bytes(hashlib.sha256(category.encode()).digest()[:4],'big')
            existing=db.execute("SELECT label FROM catalog_tree WHERE library='food' AND node_id=?",(node,)).fetchone()
            if existing and existing[0]!=category:raise ValueError('Category ID collision')
            db.execute('INSERT OR IGNORE INTO catalog_tree VALUES(?,?,?,?,?)',('food',node,ROOT_NODE,category,None))
            full=f'{brand}: {name}' if brand else name
            db.execute(f"INSERT INTO foods(id,name,kind,category_id,unit,reference,{','.join(FIELDS)},source_offset) VALUES(?,?,?,?,?,100,{','.join('?' for _ in FIELDS)},NULL) ON CONFLICT(id) DO UPDATE SET name=excluded.name,kind=excluded.kind,category_id=excluded.category_id,unit=excluded.unit,reference=excluded.reference,"+','.join(f'{f}=excluded.{f}' for f in FIELDS),(food_id,full,kind,node,'g',*values))
            db.execute('DELETE FROM servings WHERE food_id=?',(food_id,))
            opts=[(label,serving)] if serving else []
            opts += [('100 g',100),('g',1)]
            db.executemany('INSERT INTO servings VALUES(?,?,?,?)',[(food_id,i,l,a) for i,(l,a) in enumerate(opts)])
            db.execute('INSERT INTO catalog_tree VALUES(?,?,?,?,?) ON CONFLICT(library,node_id) DO UPDATE SET parent_id=excluded.parent_id,label=excluded.label,item_id=excluded.item_id',('food',food_id,node,full,food_id))
            count+=1
        if not count:raise ValueError('No foods with usable energy data; check that this is a USDA CSV dataset.')
        db.execute('''CREATE TABLE IF NOT EXISTS usda_nutrient_values(
            food_id INTEGER PRIMARY KEY REFERENCES foods(id) ON DELETE CASCADE,
            added_sugars REAL, potassium REAL, phosphorus REAL, published TEXT
        )''')
        db.execute('''DELETE FROM usda_nutrient_values WHERE food_id IN (
            SELECT f.id FROM stage s JOIN foods f ON f.id=?+s.id AND f.kind=s.kind AND f.unit='g' AND f.reference=100
        )''', (BASE,))
        db.execute('''
            INSERT INTO usda_nutrient_values(food_id,added_sugars,potassium,phosphorus,published)
            SELECT f.id, MAX(CASE WHEN n.key='added_sugars' THEN n.val END),
                MAX(CASE WHEN n.key='potassium' THEN n.val END), MAX(CASE WHEN n.key='phosphorus' THEN n.val END), s.published
            FROM stage s JOIN foods f ON f.id=?+s.id AND f.kind=s.kind AND f.unit='g' AND f.reference=100
            JOIN nutr n ON n.id=s.id AND n.key IN ('added_sugars','potassium','phosphorus')
            GROUP BY f.id
        ''', (BASE,))
        db.execute('''CREATE TABLE IF NOT EXISTS product_metadata(
            food_id INTEGER PRIMARY KEY REFERENCES foods(id), gtin TEXT, published TEXT, ingredients TEXT, market_country TEXT
        )''')
        columns = {row[1] for row in db.execute('PRAGMA table_info(product_metadata)')}
        for column in ('ingredients', 'market_country'):
            if column not in columns:
                db.execute(f'ALTER TABLE product_metadata ADD COLUMN {column} TEXT')
        db.execute('CREATE INDEX IF NOT EXISTS product_gtin ON product_metadata(gtin,published DESC)')
        db.execute('''
            INSERT INTO product_metadata(food_id,gtin,published,ingredients,market_country)
            SELECT f.id,s.gtin,s.published,s.ingredients,s.market_country
            FROM stage s JOIN foods f ON f.id=?+s.id
            WHERE s.kind='Branded' AND f.kind='Branded'
                AND (s.gtin IS NOT NULL OR s.published IS NOT NULL OR s.ingredients IS NOT NULL OR s.market_country IS NOT NULL)
            ON CONFLICT(food_id) DO UPDATE SET gtin=coalesce(excluded.gtin,product_metadata.gtin),
                published=coalesce(excluded.published,product_metadata.published),
                ingredients=coalesce(excluded.ingredients,product_metadata.ingredients),
                market_country=coalesce(excluded.market_country,product_metadata.market_country)
        ''', (BASE,))
        db.execute('INSERT OR REPLACE INTO metadata VALUES(?,?)',('usda_import_'+path.name,str(count)))
        db.commit(); print(f'{path.name}: {count:,} foods imported or refreshed')

def main():
    ap=argparse.ArgumentParser(description=__doc__); ap.add_argument('archives',nargs='+',type=pathlib.Path); ap.add_argument('--catalog',type=pathlib.Path,default=ROOT/'src/NutritionDiary.Wpf/Data/catalog.sqlite'); a=ap.parse_args()
    catalog=a.catalog.resolve(); work=catalog.with_suffix('.importing.sqlite'); backup=catalog.with_suffix('.before-usda.sqlite')
    if not catalog.is_file():raise SystemExit('Catalog not found: '+str(catalog))
    if work.exists():raise SystemExit('Remove previous incomplete import file: '+str(work))
    shutil.copy2(catalog,work)
    try:
        with sqlite3.connect(work) as db:
            db.execute('PRAGMA foreign_keys=ON'); db.execute('PRAGMA temp_store=FILE')
            for archive in a.archives:import_zip(db,archive)
            assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
            assert not db.execute('PRAGMA foreign_key_check').fetchone()
            print('Total USDA foods:',db.execute('SELECT count(*) FROM foods WHERE id>=?',(BASE,)).fetchone()[0])
        db.close()
        if not backup.exists():shutil.copy2(catalog,backup)
        os.replace(work,catalog); print('Updated catalog:',catalog,'\nOriginal backup:',backup)
    except BaseException:
        work.unlink(missing_ok=True);raise
if __name__=='__main__':main()
