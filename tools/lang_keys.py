"""
The window's words for the translation tables.

    python tools/lang_keys.py           lists what each lang/xx.json lacks or no longer needs
    python tools/lang_keys.py --write   also writes lang/keys.json (every key) and drops unused keys from the tables
    python tools/lang_keys.py --check   exits 1 when a table lacks a key or a translation loses a {0}, {1:N0} or line break

A key is the Turkish text inside L.T("..."), L.F("..."), L.N("...") or L.NF("...") in src/ and cross/.
"""
import json, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
CALL = re.compile(r'\bL\.(?:T|F|N|NF)\(\s*"((?:[^"\\\n]|\\.)*)"')
ESC = {'n': '\n', 't': '\t', '"': '"', '\\': '\\', "'": "'", '0': '\0'}
HOLE = re.compile(r'\{\d+(?::[^}]*)?\}')
LANGS = ['en', 'de', 'fr', 'it', 'es', 'pl', 'pt']


def unescape(s):
    return re.sub(r'\\(u[0-9a-fA-F]{4}|.)', lambda m: chr(int(m.group(1)[1:], 16)) if m.group(1)[0] == 'u' and len(m.group(1)) == 5 else ESC.get(m.group(1), m.group(1)), s)


def keys():
    found = set()
    for folder in ('src', 'cross'):
        for file in sorted((ROOT / folder).glob('*.cs')):
            for m in CALL.finditer(file.read_text(encoding='utf-8')):
                found.add(unescape(m.group(1)))
    # L.Reason builds this one itself, for "hata 0x80070005" and "hata 13".
    found.add('hata {0}')
    return sorted(found)


def shape(text):
    return sorted(HOLE.findall(text)), text.count('\n')


def main():
    every = keys()
    write, check = '--write' in sys.argv, '--check' in sys.argv
    bad = 0
    if write:
        (ROOT / 'lang').mkdir(exist_ok=True)
        (ROOT / 'lang' / 'keys.json').write_text(json.dumps(every, ensure_ascii=False, indent=1) + '\n',
                                               encoding='utf-8', newline='\r\n')
    for code in LANGS:
        path = ROOT / 'lang' / f'{code}.json'
        table = json.loads(path.read_text(encoding='utf-8')) if path.exists() else {}
        missing = [k for k in every if not table.get(k)]
        unused = [k for k in table if k not in every]
        broken = [k for k in every if table.get(k) and shape(table[k]) != shape(k)]
        print(f'{code}: {len(every) - len(missing)}/{len(every)} translated, {len(missing)} missing, {len(unused)} unused, {len(broken)} with changed placeholders')
        for k in broken:
            print(f'   placeholders differ: {k!r} -> {table[k]!r}')
        bad += len(missing) + len(broken)
        if write and path.exists():
            kept = {k: table[k] for k in every if k in table}
            path.write_text(json.dumps(kept, ensure_ascii=False, indent=1) + '\n',
                            encoding='utf-8', newline='\r\n')
    if check and bad:
        sys.exit(1)


if __name__ == '__main__':
    main()
