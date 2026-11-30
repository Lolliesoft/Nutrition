"""Restore original catalog tree from a supplied static.db into an existing recovered SQLite catalog."""
import argparse, sqlite3, struct, hashlib
from pathlib import Path

def extract_tree(b,base,library):
    count,stride,names,data=struct.unpack_from('>4I',b,base)
    assert stride==16 and names==16+count*stride
    records=[struct.unpack_from('>4I',b,base+16+i*stride) for i in range(count)]
    parents={}
    for i,(key,p,q,r) in enumerate(records):
        if key>>28 in (0,2): continue
        branch,leaf=r>>16,r&65535
        assert q+branch+leaf<=i
        children=records[q:q+branch+leaf]
        assert sum(x[0]>>28 in (0,2) for x in children)==leaf
        for j in range(q,q+branch+leaf):
            assert j not in parents
            parents[j]=i
    assert len(parents)==count-1 and count-1 not in parents
    for i,(key,p,q,r) in enumerate(records):
        if i==count-1: continue # invisible root
        a=base+names+p
        label=b[a:b.index(0,a,base+data)].decode('cp1252',errors='replace')
        parent=parents[i]
        yield library,i,None if parent==count-1 else parent,label,key if key>>28 in (0,2) else None

def recover(source,dbpath):
    b=Path(source).read_bytes()
    with sqlite3.connect(dbpath) as db:
        assert db.execute("SELECT value FROM metadata WHERE key='source_sha256'").fetchone()[0]==hashlib.sha256(b).hexdigest()
        rows=[*extract_tree(b,88,'food'),*extract_tree(b,struct.unpack_from('>I',b,76)[0],'exercise')]
        db.execute('DROP TABLE IF EXISTS catalog_tree')
        db.execute('CREATE TABLE catalog_tree(library TEXT NOT NULL,node_id INTEGER NOT NULL,parent_id INTEGER,label TEXT NOT NULL,item_id INTEGER,PRIMARY KEY(library,node_id))')
        db.executemany('INSERT INTO catalog_tree VALUES(?,?,?,?,?)',rows)
        db.execute('CREATE INDEX idx_tree_parent ON catalog_tree(library,parent_id,node_id)')
        for lib,table in [('food','foods'),('exercise','exercises')]:
            assert not db.execute(f'SELECT item_id FROM catalog_tree WHERE library=? AND item_id IS NOT NULL EXCEPT SELECT id FROM {table}',(lib,)).fetchall()
            assert not db.execute(f'SELECT id FROM {table} EXCEPT SELECT item_id FROM catalog_tree WHERE library=?',(lib,)).fetchall()
        print('Tree nodes:',len(rows))
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('source');ap.add_argument('catalog');a=ap.parse_args();recover(a.source,a.catalog)
