#!/usr/bin/env python3
"""GM 发放:给指定账号的存档直接加宝石/金币,保持账本自洽。
用法(在服务器上):
  python3 gm_grant.py <uuid或邮箱> --gems 500
  python3 gm_grant.py <uuid或邮箱> --gold 100000
  python3 gm_grant.py <uuid或邮箱> --gems 500 --gold 100000 --dry   # 预演不写
注意:请在该玩家【离线】时执行,否则客户端下次上传会覆盖本次修改。
"""
import sqlite3, json, time, sys, argparse, os
DB = os.path.join(os.path.dirname(os.path.abspath(__file__)), "eternium.db")

def resolve_uuid(c, who):
    if who.startswith("MMID-"):
        return who
    row = c.execute("SELECT mmid FROM accounts WHERE email=?", (who,)).fetchone()
    if not row or not row[0]:
        sys.exit("找不到邮箱 %s 对应的 MMID(该账号可能还没在私服登录过)" % who)
    return row[0]

def ledger_ok(p):
    r = p.get("resources", {}); u = p.get("userdata", {})
    probs = []
    g, gr, gs = r.get("gems"), u.get("totalGemsReceived"), u.get("totalGemsSpent")
    if None not in (g, gr, gs) and g != gr - gs:
        probs.append("宝石账不平 %s!=%s-%s" % (g, gr, gs))
    for name, w in (r.get("goldWallets") or {}).items():
        b, rc, sp = w.get("balance"), w.get("received"), w.get("spent")
        if None not in (b, rc, sp) and b != rc - sp:
            probs.append("金币[%s]账不平 %s!=%s-%s" % (name, b, rc, sp))
    return probs

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("who"); ap.add_argument("--gems", type=int, default=0)
    ap.add_argument("--gold", type=int, default=0); ap.add_argument("--wallet", default="main")
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()
    if a.gems < 0 or a.gold < 0: sys.exit("只支持加正数")
    c = sqlite3.connect(DB)
    uuid = resolve_uuid(c, a.who)
    row = c.execute("SELECT profile, updated_at FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    if not row: sys.exit("该 UUID 在 profiles 表里没有存档: %s" % uuid)
    p = json.loads(row[0])
    pre = ledger_ok(p)
    if pre: sys.exit("改之前账本就不平,先别动,人工看: %s" % pre)
    r = p.setdefault("resources", {}); u = p.setdefault("userdata", {})
    before = {"gems": r.get("gems"), "gold": (r.get("goldWallets",{}).get(a.wallet,{}) or {}).get("balance")}
    if a.gems:
        r["gems"] = (r.get("gems") or 0) + a.gems
        u["totalGemsReceived"] = (u.get("totalGemsReceived") or 0) + a.gems
        if r["gems"] > (u.get("maxGems") or 0): u["maxGems"] = r["gems"]
    if a.gold:
        gw = r.setdefault("goldWallets", {}).setdefault(a.wallet, {"balance":0,"received":0,"spent":0})
        gw["balance"] = (gw.get("balance") or 0) + a.gold
        gw["received"] = (gw.get("received") or 0) + a.gold
    post = ledger_ok(p)
    if post: sys.exit("改完账本不平,已放弃: %s" % post)
    after = {"gems": r.get("gems"), "gold": (r.get("goldWallets",{}).get(a.wallet,{}) or {}).get("balance")}
    print("UUID:", uuid)
    print("宝石: %s -> %s (+%d)" % (before["gems"], after["gems"], a.gems))
    print("金币[%s]: %s -> %s (+%d)" % (a.wallet, before["gold"], after["gold"], a.gold))
    print("账本校验: OK")
    if a.dry:
        print("[dry] 未写入"); return
    c.execute("UPDATE profiles SET profile=?, updated_at=? WHERE uuid=?",
              (json.dumps(p, ensure_ascii=False), int(time.time()), uuid))
    c.commit(); c.close()
    print("已写入。请让该玩家【重新登录】生效(登录会 startup 拉取这份存档)。")

if __name__ == "__main__":
    main()
