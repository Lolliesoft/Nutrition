"""Inspect this legacy SQLite 2.1 template's visible table root pointers.
Not a general SQLite 2 migration tool. Does not dump credentials or row values.
"""
import re, sys, json
from pathlib import Path
b=Path(sys.argv[1]).read_bytes()
if not b.startswith(b'** This file contains an SQLite 2.1 database **\x00') or len(b)%1024:raise ValueError('Unsupported file')
rows=[]
for m in re.finditer(rb'table\x00([a-zA-Z_]+)\x00\1\x00(\d+)\x00CREATE',b):
    name=m.group(1).decode();root=int(m.group(2));page=b[(root-1)*1024:root*1024]
    if len(page)!=1024:raise ValueError('Invalid page pointer')
    rows.append({'table':name,'root_page':root,'root_appears_empty':page[:8]==b'\0\0\0\0\0\0\x08\0'})
print(json.dumps(rows,indent=2))
