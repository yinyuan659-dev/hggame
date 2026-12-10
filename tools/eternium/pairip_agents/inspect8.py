import json, os
CB = r"C:\Users\Administrator\AppData\Local\Temp\eternium_cleanbase"
vals = json.load(open(r'E:\gameqifei\tools\eternium\pairip_agents\string_values.json', encoding='utf-8'))
targets = ['androidx.multidex.MultiDex','com.google.android.datatransport.cct.CCTDestination',
 'com.google.android.datatransport.runtime.scheduling.persistence.SchemaManager',
 'com.ideaworks3d.marmalade.Resources','com.ideaworks3d.marmalade.VFSProvider',
 'com.pairip.StartupLauncher','com.pairip.VMRunner','com.pairip.licensecheck.LicenseClient']
syscls = ['android.os.Build','android.os.Build$VERSION','java.io.File','android.os.Environment']
print('=== system false-positive classes: fields & values ===')
for c in syscls:
    if c in vals:
        print(c, '->', {k:v for k,v in vals[c].items()})
print()
for c in targets:
    p = os.path.join(CB, 'smali', c.replace('.',os.sep)+'.smali')
    txt = open(p, encoding='utf-8').read().split('\n')
    print('\n======', c, '| pairip fields:', len(vals.get(c,{})))
    for k,v in list(vals.get(c,{}).items())[:3]:
        print('   ', k,'=',repr(v))
    # show clinit block
    inside=False
    for ln in txt:
        if '.method' in ln and '<clinit>' in ln:
            inside=True
        if inside:
            print('    |',ln)
        if inside and '.end method' in ln:
            break
