import json
v = json.load(open('string_values.json', encoding='utf-8'))
cls = list(v.keys())
print('classes:', len(cls), 'fields:', sum(len(x) for x in v.values()))
for c in cls[:4]:
    print('\n==', c)
    for f, val in list(v[c].items())[:5]:
        print('   ', f, '=', repr(val))
# show a firebase holder too
for c in cls:
    if 'firebase' in c.lower():
        print('\n==', c)
        for f, val in list(v[c].items())[:6]:
            print('   ', f, '=', repr(val))
        break
