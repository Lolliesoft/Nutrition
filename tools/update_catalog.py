"""Download official archives and update a private, local CalorieContext catalog.
Python 3.10+, standard library only. No diary data is accessed.
"""
import argparse, csv, gzip, hashlib, pathlib, re, shutil, sqlite3, tempfile, urllib.request, urllib.parse, zipfile, os, sys, collections
from import_usda import import_zip, FIELDS, number, rows
USDA_PAGE='https://fdc.nal.usda.gov/download-datasets/'
CNF_URL='https://open.canada.ca/data/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109/resource/019f2a90-e3a9-489d-b6e1-f74f4ba1d006/download/cnf_fcen_all-files-data_2026.zip'
CNF_DATASET='https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109'
OFF_URL='https://static.openfoodfacts.org/data/en.openfoodfacts.org.products.csv.gz'
UA='CalorieContext/0.4.1 (private desktop nutrition catalog updater)'
CNF_ROOT=90_000_000_001; OFF_ROOT=90_000_000_002; REST_ROOT=90_000_000_003
CNF_BASE=20_000_000_000; OFF_BASE=100_000_000_000_000; REST_BASE=1_000_000_000_000_000

def log(s): print(s,flush=True)
def request(url): return urllib.request.urlopen(urllib.request.Request(url,headers={'User-Agent':UA}),timeout=90)
def usda_url():
    with request(USDA_PAGE) as r: html=r.read().decode('utf-8')
    links=re.findall(r'href\s*=\s*[\"\']([^\"\']+)[\"\']',html,re.I)
    candidates=[]
    for l in links:
        url=urllib.parse.urljoin(USDA_PAGE,l)
        if urllib.parse.urlsplit(url).hostname!='fdc.nal.usda.gov':continue
        m=re.search(r'FoodData_Central_csv_(\d{4}-\d{2}-\d{2})\.zip$',url,re.I)
        if m:candidates.append((m.group(1),url))
    if not candidates:raise ValueError('Cannot find the full USDA CSV download on the official page; use the manual importer.')
    return max(candidates)[1]
def download(url,folder):
    path=folder/pathlib.PurePosixPath(urllib.parse.urlsplit(url).path).name
    log('Downloading '+url)
    with request(url) as r, path.open('wb') as w:
        total=int(r.headers.get('Content-Length') or 0); done=0; last=0
        while chunk:=r.read(1024*1024):
            w.write(chunk);done+=len(chunk)
            if done-last>=25*1024*1024:
                log(f'Downloaded {done/1048576:.0f} MB'+(f' / {total/1048576:.0f} MB' if total else ''));last=done
        if total and done!=total:raise IOError('Incomplete download')
    return path

def put(db,root,source,category,fid,name,kind,values,opts,categorybase):
    category=category.strip() or 'Other foods'
    node=categorybase+int.from_bytes(hashlib.sha256(category.encode()).digest()[:4],'big')
    db.execute('INSERT OR IGNORE INTO catalog_tree VALUES(?,?,?,?,?)',('food',root,None,source,None))
    db.execute('INSERT OR IGNORE INTO catalog_tree VALUES(?,?,?,?,?)',('food',node,root,category,None))
    row=db.execute('SELECT label,parent_id FROM catalog_tree WHERE library=? AND node_id=?',('food',node)).fetchone()
    if row!=(category,root):raise ValueError('Category ID collision')
    db.execute(f"INSERT INTO foods(id,name,kind,category_id,unit,reference,{','.join(FIELDS)},source_offset) VALUES(?,?,?,?,?,100,{','.join('?' for _ in FIELDS)},NULL) ON CONFLICT(id) DO UPDATE SET name=excluded.name,kind=excluded.kind,category_id=excluded.category_id,unit=excluded.unit,reference=excluded.reference,"+','.join(f'{f}=excluded.{f}' for f in FIELDS),(fid,name,kind,node,'g',*values))
    db.execute('DELETE FROM servings WHERE food_id=?',(fid,))
    db.executemany('INSERT INTO servings VALUES(?,?,?,?)',[(fid,i,l,a) for i,(l,a) in enumerate(opts+[('100 g',100),('g',1)])])
    db.execute('INSERT INTO catalog_tree VALUES(?,?,?,?,?) ON CONFLICT(library,node_id) DO UPDATE SET parent_id=excluded.parent_id,label=excluded.label,item_id=excluded.item_id',('food',fid,node,name,fid))

def import_cnf(db,path):
    # Official CNF 2026 fields; nutrient codes checked against declared units.
    mapping={208:('calories','kcal'),205:('carbs','g'),204:('fat','g'),203:('protein','g'),291:('fiber','g'),606:('satfat','g'),601:('cholesterol','mg'),307:('sodium','mg'),269:('sugar','g'),301:('calcium','mg'),306:('potassium','mg'),305:('phosphorus','mg')}
    unit_names = {'calorie': 'kcal', 'calories': 'kcal', 'kilocalorie': 'kcal', 'kilocalories': 'kcal',
                  'gram': 'g', 'grams': 'g', 'milligram': 'mg', 'milligrams': 'mg'}
    with zipfile.ZipFile(path) as z:
        defs={int(r['Nutrient_Code']):unit_names.get(unit, unit) for r in rows(z,'nutrient_name.csv')
              for unit in [r['Nutrient_Unit'].strip().lower()]}
        valid={k:v[0] for k,v in mapping.items() if defs.get(k)==v[1]}
        if valid.get(208)!='calories':raise ValueError('CNF energy code/unit not recognized')
        groups={r['CNF_Food_Group_Code']:r['CNF_Food_Group_Description_EN'] for r in rows(z,'cnf_food_group.csv')}
        data=collections.defaultdict(dict)
        for r in rows(z,'nutrient_amount.csv'):
            key=valid.get(int(r['Nutrient_Code'])); val=number(r['Nutrient_Amount'])
            if key and val is not None:data[r['Food_Code']][key]=val
        db.execute('''CREATE TABLE IF NOT EXISTS catalog_nutrient_values (
            food_id INTEGER PRIMARY KEY REFERENCES foods(id) ON DELETE CASCADE,
            added_sugars REAL, potassium REAL, phosphorus REAL, source_title TEXT NOT NULL, source_url TEXT NOT NULL
        )''')
        count=0
        for r in rows(z,'food_name.csv'):
            code=r['Food_Code']; n=data[code]; name=r['Food_Description_EN'].strip()
            if 'calories' not in n or not name:continue
            food_id = CNF_BASE + int(code)
            put(db,CNF_ROOT,'Health Canada — Canadian Nutrient File 2026',groups.get(r['CNF_Food_Group_Code'],'Other foods'),food_id,name,'Generic',[n.get(f) for f in FIELDS],[],40_000_000_000)
            potassium, phosphorus = n.get('potassium'), n.get('phosphorus')
            if potassium is None and phosphorus is None:
                db.execute('DELETE FROM catalog_nutrient_values WHERE food_id=?', (food_id,))
            else:
                db.execute('''INSERT INTO catalog_nutrient_values(food_id,potassium,phosphorus,source_title,source_url)
                    VALUES(?,?,?,?,?) ON CONFLICT(food_id) DO UPDATE SET potassium=excluded.potassium,
                        phosphorus=excluded.phosphorus,source_title=excluded.source_title,source_url=excluded.source_url''',
                    (food_id, potassium, phosphorus, f'Health Canada · Canadian Nutrient File 2026 · Food code {code}', CNF_DATASET))
            count+=1
    return count

def import_off(db,path):
    csv.field_size_limit(16*1024*1024);count=0
    cols=['energy-kcal_100g','carbohydrates_100g','fat_100g','proteins_100g','fiber_100g','saturated-fat_100g','cholesterol_100g','sodium_100g','sugars_100g','calcium_100g']
    with gzip.open(path,'rt',encoding='utf-8-sig',newline='') as f:
        reader=csv.DictReader(f,delimiter='\t')
        if not {'code','product_name','countries_tags','energy-kcal_100g'}.issubset(reader.fieldnames or []):raise ValueError('Unknown Open Food Facts export format')
        for r in reader:
            countries=set((r.get('countries_tags') or '').split(','));code=r.get('code') or '';name=(r.get('product_name') or '').strip()
            if not countries.intersection({'en:canada','en:united-states'}) or not name or not code.isascii() or not code.isdigit() or not 1<=len(code)<=14:continue
            # OFF's 100g columns can also represent 100 mL; avoid known volume-based items.
            if (r.get('nutrition_data_per') or '').lower()=='100ml' or re.search(r'\b(?:ml|cl|litre|liter|fl\.?\s*oz)\b',r.get('serving_size') or '',re.I) or re.search(r'\b(?:ml|cl|litre|liter|fl\.?\s*oz)\b',r.get('quantity') or '',re.I):continue
            if (r.get('product_quantity_unit') or '').lower() in ('ml','cl','l'):continue
            vals=[number(r.get(k)) for k in cols]
            if vals[0] is None or vals[0]>1000 or any(v is not None and v>100 for v in vals[1:6]+vals[8:9]):continue
            for i in (6,7,9):
                if vals[i] is not None:vals[i]*=1000 # OFF grams to mg
            brand=(r.get('brands') or '').strip();cat=(r.get('main_category') or 'Other packaged foods').removeprefix('en:').replace('-',' ')
            # Stable barcode identity; leading zeros normalized as equivalent GTINs.
            put(db,OFF_ROOT,'Open Food Facts (ODbL) — Canada & US',cat,OFF_BASE+int(code),f'{brand}: {name}' if brand else name,'Branded',vals,[],50_000_000_000);count+=1
            if count%25000==0:log(f'Open Food Facts: {count:,} qualifying rows')
    return count

def import_rest(db,path):
    # User-provided official restaurant label data, normalized to 100 g only when mass is known.
    count=0
    with path.open(encoding='utf-8-sig',newline='') as f:
        for r in csv.DictReader(f):
            key=r['source_id'].strip();name=r['name'].strip();brand=r['restaurant'].strip();url=r['source_url'].strip();size=number(r['serving_g']);vals=[number(r.get(k)) for k in FIELDS]
            if not key or not name or not brand or not url.startswith('https://') or not size or vals[0] is None:raise ValueError('Restaurant CSV requires source_id, name, restaurant, HTTPS source_url, positive serving_g and calories')
            fid=REST_BASE+int.from_bytes(hashlib.sha256((brand+'\0'+key).encode()).digest()[:6],'big')
            put(db,REST_ROOT,'Restaurant nutrition — imported official labels',brand,fid,brand+': '+name,'Branded',[v*100/size if v is not None else None for v in vals],[('Serving ('+str(size)+' g)',size)],60_000_000_000)
            db.execute('INSERT OR REPLACE INTO metadata VALUES(?,?)',('restaurant_source_'+str(fid),url));count+=1
    return count

def update(catalog,source,archive,importer):
    # Single source atomic replacement. Previous successful sources survive later failures.
    backup=catalog.with_suffix('.before-update.sqlite')
    with tempfile.TemporaryDirectory(prefix='caloriecontext-stage-',dir=catalog.parent) as td:
        stage=pathlib.Path(td)/'catalog.sqlite';shutil.copy2(catalog,stage)
        db=sqlite3.connect(stage)
        try:
            db.execute('PRAGMA foreign_keys=ON');db.execute('PRAGMA temp_store=FILE')
            count=importer(db,archive)
            if count is not None and not count:raise ValueError('No usable records; catalog unchanged')
            db.commit()
            if db.execute('PRAGMA integrity_check').fetchone()!=('ok',) or db.execute('PRAGMA foreign_key_check').fetchone():raise ValueError('Catalog integrity check failed')
            db.execute('INSERT OR REPLACE INTO metadata VALUES(?,?)',('last_update_'+source,archive.name));db.commit()
        finally:db.close()
        if not backup.exists():shutil.copy2(catalog,backup)
        os.replace(stage,catalog)
    log(f'{source}: saved successfully'+(f' ({count:,} records)' if count is not None else ''))

def main():
    p=argparse.ArgumentParser();p.add_argument('--catalog',type=pathlib.Path,required=True);p.add_argument('--usda',action='store_true');p.add_argument('--cnf',action='store_true');p.add_argument('--off',action='store_true');p.add_argument('--restaurant',type=pathlib.Path);a=p.parse_args();cat=a.catalog.resolve()
    if not cat.is_file():raise FileNotFoundError(cat)
    failures=0
    with tempfile.TemporaryDirectory(prefix='caloriecontext-download-',dir=cat.parent) as t:
        folder=pathlib.Path(t)
        for enabled,name,url,fn in [(a.usda,'USDA',usda_url,import_zip),(a.cnf,'Health Canada',lambda:CNF_URL,import_cnf),(a.off,'Open Food Facts',lambda:OFF_URL,import_off),(a.restaurant,'Restaurant labels',None,import_rest)]:
            if not enabled:continue
            archive=None
            try:
                archive=download(url(),folder) if url else a.restaurant
                log('Importing '+name+' (large archives may take a while)');update(cat,name,archive,fn)
            except Exception as e:failures+=1;log(f'{name}: FAILED — {e}')
            finally:
                if url and archive:archive.unlink(missing_ok=True)
    return 1 if failures else 0
if __name__=='__main__':sys.exit(main())
