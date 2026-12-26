import csv
import io
import sys
from collections import defaultdict
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

addresses = defaultdict(set)
with ZipFile(sys.argv[1]) as source, source.open('utf_ken_all.csv') as data:
    for row in csv.reader(io.TextIOWrapper(data, encoding='utf-8', newline='')):
        code = row[2]
        if len(row) != 15 or len(code) != 7 or not code.isascii() or not code.isdigit():
            raise ValueError('Expected the Japan Post UTF-8 address directory')
        town = row[8].split('（', 1)[0]
        if town == '以下に掲載がない場合' or town.endswith('一円'):
            town = ''
        addresses[code[:3]].add(code + '\t' + row[6] + row[7] + town)

target = Path(__file__).resolve().parents[1] / 'src/Danka.NET.Application/Ledger/PostalDirectory.zip'
with ZipFile(target, 'w') as output:
    for prefix, rows in sorted(addresses.items()):
        entry = ZipInfo(prefix)
        entry.create_system = 0
        output.writestr(entry, '\n'.join(sorted(rows)), compress_type=ZIP_DEFLATED, compresslevel=9)
