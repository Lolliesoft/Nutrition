"""Read-only decoder for the 2007-01-06 static.db supplied with CalorieKing.
Usage: python recover_catalog.py path/to/static.db output.sqlite
No legacy executables are loaded. Standard library only.
"""
import argparse, hashlib, math, sqlite3, struct, collections
from pathlib import Path

def decode(b):
    if not b.startswith(b'Database subject to copyright.\x1a') or b[36:46]!=b'2007-01-06':
        raise ValueError('Unsupported catalog signature/date; this decoder is version-specific')
    base=88
    count,stride,names,data=struct.unpack_from('>4I',b,base)
    if stride!=16 or base+16+count*stride!=base+names: raise ValueError('Invalid index')
    exercise_base=struct.unpack_from('>I',b,76)[0]
    records=sorted((x for i in range(count) if (x:=struct.unpack_from('>4I',b,base+16+i*stride))[0]>>28 in (0,2)),key=lambda x:x[3])
    for i,(key,_,__,offset) in enumerate(records):
        pos=base+data+offset
        end=base+data+records[i+1][3] if i+1<len(records) else exercise_base
        start=pos
        def integer():
            nonlocal pos
            if pos+4>end: raise ValueError('Truncated integer')
            v=struct.unpack_from('>I',b,pos)[0];pos+=4;return v
        def floating():
            v=struct.unpack('>f',struct.pack('>I',integer()))[0]
            if not math.isfinite(v):raise ValueError('Nonfinite float')
            return v
        def byte():
            nonlocal pos
            if pos>=end:raise ValueError('Truncated byte')
            v=b[pos];pos+=1;return v
        def text():
            nonlocal pos
            j=b.index(0,pos,end);v=b[pos:j].decode('cp1252',errors='replace');pos=j+1;return v
        group=integer(); name=text(); vals={}; g=0
        while True:
            f=byte()
            for bit in range(7):
                if f&(1<<bit):
                    v=floating()
                    if v<0:raise ValueError('Negative nutrient')
                    vals[g,bit]=v
            if not f&128:break
            g+=1
            if g>12:raise ValueError('Too many nutrient groups')
        sf=byte(); typ=sf&0xf0; n=sf&15
        if typ not in (0,0x50,0x60):raise ValueError('Unknown serving format')
        ref=floating() if typ else 1.0
        if ref<=0:raise ValueError('Invalid reference amount')
        servings=[]
        for j in range(n):
            amount=floating();label=text()
            if not label or (typ and amount<=0) or (not typ and amount!=-1):raise ValueError('Invalid serving')
            servings.append((label,amount if typ else 1.0))
        if typ:
            unit='g' if typ==0x50 else 'mL'
            servings.append((unit,1.0))
        else:unit='serving'
        if pos!=end:raise ValueError(f'Record boundary mismatch: {key:x} ({end-pos} bytes)')
        # These field assignments are inferred from representative food data and the legacy schema.
        slots=[(0,0),(0,1),(0,2),(0,3),(0,4),(3,1),(3,6),(1,2),(4,1),(1,0)]
        yield (key,name,'Generic' if key>>28==2 else 'Branded',group,unit,ref,*[vals.get(slot) for slot in slots],start),servings

def decode_exercises(b):
    base=struct.unpack_from('>I',b,76)[0]
    count,stride,names,data=struct.unpack_from('>4I',b,base)
    if stride!=16 or base+16+count*stride!=base+names:raise ValueError('Invalid exercise index')
    seen=set()
    for i in range(count):
        key,p,q,r=struct.unpack_from('>4I',b,base+16+i*stride)
        if key>>28!=0:continue
        start=base+names+p; end=b.index(0,start,base+data)
        label=b[start:end].decode('cp1252',errors='replace')
        at=base+data+r
        if b[at]!=1 or at+5>len(b) or r in seen:raise ValueError('Invalid exercise record')
        rate=struct.unpack_from('>f',b,at+1)[0]
        if not math.isfinite(rate) or rate<=0:raise ValueError('Invalid exercise rate')
        seen.add(r)
        yield key,label,rate
    if len(seen)*5!=len(b)-(base+data):raise ValueError('Exercise record count mismatch')

def recover(source,output):
    b=Path(source).read_bytes(); output=Path(output)
    if output.exists():raise FileExistsError(f'Refusing to overwrite {output}')
    output.parent.mkdir(parents=True,exist_ok=True)
    try:
        with sqlite3.connect(output) as db:
            db.executescript('''CREATE TABLE foods(id INTEGER PRIMARY KEY,name TEXT NOT NULL,kind TEXT NOT NULL,category_id INTEGER,unit TEXT NOT NULL,reference REAL NOT NULL CHECK(reference>0),calories REAL,carbs REAL,fat REAL,protein REAL,fiber REAL,satfat REAL,cholesterol REAL,sodium REAL,sugar REAL,calcium REAL,source_offset INTEGER);
CREATE TABLE servings(food_id INTEGER NOT NULL REFERENCES foods(id),ordinal INTEGER NOT NULL,label TEXT NOT NULL,amount REAL NOT NULL CHECK(amount>0),PRIMARY KEY(food_id,ordinal));
CREATE TABLE exercises(id INTEGER PRIMARY KEY,name TEXT NOT NULL,raw_rate REAL NOT NULL);
CREATE TABLE metadata(key TEXT PRIMARY KEY,value TEXT NOT NULL);''')
            counts=collections.Counter()
            for food,servings in decode(b):
                db.execute('INSERT INTO foods VALUES ('+','.join('?'*len(food))+')',food)
                db.executemany('INSERT INTO servings VALUES (?,?,?,?)',[(food[0],i,label,amount) for i,(label,amount) in enumerate(servings)])
                counts['foods']+=1;counts['servings']+=len(servings);counts[food[2]]+=1
            exercises=list(decode_exercises(b));db.executemany('INSERT INTO exercises VALUES (?,?,?)',exercises);counts['exercises']=len(exercises)
            db.executemany('INSERT INTO metadata VALUES (?,?)',[('source_sha256',hashlib.sha256(b).hexdigest()),('source_date','2007-01-06'),('decoder','0.1 experimental'),('mapping','Inferred; not validated against original runtime')])
            db.execute('CREATE INDEX idx_food_name ON foods(name COLLATE NOCASE)')
            print(dict(counts)); print('integrity_check:',db.execute('PRAGMA integrity_check').fetchone()[0]); print('foreign_key_check:',db.execute('PRAGMA foreign_key_check').fetchall())
    except BaseException:
        output.unlink(missing_ok=True);raise
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('source');p.add_argument('output');a=p.parse_args();recover(a.source,a.output)
