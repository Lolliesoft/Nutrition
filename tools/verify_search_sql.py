"""SQLite-level check of the FTS query and sidecar. No .NET needed."""
import sqlite3, tempfile, time, pathlib, hashlib, sys
seed=pathlib.Path(__file__).resolve().parents[1]/'src/NutritionDiary.Wpf/Data/catalog.sqlite'
with tempfile.TemporaryDirectory() as d:
    d=pathlib.Path(d); catalog=seed
    if len(sys.argv)>1:
        n=int(sys.argv[1]);catalog=d/'catalog.sqlite';c=sqlite3.connect(catalog)
        c.execute('CREATE TABLE foods(id INTEGER PRIMARY KEY,name TEXT,kind TEXT)')
        c.execute("WITH RECURSIVE seq(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM seq WHERE i<?) INSERT INTO foods SELECT i+10000000000,'Brand '||(i%7123)||' '||CASE WHEN i%1009=0 THEN 'Tuna fish in water' WHEN i%7=0 THEN 'Whole wheat bread' ELSE 'Vegetable soup' END||' product '||i,'Branded' FROM seq",(n,));c.commit();c.close()
    digest=lambda: hashlib.sha256(catalog.read_bytes()).hexdigest()
    before=digest();index=d/'index.sqlite';c=sqlite3.connect(index)
    c.execute('ATTACH DATABASE ? AS src',(str(catalog.resolve()),));c.execute("CREATE VIRTUAL TABLE food_fts USING fts5(name,tokenize='unicode61 remove_diacritics 2')")
    t=time.perf_counter();last=-(2**63)
    while True:
        end=c.execute('SELECT max(id) FROM (SELECT id FROM src.foods WHERE id>? ORDER BY id LIMIT 20000)',(last,)).fetchone()[0]
        if end is None:break
        c.execute('INSERT INTO food_fts(rowid,name) SELECT id,name FROM src.foods WHERE id>? AND id<=?',(last,end));c.commit();last=end
    print(f'{c.execute("SELECT count(*) FROM food_fts").fetchone()[0]:,} names indexed in {time.perf_counter()-t:.2f}s; {index.stat().st_size/1024**2:.1f} MiB',flush=True)
    assert c.execute('pragma integrity_check').fetchone()[0]=='ok';c.close()
    c=sqlite3.connect(catalog.as_uri()+'?mode=ro',uri=True);c.execute("PRAGMA query_only=ON");c.execute('ATTACH DATABASE ? AS idx',(str(index.resolve()),))
    for label,sql,params in [('Substring','SELECT f.id,f.name FROM foods f WHERE instr(lower(name),?)>0 AND instr(lower(name),?)>0 ORDER BY name COLLATE NOCASE LIMIT 500',('tuna','fish')),('FTS5','SELECT f.id,f.name FROM idx.food_fts JOIN foods f ON f.id=food_fts.rowid WHERE food_fts MATCH ? ORDER BY rank LIMIT 2000',('"tuna"* AND "fish"*',))]:
        t=time.perf_counter();rows=c.execute(sql,params).fetchall();print(f'{label}: {len(rows)} rows, {(time.perf_counter()-t)*1000:.1f} ms',flush=True);assert rows
    c.close();assert before==digest();print('Catalog hash unchanged; FTS query and integrity check passed.',flush=True)
