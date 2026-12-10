#!/usr/bin/env python3
"""Inject pairip string fields into classes that ALREADY have a <clinit>.
These were skipped by bake_strings.py. We restore from .bak (original) then
insert const-string/sput-object right after the .locals/.registers directive.
"""
import json, os, re, shutil

CB = r"C:\Users\Administrator\AppData\Local\Temp\eternium_cleanbase"
VALUES = r"E:\gameqifei\tools\eternium\pairip_agents\string_values.json"

# Classes whose existing <clinit> already computes the correct value -> SKIP.
SKIP_CLASS = {
    'android.os.Build', 'android.os.Build$VERSION', 'java.io.File',
    'android.os.Environment',
    'androidx.multidex.MultiDex',
    'com.google.android.datatransport.cct.CCTDestination',
    'com.google.android.datatransport.runtime.scheduling.persistence.SchemaManager',
}
# Classes with existing <clinit> that DO need field injection.
INJECT = {
    'com.ideaworks3d.marmalade.Resources',
    'com.ideaworks3d.marmalade.VFSProvider',
    'com.pairip.StartupLauncher',
    'com.pairip.VMRunner',
    'com.pairip.licensecheck.LicenseClient',
}
# Per-class fields to skip (dynamic/runtime values).
SKIP_FIELD = {
    'com.pairip.VMRunner': {'apkPath'},
}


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
        elif o > 0xFFFF:
            o2 = o - 0x10000
            out.append('\\u%04x\\u%04x' % (0xD800 + (o2 >> 10), 0xDC00 + (o2 & 0x3FF)))
        else:
            out.append('\\u%04x' % o)
    return ''.join(out)


def main():
    vals = json.load(open(VALUES, encoding='utf-8'))
    for cls in INJECT:
        if cls not in vals:
            print('[!]', cls, 'not in values'); continue
        p = os.path.join(CB, 'smali', cls.replace('.', os.sep) + '.smali')
        bak = p + '.bak'
        if os.path.exists(bak):
            shutil.copy2(bak, p)   # restore original
        else:
            shutil.copy2(p, bak)
        lines = open(p, encoding='utf-8').read().split('\n')
        skipf = SKIP_FIELD.get(cls, set())
        L = 'L' + cls.replace('.', '/') + ';'
        fields = {k: v for k, v in vals[cls].items()
                  if v is not None and k not in skipf}
        if not fields:
            print('[!]', cls, 'nothing to inject'); continue

        # locate <clinit> method and its directive line
        out = []
        i = 0
        injected = False
        while i < len(lines):
            ln = lines[i]
            out.append(ln)
            if (not injected) and ln.strip().startswith('.method') and '<clinit>' in ln:
                # next non-empty line should be .locals/.registers
                j = i + 1
                while j < len(lines) and lines[j].strip() == '':
                    out.append(lines[j]); j += 1
                dir_ln = lines[j]
                m = re.match(r'\s*\.(locals|registers)\s+(\d+)', dir_ln)
                if not m:
                    # no directive? add one
                    out.append('    .locals 1')
                    out.append(dir_ln)
                else:
                    n = int(m.group(2))
                    if n < 1:
                        dir_ln = re.sub(r'(\.(?:locals|registers)\s+)\d+',
                                        r'\g<1>1', dir_ln)
                    out.append(dir_ln)
                # inject
                out.append('')
                out.append('    # pairip strings injected by bake_inject.py')
                for fn, val in fields.items():
                    out.append('    const-string v0, "%s"' % esc(val))
                    out.append('    sput-object v0, %s->%s:Ljava/lang/String;' % (L, fn))
                injected = True
                i = j + 1
                continue
            i += 1
        if not injected:
            print('[!]', cls, 'no <clinit> found'); continue
        open(p, 'w', encoding='utf-8', newline='\n').write('\n'.join(out))
        print('[*] injected', len(fields), 'fields into', cls)


if __name__ == '__main__':
    main()
