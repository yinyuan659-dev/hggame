"""
add_pricing.py - admin-editable product catalog for the in-game payment flow
=============================================================================
Run on the server, next to server.py and catalog_seed.json, AFTER add_create_order.py:

    python3 add_pricing.py          # patch server.py (backup first)
    python3 add_pricing.py --check
    docker restart eternium

Adds
  table pay_products (seeded once from catalog_seed.json)
  GET  /pay/api/catalog.txt   -> game client: "sku\\ttitle\\tdesc\\t¥30\\t30000000\\tCNY" lines
  GET  /pay/api/catalog       -> pay page: JSON
  GET  /admin/prices          -> price editor page (log in at /admin first)
  GET  /admin/api/prices      -> list (admin)
  POST /admin/api/prices      -> {sku, price_cny?, enabled?, title?} (admin)
  PAY_PRODUCTS becomes a live view of the table, so /pay/api/create charges the
  current admin price.
"""

import os, sys, shutil, time

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER_PY = os.path.join(HERE, 'server.py')
MARKER = '# ── PrivSrv product catalog'
NEED = '# ── end PrivSrv paid orders'
ANCHOR = '@app.api_route("/api/{path:path}"'

BLOCK = r'''
# ── PrivSrv product catalog (admin-editable prices) ───────────────────────
CATALOG_SEED = os.path.join(os.path.dirname(os.path.abspath(__file__)), "catalog_seed.json")


def _cat_db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS pay_products("
              "sku TEXT PRIMARY KEY, title TEXT, title_en TEXT, description TEXT, "
              "price_usd REAL, price_cny REAL, enabled INTEGER DEFAULT 1, sort INTEGER DEFAULT 0, "
              "updated_at INTEGER)")
    n = c.execute("SELECT COUNT(*) FROM pay_products").fetchone()[0]
    if n == 0 and os.path.exists(CATALOG_SEED):
        rows = json.load(open(CATALOG_SEED, encoding="utf-8"))
        for i, r in enumerate(rows):
            c.execute("INSERT OR IGNORE INTO pay_products(sku,title,title_en,description,price_usd,price_cny,enabled,sort,updated_at) "
                      "VALUES(?,?,?,?,?,?,?,?,?)",
                      (r["sku"], r.get("title") or r["sku"], r.get("title_en", ""), r.get("description", ""),
                       r.get("price_usd"), r.get("price_cny"), 1 if r.get("enabled", True) else 0, i, int(time.time())))
        c.commit()
        log.info("PAY catalog seeded with %d products", len(rows))
    return c


def _fmt_cny(v):
    v = float(v)
    return "¥%d" % v if v == int(v) else "¥%.2f" % v


def catalog_rows(only_enabled=True):
    c = _cat_db()
    q = "SELECT sku,title,title_en,description,price_usd,price_cny,enabled,sort FROM pay_products"
    if only_enabled:
        q += " WHERE enabled=1"
    rows = c.execute(q + " ORDER BY sort, sku").fetchall()
    c.close()
    return [{"sku": r[0], "title": r[1], "title_en": r[2], "description": r[3], "price_usd": r[4],
             "price_cny": r[5], "enabled": bool(r[6]), "sort": r[7]} for r in rows]


class _LivePrices:
    """dict-like view used by /pay/api/create: sku -> (price_cny, title), enabled only."""
    def _get(self, sku):
        c = _cat_db()
        r = c.execute("SELECT price_cny,title FROM pay_products WHERE sku=? AND enabled=1", (sku,)).fetchone()
        c.close()
        return r

    def __contains__(self, sku):
        return self._get(sku) is not None

    def __getitem__(self, sku):
        r = self._get(sku)
        if r is None:
            raise KeyError(sku)
        return (r[0], r[1])


PAY_PRODUCTS = _LivePrices()


@app.get("/pay/api/catalog.txt")
async def pay_catalog_txt():
    lines = []
    for p in catalog_rows():
        clean = lambda s: str(s or "").replace("\t", " ").replace("\n", " ")
        lines.append("\t".join([clean(p["sku"]), clean(p["title"]), clean(p["description"]),
                                _fmt_cny(p["price_cny"]), str(int(round(float(p["price_cny"]) * 1000000))), "CNY"]))
    return PlainTextResponse("\n".join(lines) + "\n", media_type="text/plain; charset=utf-8")


@app.get("/pay/api/catalog")
async def pay_catalog_json():
    return JSONResponse({"ok": True, "products": [
        {"sku": p["sku"], "title": p["title"], "description": p["description"],
         "price_cny": p["price_cny"], "price": _fmt_cny(p["price_cny"])} for p in catalog_rows()]})


def _admin_ok(request):
    try:
        from admin import _authed
        return _authed(request)
    except Exception:
        return False


@app.get("/admin/api/prices")
async def admin_prices_list(request: Request):
    if not _admin_ok(request):
        return JSONResponse({"ok": False, "msg": "未登录"}, status_code=401)
    return JSONResponse({"ok": True, "products": catalog_rows(only_enabled=False)})


@app.post("/admin/api/prices")
async def admin_prices_update(request: Request):
    if not _admin_ok(request):
        return JSONResponse({"ok": False, "msg": "未登录"}, status_code=401)
    try:
        b = await request.json()
    except Exception:
        b = {}
    sku = str(b.get("sku") or "")
    sets, vals = [], []
    if "price_cny" in b:
        try:
            v = round(float(b["price_cny"]), 2)
        except Exception:
            return JSONResponse({"ok": False, "msg": "价格不是数字"}, status_code=400)
        if v <= 0 or v > 100000:
            return JSONResponse({"ok": False, "msg": "价格超出范围"}, status_code=400)
        sets.append("price_cny=?"); vals.append(v)
    if "enabled" in b:
        sets.append("enabled=?"); vals.append(1 if b["enabled"] else 0)
    if "title" in b and str(b["title"]).strip():
        sets.append("title=?"); vals.append(str(b["title"]).strip()[:60])
    if not sku or not sets:
        return JSONResponse({"ok": False, "msg": "参数不完整"}, status_code=400)
    c = _cat_db()
    cur = c.execute("UPDATE pay_products SET %s, updated_at=? WHERE sku=?" % ", ".join(sets),
                    vals + [int(time.time()), sku])
    c.commit(); c.close()
    if cur.rowcount != 1:
        return JSONResponse({"ok": False, "msg": "商品不存在"}, status_code=404)
    log.info("PAY admin price update sku=%s %s by %s", sku, b, request.client.host if request.client else "?")
    return JSONResponse({"ok": True})


_PRICES_PAGE = """<!DOCTYPE html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>商品价格管理</title>
<style>
body{font-family:-apple-system,"PingFang SC","Microsoft YaHei",sans-serif;margin:0;background:#f5f6f8;color:#1f2329}
header{background:#fff;border-bottom:1px solid #e5e6eb;padding:14px 24px;display:flex;gap:16px;align-items:center}
header h1{font-size:17px;margin:0}header a{font-size:13px;color:#3370ff;text-decoration:none}
main{padding:20px 24px}#msg{font-size:13px;margin-bottom:12px;min-height:18px}
table{border-collapse:collapse;width:100%;background:#fff;border:1px solid #e5e6eb;font-size:13px}
th,td{padding:8px 10px;border-bottom:1px solid #eef0f3;text-align:left;white-space:nowrap}
th{background:#fafbfc;color:#646a73;font-weight:500}td.num{text-align:right;font-variant-numeric:tabular-nums}
input[type=number]{width:84px;padding:4px 6px;border:1px solid #d0d3d6;border-radius:4px;text-align:right}
input[type=text]{width:180px;padding:4px 6px;border:1px solid #d0d3d6;border-radius:4px}
button{padding:4px 12px;border:1px solid #3370ff;background:#3370ff;color:#fff;border-radius:4px;cursor:pointer;font-size:12px}
button:disabled{opacity:.45;cursor:default}tr.off td{color:#a0a4aa}.ok{color:#1a7f37}.err{color:#cf222e}
.tag{font-size:11px;padding:1px 6px;border-radius:3px;background:#eef3ff;color:#3370ff}
</style></head><body>
<header><h1>商品价格管理</h1><a href="/admin">← 返回后台</a></header>
<main><div id="msg"></div>
<table><thead><tr><th>商品 ID</th><th>名称</th><th class="num">原价 (USD)</th><th class="num">售价 (¥)</th><th>上架</th><th></th></tr></thead>
<tbody id="rows"><tr><td colspan="6">加载中…</td></tr></tbody></table></main>
<script>
const $=s=>document.querySelector(s);
function msg(t,c){const m=$('#msg');m.textContent=t;m.className=c||'';}
function esc(s){return String(s??'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));}
async function load(){
  const r=await fetch('/admin/api/prices',{credentials:'same-origin'});
  if(r.status===401){msg('未登录，请先到 /admin 登录后再回来','err');$('#rows').innerHTML='';return;}
  const j=await r.json();
  $('#rows').innerHTML=j.products.map(p=>`<tr data-sku="${esc(p.sku)}" class="${p.enabled?'':'off'}">
    <td>${esc(p.sku)}</td>
    <td><input type="text" class="t" value="${esc(p.title)}"></td>
    <td class="num">${p.price_usd==null?'-':'$'+p.price_usd}</td>
    <td class="num"><input type="number" class="p" min="0.01" step="0.01" value="${p.price_cny}"></td>
    <td><input type="checkbox" class="e" ${p.enabled?'checked':''}></td>
    <td><button class="s">保存</button></td></tr>`).join('');
}
document.addEventListener('click',async ev=>{
  if(!ev.target.classList.contains('s'))return;
  const tr=ev.target.closest('tr'),b=ev.target;b.disabled=true;
  const body={sku:tr.dataset.sku,price_cny:tr.querySelector('.p').value,enabled:tr.querySelector('.e').checked,title:tr.querySelector('.t').value};
  try{const r=await fetch('/admin/api/prices',{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
      const j=await r.json();
      if(j.ok){msg('已保存 '+body.sku+'：¥'+body.price_cny+(body.enabled?'':'（已下架）'),'ok');tr.className=body.enabled?'':'off';}
      else msg('保存失败：'+(j.msg||r.status),'err');}
  catch(e){msg('保存失败：'+e.message,'err');}
  b.disabled=false;
});
load();
</script></body></html>"""


@app.get("/admin/prices", response_class=HTMLResponse)
async def admin_prices_page():
    return HTMLResponse(_PRICES_PAGE)


# The admin router's catch-all GET /admin/{path} was registered earlier and would
# swallow these; move our three admin routes to the front of the routing table.
for _p in ("/admin/prices", "/admin/api/prices"):
    for _r in [r for r in app.router.routes if getattr(r, "path", None) == _p]:
        app.router.routes.remove(_r)
        app.router.routes.insert(0, _r)
# ── end PrivSrv product catalog ───────────────────────────────────────────

'''


def main():
    src = open(SERVER_PY, encoding='utf-8').read()
    if MARKER in src:
        print('[✓] already patched'); return
    if '--check' in sys.argv:
        print('[·] not patched yet'); return
    if NEED not in src:
        print('[!] run add_create_order.py first'); sys.exit(1)
    if ANCHOR not in src:
        print('[!] server.py does not look as expected (no %r)' % ANCHOR); sys.exit(1)
    if not os.path.exists(os.path.join(HERE, 'catalog_seed.json')):
        print('[!] catalog_seed.json missing next to server.py'); sys.exit(1)
    bak = SERVER_PY + '.bak.pricing.%d' % int(time.time())
    shutil.copy2(SERVER_PY, bak)
    i = src.index(ANCHOR)
    src = src[:i] + BLOCK.lstrip('\n') + '\n' + src[i:]
    open(SERVER_PY, 'w', encoding='utf-8').write(src)
    print('[✓] product catalog + /admin/prices added (backup: %s)' % os.path.basename(bak))
    print('    now run: docker restart eternium')


if __name__ == '__main__':
    main()
