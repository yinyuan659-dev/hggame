#!/usr/bin/env python3
"""Bake pairip-decrypted strings back into the clean base smali.

For each holder class in string_values.json, append a <clinit> that does
  const-string v0, "<value>"
  sput-object v0, L<class>;-><field>:Ljava/lang/String;
for every non-null field. Idempotent-ish: refuses if a <clinit> already exists
(we restore from .bak first).
"""
import json, os, sys, shutil

CB = r"C:\Users\Administrator\AppData\Local\Temp\eternium_cleanbase"
SMALI_ROOTS = [os.path.join(CB, "smali")]
VALUES = r"E:\gameqifei\tools\eternium\pairip_agents\string_values.json"


def smali_path(cls):
    rel = cls.replace(".", os.sep) + ".smali"
    for root in SMALI_ROOTS:
        p = os.path.join(root, rel)
        if os.path.exists(p):
            return p
    return None


def esc(s):
    out = []
    for ch in s:
        o = ord(ch)
        if ch == '\\':
            out.append('\\\\')
        elif ch == '"':
            out.append('\\"')
        elif ch == '\n':
            out.append('\\n')
        elif ch == '\r':
            out.append('\\r')
        elif ch == '\t':
            out.append('\\t')
        elif o < 0x20 or o == 0x7f:
            out.append('\\u%04x' % o)
        elif o < 0x7f:
            out.append(ch)
        else:
            # non-ASCII -> \u escape(s) (handle surrogate pairs for >0xFFFF)
            if o > 0xFFFF:
                o2 = o - 0x10000
                hi = 0xD800 + (o2 >> 10)
                lo = 0xDC00 + (o2 & 0x3FF)
                out.append('\\u%04x\\u%04x' % (hi, lo))
            else:
                out.append('\\u%04x' % o)
    return ''.join(out)


def build_clinit(cls, fields):
    L = 'L' + cls.replace('.', '/') + ';'
    lines = []
    lines.append('')
    lines.append('# method added by bake_strings.py (pairip string recovery)')
    lines.append('.method static constructor <clinit>()V')
    lines.append('    .locals 1')
    lines.append('')
    for fn, val in fields.items():
        if val is None:
            continue
        lines.append('    const-string v0, "%s"' % esc(val))
        lines.append('    sput-object v0, %s->%s:Ljava/lang/String;' % (L, fn))
    lines.append('')
    lines.append('    return-void')
    lines.append('.end method')
    lines.append('')
    return '\n'.join(lines)


def main():
    vals = json.load(open(VALUES, encoding='utf-8'))
    done = 0
    skipped = []
    missing = []
    for cls, fields in vals.items():
        nonnull = {k: v for k, v in fields.items() if v is not None}
        if not nonnull:
            continue
        p = smali_path(cls)
        if not p:
            missing.append(cls)
            continue
        # restore from backup if present (idempotent)
        bak = p + '.bak'
        if os.path.exists(bak):
            shutil.copy2(bak, p)
        else:
            shutil.copy2(p, bak)
        txt = open(p, encoding='utf-8').read()
        if '<clinit>' in txt:
            skipped.append(cls + ' (already has <clinit>)')
            continue
        block = build_clinit(cls, nonnull)
        if not txt.endswith('\n'):
            txt += '\n'
        txt += block
        open(p, 'w', encoding='utf-8', newline='\n').write(txt)
        done += 1
    print('[*] baked classes:', done)
    if skipped:
        print('[!] skipped (has clinit):', len(skipped))
        for s in skipped:
            print('   ', s)
    if missing:
        print('[!] smali not found:', len(missing))
        for m in missing:
            print('   ', m)


if __name__ == '__main__':
    main()
