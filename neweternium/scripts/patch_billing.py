#!/usr/bin/env python3
"""
patch_billing.py - Eternium Private Server Billing Patch (Payment Popup)
=========================================================================
Patches the APK billing class to work with the private server.

What it does:
  1. Decompiles the APK with apktool
  2. Replaces Google Play billing with private server billing
  3. Adds PaymentActivity (WebView) + PaymentBridge (JS interface)
  4. Patches AndroidManifest.xml to register PaymentActivity + INTERNET perm
  5. When player taps "Buy" -> WebView pops up with our payment page
  6. After payment -> fires native callback -> game sends createOrder -> done
  7. Rebuilds and signs the APK

Requirements:
  - apktool (brew install apktool)
  - java 11+ (for apksigner)
  - ../android/debug.keystore + apksigner.jar

Usage:
  python3 patch_billing.py <input.apk> [output.apk]
"""

import os, sys, subprocess, shutil

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
ANDROID_DIR = os.path.join(SCRIPT_DIR, '..', 'android')
KEYSTORE = os.path.join(ANDROID_DIR, 'debug.keystore')
APKSIGNER = os.path.join(ANDROID_DIR, 'apksigner.jar')

BILLING_PKG = 'com/ideaworks3d/marmalade/s3eAndroidGooglePlayBilling'
BILLING_CLS = 's3eAndroidGooglePlayBilling'
BILLING_FULL = f'{BILLING_PKG}/{BILLING_CLS}'

PAYMENT_URL = 'https://gamemm.scddcx.com/pay'

# ── Product Catalog ──────────────────────────────────────────────────────
# Built-in fallback prices. The live, admin-editable prices are fetched from
# CATALOG_URL at runtime; this list is only used if that request fails.
CATALOG_URL = 'https://gamemm.scddcx.com/pay/api/catalog.txt'
CATALOG_SEED = os.path.join(SCRIPT_DIR, '..', 'server', 'catalog_seed.json')


def _load_products():
    import json as _json
    try:
        rows = _json.load(open(CATALOG_SEED, encoding='utf-8'))
    except Exception as e:
        print('[!] cannot read %s (%s) - using minimal fallback list' % (CATALOG_SEED, e))
        rows = [{"sku": "gempack_5", "title": "500宝石", "description": "", "price_cny": 30}]
    out = []
    for r in rows:
        if not r.get('enabled', True):
            continue
        cny = float(r['price_cny'])
        price = ('¥%d' % cny) if cny == int(cny) else ('¥%.2f' % cny)
        out.append({"sku": r['sku'], "title": r.get('title') or r['sku'],
                    "desc": (r.get('description') or '').replace('[PRICE]', price),
                    "price": price, "micros": int(round(cny * 1000000)),
                    "type": "inapp", "currency": "CNY"})
    return out


PRODUCTS = _load_products()


def smali_escape(s: str) -> str:
    """Escape string for smali const-string."""
    return s.replace('\\', '\\\\').replace('"', '\\"').replace('\n', '\\n')


# ── Shorthand type refs ──────────────────────────────────────────────────
L  = f'L{BILLING_FULL};'
LI = f'L{BILLING_FULL}$S3eBillingItemInfo;'
LP = f'L{BILLING_FULL}$S3eBillingPurchase;'
LPAY = f'L{BILLING_PKG}/PaymentActivity;'
LBRIDGE = f'L{BILLING_PKG}/PaymentBridge;'


# ═══════════════════════════════════════════════════════════════════════════
#  v2 generators - match the ORIGINAL Marmalade Java contract exactly.
#
#  libs3eAndroidGooglePlayBilling.so resolves, via JNI:
#    instance methods (GetMethodID, NOT static):
#      <init>()V
#      s3eAndroidGooglePlayBillingStart(Ljava/lang/String;)I
#      s3eAndroidGooglePlayBillingStop()V
#      s3eAndroidGooglePlayBillingIsSupported()I            (0 = supported)
#      s3eAndroidGooglePlayBillingRequestProductInformation([Ljava/lang/String;[Ljava/lang/String;)V
#      s3eAndroidGooglePlayBillingRequestPurchase(Ljava/lang/String;ZLjava/lang/String;)V
#      s3eAndroidGooglePlayBillingRequestPurchaseWithoutType(Ljava/lang/String;Ljava/lang/String;)V
#      s3eAndroidGooglePlayBillingConsumeItem(Ljava/lang/String;)V
#      s3eAndroidGooglePlayBillingRestoreTransactions()V
#    fields (GetFieldID) - names/types copied from the original classes:
#      S3eBillingItemInfo: m_ProductID m_Title m_Description m_Price
#                          m_PriceMicros(String!) m_Type m_CurrencyCode
#      S3eBillingPurchase: m_ProductId(lower d!) m_OrderID m_PackageID
#                          m_PurchaseToken m_PurchaseState(I) m_PurchaseTime(J)
#                          m_DeveloperPayload m_JSON m_Signature
#  Callbacks are posted to the main looper (like the real BillingClient does)
#  and always carry a non-null message string.
# ═══════════════════════════════════════════════════════════════════════════

LTASK = f'L{BILLING_PKG}/PrivSrvCallbackTask;'
LCAT = f'L{BILLING_PKG}/PrivSrvCatalogTask;'
STR = 'Ljava/lang/String;'

# callback kinds for postCallback()
K_LIST, K_PURCHASE, K_CONSUME, K_RESTORE = 0, 1, 2, 3


def gen_item_info_smali():
    fields = ['m_CurrencyCode', 'm_Description', 'm_Price', 'm_PriceMicros',
              'm_ProductID', 'm_Title', 'm_Type']
    fdecl = '\n'.join(f'.field public {f}:{STR}' for f in fields)
    return f"""\
.class public {LI}
.super Ljava/lang/Object;
.source "s3eAndroidGooglePlayBilling.java"

.annotation system Ldalvik/annotation/EnclosingClass;
    value = {L}
.end annotation

.annotation system Ldalvik/annotation/InnerClass;
    accessFlags = 0x9
    name = "S3eBillingItemInfo"
.end annotation

{fdecl}

.method public constructor <init>()V
    .registers 1
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    return-void
.end method
"""


def gen_purchase_smali():
    return f"""\
.class public {LP}
.super Ljava/lang/Object;
.source "s3eAndroidGooglePlayBilling.java"

.annotation system Ldalvik/annotation/EnclosingClass;
    value = {L}
.end annotation

.annotation system Ldalvik/annotation/InnerClass;
    accessFlags = 0x9
    name = "S3eBillingPurchase"
.end annotation

.field public m_DeveloperPayload:{STR}
.field public m_JSON:{STR}
.field public m_OrderID:{STR}
.field public m_PackageID:{STR}
.field public m_ProductId:{STR}
.field public m_PurchaseState:I
.field public m_PurchaseTime:J
.field public m_PurchaseToken:{STR}
.field public m_Signature:{STR}

.method public constructor <init>()V
    .registers 1
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    return-void
.end method
"""


def gen_task_smali():
    """Runnable that delivers one native callback on the main thread."""
    return f"""\
.class public {LTASK}
.super Ljava/lang/Object;
.source "PrivSrvCallbackTask.java"

.implements Ljava/lang/Runnable;

.field private kind:I
.field private code:I
.field private msg:{STR}
.field private obj:Ljava/lang/Object;

.method public constructor <init>(II{STR}Ljava/lang/Object;)V
    .registers 5
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    iput p1, p0, {LTASK}->kind:I
    iput p2, p0, {LTASK}->code:I
    iput-object p3, p0, {LTASK}->msg:{STR}
    iput-object p4, p0, {LTASK}->obj:Ljava/lang/Object;
    return-void
.end method

.method public run()V
    .registers 6
    iget v0, p0, {LTASK}->kind:I
    iget v1, p0, {LTASK}->code:I
    iget-object v2, p0, {LTASK}->msg:{STR}
    iget-object v3, p0, {LTASK}->obj:Ljava/lang/Object;

    if-nez v0, :not_list
    check-cast v3, [{LI}
    invoke-static {{v1, v2, v3}}, {L}->safe_native_LIST_PRODUCTS_CALLBACK(I{STR}[{LI})V
    return-void

    :not_list
    const/4 v4, {K_PURCHASE}
    if-ne v0, v4, :not_purchase
    check-cast v3, {LP}
    invoke-static {{v1, v2, v3}}, {L}->safe_native_PURCHASE_CALLBACK(I{STR}{LP})V
    return-void

    :not_purchase
    const/4 v4, {K_CONSUME}
    if-ne v0, v4, :restore
    invoke-static {{v1, v2}}, {L}->safe_native_CONSUME_CALLBACK(I{STR})V
    return-void

    :restore
    check-cast v3, [{LP}
    invoke-static {{v1, v2, v3}}, {L}->safe_native_RESTORE_CALLBACK(I{STR}[{LP})V
    return-void
.end method
"""


def gen_catalog_task_smali():
    """Runnable: fetch live catalog from the server, build items, post LIST callback."""
    return f"""\
.class public {LCAT}
.super Ljava/lang/Object;
.source "PrivSrvCatalogTask.java"

.implements Ljava/lang/Runnable;

.field private skus:[{STR}

.method public constructor <init>([{STR})V
    .registers 2
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    iput-object p1, p0, {LCAT}->skus:[{STR}
    return-void
.end method

.method public run()V
    .registers 6
    invoke-static {{}}, {L}->fetchCatalog()Ljava/util/HashMap;
    move-result-object v0
    iget-object v1, p0, {LCAT}->skus:[{STR}
    invoke-static {{v1, v0}}, {L}->buildItems([{STR}Ljava/util/HashMap;)[{LI}
    move-result-object v1
    const/4 v2, {K_LIST}
    const/4 v3, 0x0
    const-string v4, "OK"
    invoke-static {{v2, v3, v4, v1}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V
    return-void
.end method
"""


def gen_payment_bridge_smali():
    return f"""\
.class public {LBRIDGE}
.super Ljava/lang/Object;
.source "PaymentBridge.java"

.field private activity:{LPAY}

.method public constructor <init>({LPAY})V
    .registers 2
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    iput-object p1, p0, {LBRIDGE}->activity:{LPAY}
    return-void
.end method

# JS: PrivSrvBridge.onPaymentSuccess(sku, orderId)
.method public onPaymentSuccess({STR}{STR})V
    .registers 4
    .annotation runtime Landroid/webkit/JavascriptInterface;
    .end annotation
    iget-object v0, p0, {LBRIDGE}->activity:{LPAY}
    invoke-virtual {{v0, p1, p2}}, {LPAY}->completePurchase({STR}{STR})V
    return-void
.end method

# JS: PrivSrvBridge.onPaymentCancel()
.method public onPaymentCancel()V
    .registers 2
    .annotation runtime Landroid/webkit/JavascriptInterface;
    .end annotation
    iget-object v0, p0, {LBRIDGE}->activity:{LPAY}
    invoke-virtual {{v0}}, Landroid/app/Activity;->finish()V
    return-void
.end method
"""


def gen_payment_activity_smali():
    url = smali_escape(PAYMENT_URL)
    return f"""\
.class public {LPAY}
.super Landroid/app/Activity;
.source "PaymentActivity.java"

.field private webView:Landroid/webkit/WebView;
.field private payload:{STR}
.field private volatile done:Z

.method public constructor <init>()V
    .registers 1
    invoke-direct {{p0}}, Landroid/app/Activity;-><init>()V
    return-void
.end method

.method public static sb({STR}{STR})Ljava/lang/StringBuilder;
    .registers 3
    new-instance v0, Ljava/lang/StringBuilder;
    invoke-direct {{v0}}, Ljava/lang/StringBuilder;-><init>()V
    invoke-virtual {{v0, p0}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v0, p1}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    return-object v0
.end method

.method protected onCreate(Landroid/os/Bundle;)V
    .registers 8
    invoke-super {{p0, p1}}, Landroid/app/Activity;->onCreate(Landroid/os/Bundle;)V

    invoke-virtual {{p0}}, Landroid/app/Activity;->getIntent()Landroid/content/Intent;
    move-result-object v0
    const-string v1, "sku"
    invoke-virtual {{v0, v1}}, Landroid/content/Intent;->getStringExtra({STR}){STR}
    move-result-object v2
    if-nez v2, :sku_ok
    const-string v2, ""
    :sku_ok
    const-string v1, "payload"
    invoke-virtual {{v0, v1}}, Landroid/content/Intent;->getStringExtra({STR}){STR}
    move-result-object v3
    if-nez v3, :payload_ok
    const-string v3, ""
    :payload_ok
    iput-object v3, p0, {LPAY}->payload:{STR}

    new-instance v0, Landroid/webkit/WebView;
    invoke-direct {{v0, p0}}, Landroid/webkit/WebView;-><init>(Landroid/content/Context;)V
    iput-object v0, p0, {LPAY}->webView:Landroid/webkit/WebView;

    invoke-virtual {{v0}}, Landroid/webkit/WebView;->getSettings()Landroid/webkit/WebSettings;
    move-result-object v1
    const/4 v4, 0x1
    invoke-virtual {{v1, v4}}, Landroid/webkit/WebSettings;->setJavaScriptEnabled(Z)V
    invoke-virtual {{v1, v4}}, Landroid/webkit/WebSettings;->setDomStorageEnabled(Z)V

    # keep navigation inside the WebView
    new-instance v1, Landroid/webkit/WebViewClient;
    invoke-direct {{v1}}, Landroid/webkit/WebViewClient;-><init>()V
    invoke-virtual {{v0, v1}}, Landroid/webkit/WebView;->setWebViewClient(Landroid/webkit/WebViewClient;)V

    new-instance v1, {LBRIDGE}
    invoke-direct {{v1, p0}}, {LBRIDGE}-><init>({LPAY})V
    const-string v4, "PrivSrvBridge"
    invoke-virtual {{v0, v1, v4}}, Landroid/webkit/WebView;->addJavascriptInterface(Ljava/lang/Object;{STR})V

    # url = PAYMENT_URL?sku=<sku>&payload=<urlencoded payload>
    const-string v1, "{url}?sku="
    invoke-static {{v1, v2}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v1
    const-string v4, "&payload="
    invoke-virtual {{v1, v4}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-static {{v3}}, Landroid/net/Uri;->encode({STR}){STR}
    move-result-object v4
    invoke-virtual {{v1, v4}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v1

    const-string v4, "PrivSrvBilling"
    const-string v5, "PaymentActivity loading: "
    invoke-static {{v5, v1}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v5
    invoke-virtual {{v5}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v5
    invoke-static {{v4, v5}}, Landroid/util/Log;->d({STR}{STR})I

    invoke-virtual {{p0, v0}}, Landroid/app/Activity;->setContentView(Landroid/view/View;)V
    invoke-virtual {{v0, v1}}, Landroid/webkit/WebView;->loadUrl({STR})V
    return-void
.end method


# Called from the JS bridge thread after the payment page reports success.
.method public completePurchase({STR}{STR})V
    .registers 10
    # p1 = sku, p2 = orderId
    iget-boolean v0, p0, {LPAY}->done:Z
    if-eqz v0, :go
    return-void
    :go
    const/4 v0, 0x1
    iput-boolean v0, p0, {LPAY}->done:Z

    if-nez p2, :order_ok
    const-string p2, ""
    :order_ok

    const-string v0, "PrivSrvBilling"
    const-string v1, "Purchase OK sku="
    invoke-static {{v1, p1}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v1
    const-string v2, " order="
    invoke-virtual {{v1, v2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1, p2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v1
    invoke-static {{v0, v1}}, Landroid/util/Log;->d({STR}{STR})I

    new-instance v0, {LP}
    invoke-direct {{v0}}, {LP}-><init>()V

    iput-object p1, v0, {LP}->m_ProductId:{STR}
    iput-object p2, v0, {LP}->m_OrderID:{STR}

    invoke-virtual {{p0}}, Landroid/app/Activity;->getPackageName(){STR}
    move-result-object v1
    iput-object v1, v0, {LP}->m_PackageID:{STR}

    const-string v1, "pstoken-"
    invoke-static {{v1, p2}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v1
    invoke-virtual {{v1}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v3
    iput-object v3, v0, {LP}->m_PurchaseToken:{STR}

    const/4 v1, 0x0
    iput v1, v0, {LP}->m_PurchaseState:I

    invoke-static {{}}, Ljava/lang/System;->currentTimeMillis()J
    move-result-wide v4
    iput-wide v4, v0, {LP}->m_PurchaseTime:J

    iget-object v1, p0, {LPAY}->payload:{STR}
    iput-object v1, v0, {LP}->m_DeveloperPayload:{STR}

    const-string v1, ""
    iput-object v1, v0, {LP}->m_Signature:{STR}

    # m_JSON = {{"orderId":"..","productId":"..","purchaseToken":"..","purchaseTime":N,"purchaseState":0}}
    const-string v1, "{{\\"orderId\\":\\""
    invoke-static {{v1, p2}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v1
    const-string v2, "\\",\\"productId\\":\\""
    invoke-virtual {{v1, v2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1, p1}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    const-string v2, "\\",\\"purchaseToken\\":\\""
    invoke-virtual {{v1, v2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1, v3}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    const-string v2, "\\",\\"purchaseTime\\":"
    invoke-virtual {{v1, v2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1, v4, v5}}, Ljava/lang/StringBuilder;->append(J)Ljava/lang/StringBuilder;
    const-string v2, ",\\"purchaseState\\":0}}"
    invoke-virtual {{v1, v2}}, Ljava/lang/StringBuilder;->append({STR})Ljava/lang/StringBuilder;
    invoke-virtual {{v1}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v1
    iput-object v1, v0, {LP}->m_JSON:{STR}

    # PURCHASE_CALLBACK(0, "OK", purchase) on main thread
    const/4 v1, {K_PURCHASE}
    const/4 v2, 0x0
    const-string v3, "OK"
    invoke-static {{v1, v2, v3, v0}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V

    invoke-virtual {{p0}}, Landroid/app/Activity;->finish()V
    return-void
.end method


# Closed without paying (back key / cancel button) -> USER_CANCELED (1)
.method protected onDestroy()V
    .registers 5
    iget-boolean v0, p0, {LPAY}->done:Z
    if-nez v0, :skip_cancel
    const/4 v0, 0x1
    iput-boolean v0, p0, {LPAY}->done:Z
    const-string v0, "PrivSrvBilling"
    const-string v1, "Payment cancelled"
    invoke-static {{v0, v1}}, Landroid/util/Log;->d({STR}{STR})I
    const/4 v0, {K_PURCHASE}
    const/4 v1, 0x1
    const-string v2, "User canceled"
    const/4 v3, 0x0
    invoke-static {{v0, v1, v2, v3}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V
    :skip_cancel

    iget-object v0, p0, {LPAY}->webView:Landroid/webkit/WebView;
    if-eqz v0, :no_wv
    invoke-virtual {{v0}}, Landroid/webkit/WebView;->destroy()V
    :no_wv
    invoke-super {{p0}}, Landroid/app/Activity;->onDestroy()V
    return-void
.end method
"""


def gen_catalog_clinit():
    """<clinit> body lines: sCatalog.put(sku, new String[]{title,desc,price,micros,currency})."""
    out = []
    for p in PRODUCTS:
        out.append(f'    # {p["sku"]}')
        out.append('    const/4 v2, 0x5')
        out.append(f'    new-array v1, v2, [{STR}')
        vals = [p['title'], p['desc'], p['price'], str(p['micros']), p['currency']]
        for i, v in enumerate(vals):
            out.append(f'    const/4 v2, {i}')
            out.append(f'    const-string v3, "{smali_escape(v)}"')
            out.append('    aput-object v3, v1, v2')
        out.append(f'    const-string v4, "{smali_escape(p["sku"])}"')
        out.append('    invoke-virtual {v0, v4, v1}, Ljava/util/HashMap;->put(Ljava/lang/Object;Ljava/lang/Object;)Ljava/lang/Object;')
        out.append('')
    return '\n'.join(out)


def _safe_native(name, sig, nregs_params):
    regs = ', '.join(f'p{i}' for i in range(nregs_params))
    return f"""\
.method public static safe_{name}({sig})V
    .registers {nregs_params + 3}
    :try_s
    invoke-static {{{regs}}}, {L}->{name}({sig})V
    :try_e
    .catch Ljava/lang/Throwable; {{:try_s .. :try_e}} :err
    return-void
    :err
    move-exception v0
    const-string v1, "PrivSrvBilling"
    const-string v2, "{name} failed"
    invoke-static {{v1, v2, v0}}, Landroid/util/Log;->e({STR}{STR}Ljava/lang/Throwable;)I
    return-void
.end method
"""


def gen_billing_class_smali():
    sig_list = f'I{STR}[{LI}'
    sig_purchase = f'I{STR}{LP}'
    sig_consume = f'I{STR}'
    sig_restore = f'I{STR}[{LP}'
    return f"""\
.class public {L}
.super Ljava/lang/Object;
.source "s3eAndroidGooglePlayBilling.java"

.annotation system Ldalvik/annotation/MemberClasses;
    value = {{
        {LI},
        {LP}
    }}
.end annotation

.field private static final TAG:{STR} = "PrivSrvBilling"
.field private static sCatalog:Ljava/util/HashMap;


# ── natives (registered by libs3eAndroidGooglePlayBilling.so) ────────────
.method public static native native_CONSUME_CALLBACK({sig_consume})V
.end method

.method public static native native_LIST_PRODUCTS_CALLBACK({sig_list})V
.end method

.method public static native native_PURCHASE_CALLBACK({sig_purchase})V
.end method

.method public static native native_RESTORE_CALLBACK({sig_restore})V
.end method


.method static constructor <clinit>()V
    .registers 5
    new-instance v0, Ljava/util/HashMap;
    invoke-direct {{v0}}, Ljava/util/HashMap;-><init>()V
    sput-object v0, {L}->sCatalog:Ljava/util/HashMap;

{gen_catalog_clinit()}
    return-void
.end method

.method public constructor <init>()V
    .registers 1
    invoke-direct {{p0}}, Ljava/lang/Object;-><init>()V
    return-void
.end method


{_safe_native('native_LIST_PRODUCTS_CALLBACK', sig_list, 3)}
{_safe_native('native_PURCHASE_CALLBACK', sig_purchase, 3)}
{_safe_native('native_CONSUME_CALLBACK', sig_consume, 2)}
{_safe_native('native_RESTORE_CALLBACK', sig_restore, 3)}

# post a native callback to the main thread (kind: 0 list,1 purchase,2 consume,3 restore)
.method public static postCallback(II{STR}Ljava/lang/Object;)V
    .registers 8
    new-instance v0, {LTASK}
    invoke-direct {{v0, p0, p1, p2, p3}}, {LTASK}-><init>(II{STR}Ljava/lang/Object;)V
    new-instance v1, Landroid/os/Handler;
    invoke-static {{}}, Landroid/os/Looper;->getMainLooper()Landroid/os/Looper;
    move-result-object v2
    invoke-direct {{v1, v2}}, Landroid/os/Handler;-><init>(Landroid/os/Looper;)V
    const-wide/16 v2, 0x32
    invoke-virtual {{v1, v0, v2, v3}}, Landroid/os/Handler;->postDelayed(Ljava/lang/Runnable;J)Z
    return-void
.end method

.method private static log({STR})V
    .registers 2
    const-string v0, "PrivSrvBilling"
    invoke-static {{v0, p0}}, Landroid/util/Log;->d({STR}{STR})I
    return-void
.end method


# ── API called from native (instance methods, original signatures) ──────

.method public s3eAndroidGooglePlayBillingStart({STR})I
    .registers 3
    const-string v0, "BillingStart (PrivSrv payment popup)"
    invoke-static {{v0}}, {L}->log({STR})V
    const/4 v0, 0x0
    return v0
.end method

.method public s3eAndroidGooglePlayBillingStop()V
    .registers 2
    const-string v0, "BillingStop"
    invoke-static {{v0}}, {L}->log({STR})V
    return-void
.end method

.method public s3eAndroidGooglePlayBillingIsSupported()I
    .registers 2
    const/4 v0, 0x0
    return v0
.end method

.method public s3eAndroidGooglePlayBillingRequestProductInformation([{STR}[{STR})V
    .registers 6
    const-string v0, "RequestProductInformation (fetching live catalog)"
    invoke-static {{v0}}, {L}->log({STR})V
    new-instance v0, Ljava/lang/Thread;
    new-instance v1, {LCAT}
    invoke-direct {{v1, p1}}, {LCAT}-><init>([{STR})V
    invoke-direct {{v0, v1}}, Ljava/lang/Thread;-><init>(Ljava/lang/Runnable;)V
    invoke-virtual {{v0}}, Ljava/lang/Thread;->start()V
    return-void
.end method

# Build ItemInfo[] for the requested skus. remote (may be null) wins over the
# built-in sCatalog; unknown skus get a placeholder so the shop still loads.
.method public static buildItems([{STR}Ljava/util/HashMap;)[{LI}
    .registers 12
    const/4 v0, 0x0
    if-eqz p0, :got_len
    array-length v0, p0
    :got_len
    new-array v1, v0, [{LI}
    sget-object v8, {L}->sCatalog:Ljava/util/HashMap;
    const/4 v2, 0x0

    :loop
    if-ge v2, v0, :done
    aget-object v3, p0, v2
    if-nez v3, :sku_ok
    const-string v3, ""
    :sku_ok
    new-instance v4, {LI}
    invoke-direct {{v4}}, {LI}-><init>()V
    iput-object v3, v4, {LI}->m_ProductID:{STR}
    const-string v6, "inapp"
    iput-object v6, v4, {LI}->m_Type:{STR}

    const/4 v5, 0x0
    if-eqz p1, :try_local
    invoke-virtual {{p1, v3}}, Ljava/util/HashMap;->get(Ljava/lang/Object;)Ljava/lang/Object;
    move-result-object v5
    :try_local
    if-nez v5, :known
    invoke-virtual {{v8, v3}}, Ljava/util/HashMap;->get(Ljava/lang/Object;)Ljava/lang/Object;
    move-result-object v5
    if-nez v5, :known

    iput-object v3, v4, {LI}->m_Title:{STR}
    iput-object v3, v4, {LI}->m_Description:{STR}
    const-string v6, "\\u00a5--"
    iput-object v6, v4, {LI}->m_Price:{STR}
    const-string v6, "0"
    iput-object v6, v4, {LI}->m_PriceMicros:{STR}
    const-string v6, "CNY"
    iput-object v6, v4, {LI}->m_CurrencyCode:{STR}
    goto :store

    :known
    check-cast v5, [{STR}
    const/4 v7, 0x0
    aget-object v6, v5, v7
    iput-object v6, v4, {LI}->m_Title:{STR}
    const/4 v7, 0x1
    aget-object v6, v5, v7
    iput-object v6, v4, {LI}->m_Description:{STR}
    const/4 v7, 0x2
    aget-object v6, v5, v7
    iput-object v6, v4, {LI}->m_Price:{STR}
    const/4 v7, 0x3
    aget-object v6, v5, v7
    iput-object v6, v4, {LI}->m_PriceMicros:{STR}
    const/4 v7, 0x4
    aget-object v6, v5, v7
    iput-object v6, v4, {LI}->m_CurrencyCode:{STR}

    :store
    aput-object v4, v1, v2
    add-int/lit8 v2, v2, 0x1
    goto :loop

    :done
    return-object v1
.end method

# GET CATALOG_URL -> HashMap sku -> String[5]{{title,desc,price,micros,currency}}; null on failure.
.method public static fetchCatalog()Ljava/util/HashMap;
    .registers 14
    :try_start
    new-instance v0, Ljava/net/URL;
    const-string v1, "{CATALOG_URL}"
    invoke-direct {{v0, v1}}, Ljava/net/URL;-><init>({STR})V
    invoke-virtual {{v0}}, Ljava/net/URL;->openConnection()Ljava/net/URLConnection;
    move-result-object v0
    check-cast v0, Ljava/net/HttpURLConnection;
    const/16 v1, 0x1770
    invoke-virtual {{v0, v1}}, Ljava/net/HttpURLConnection;->setConnectTimeout(I)V
    invoke-virtual {{v0, v1}}, Ljava/net/HttpURLConnection;->setReadTimeout(I)V
    invoke-virtual {{v0}}, Ljava/net/HttpURLConnection;->getResponseCode()I
    move-result v1
    const/16 v2, 0xc8
    if-ne v1, v2, :fail
    invoke-virtual {{v0}}, Ljava/net/HttpURLConnection;->getInputStream()Ljava/io/InputStream;
    move-result-object v1
    new-instance v2, Ljava/util/Scanner;
    const-string v3, "UTF-8"
    invoke-direct {{v2, v1, v3}}, Ljava/util/Scanner;-><init>(Ljava/io/InputStream;{STR})V
    const-string v3, "\\\\A"
    invoke-virtual {{v2, v3}}, Ljava/util/Scanner;->useDelimiter({STR})Ljava/util/Scanner;
    invoke-virtual {{v2}}, Ljava/util/Scanner;->hasNext()Z
    move-result v3
    if-eqz v3, :fail
    invoke-virtual {{v2}}, Ljava/util/Scanner;->next(){STR}
    move-result-object v3
    invoke-virtual {{v2}}, Ljava/util/Scanner;->close()V
    invoke-virtual {{v0}}, Ljava/net/HttpURLConnection;->disconnect()V

    new-instance v4, Ljava/util/HashMap;
    invoke-direct {{v4}}, Ljava/util/HashMap;-><init>()V
    const-string v5, "\\n"
    invoke-virtual {{v3, v5}}, Ljava/lang/String;->split({STR})[{STR}
    move-result-object v5
    array-length v6, v5
    const/4 v7, 0x0
    :loop
    if-ge v7, v6, :parsed
    aget-object v8, v5, v7
    const-string v9, "\\t"
    const/4 v10, -0x1
    invoke-virtual {{v8, v9, v10}}, Ljava/lang/String;->split({STR}I)[{STR}
    move-result-object v8
    array-length v9, v8
    const/4 v10, 0x6
    if-lt v9, v10, :next
    const/4 v9, 0x1
    invoke-static {{v8, v9, v10}}, Ljava/util/Arrays;->copyOfRange([Ljava/lang/Object;II)[Ljava/lang/Object;
    move-result-object v9
    check-cast v9, [{STR}
    const/4 v10, 0x0
    aget-object v10, v8, v10
    invoke-virtual {{v4, v10, v9}}, Ljava/util/HashMap;->put(Ljava/lang/Object;Ljava/lang/Object;)Ljava/lang/Object;
    :next
    add-int/lit8 v7, v7, 0x1
    goto :loop

    :parsed
    invoke-virtual {{v4}}, Ljava/util/HashMap;->size()I
    move-result v5
    if-eqz v5, :fail
    const-string v6, "catalog loaded from server"
    invoke-static {{v6}}, {L}->log({STR})V
    return-object v4
    :try_end
    .catch Ljava/lang/Throwable; {{:try_start .. :try_end}} :err

    :fail
    const-string v6, "catalog fetch failed, using built-in prices"
    invoke-static {{v6}}, {L}->log({STR})V
    const/4 v0, 0x0
    return-object v0

    :err
    move-exception v0
    const-string v1, "PrivSrvBilling"
    const-string v2, "catalog fetch error, using built-in prices"
    invoke-static {{v1, v2, v0}}, Landroid/util/Log;->w({STR}{STR}Ljava/lang/Throwable;)I
    const/4 v0, 0x0
    return-object v0
.end method

.method public s3eAndroidGooglePlayBillingRequestPurchase({STR}Z{STR})V
    .registers 9
    # p1 = sku, p2 = (unused flag), p3 = developer payload
    const-string v0, "RequestPurchase sku="
    invoke-static {{v0, p1}}, {LPAY}->sb({STR}{STR})Ljava/lang/StringBuilder;
    move-result-object v0
    invoke-virtual {{v0}}, Ljava/lang/StringBuilder;->toString(){STR}
    move-result-object v0
    invoke-static {{v0}}, {L}->log({STR})V

    invoke-static {{}}, Lcom/ideaworks3d/marmalade/LoaderAPI;->getActivity()Lcom/ideaworks3d/marmalade/LoaderActivity;
    move-result-object v1
    if-eqz v1, :fail

    new-instance v2, Landroid/content/Intent;
    const-class v3, {LPAY}
    invoke-direct {{v2, v1, v3}}, Landroid/content/Intent;-><init>(Landroid/content/Context;Ljava/lang/Class;)V
    const-string v3, "sku"
    invoke-virtual {{v2, v3, p1}}, Landroid/content/Intent;->putExtra({STR}{STR})Landroid/content/Intent;
    const-string v3, "payload"
    invoke-virtual {{v2, v3, p3}}, Landroid/content/Intent;->putExtra({STR}{STR})Landroid/content/Intent;

    :try_s
    invoke-virtual {{v1, v2}}, Landroid/app/Activity;->startActivity(Landroid/content/Intent;)V
    :try_e
    .catch Ljava/lang/Throwable; {{:try_s .. :try_e}} :err
    return-void

    :err
    move-exception v0
    const-string v1, "PrivSrvBilling"
    const-string v2, "startActivity(PaymentActivity) failed"
    invoke-static {{v1, v2, v0}}, Landroid/util/Log;->e({STR}{STR}Ljava/lang/Throwable;)I

    :fail
    const/4 v0, {K_PURCHASE}
    const/4 v1, 0x6
    const-string v2, "Payment page unavailable"
    const/4 v3, 0x0
    invoke-static {{v0, v1, v2, v3}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V
    return-void
.end method

.method public s3eAndroidGooglePlayBillingRequestPurchaseWithoutType({STR}{STR})V
    .registers 4
    const/4 v0, 0x1
    invoke-virtual {{p0, p1, v0, p2}}, {L}->s3eAndroidGooglePlayBillingRequestPurchase({STR}Z{STR})V
    return-void
.end method

.method public s3eAndroidGooglePlayBillingConsumeItem({STR})V
    .registers 6
    const-string v0, "ConsumeItem"
    invoke-static {{v0}}, {L}->log({STR})V
    const/4 v0, {K_CONSUME}
    const/4 v1, 0x0
    const-string v2, "OK"
    const/4 v3, 0x0
    invoke-static {{v0, v1, v2, v3}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V
    return-void
.end method

.method public s3eAndroidGooglePlayBillingRestoreTransactions()V
    .registers 5
    const-string v0, "RestoreTransactions"
    invoke-static {{v0}}, {L}->log({STR})V
    const/4 v1, 0x0
    new-array v3, v1, [{LP}
    const/4 v0, {K_RESTORE}
    const-string v2, "OK"
    invoke-static {{v0, v1, v2, v3}}, {L}->postCallback(II{STR}Ljava/lang/Object;)V
    return-void
.end method
"""


# ═══════════════════════════════════════════════════════════════════════════
#  Manifest patching
# ═══════════════════════════════════════════════════════════════════════════
def patch_manifest(manifest_path):
    with open(manifest_path, 'r', encoding='utf-8') as f:
        content = f.read()

    changed = False

    # INTERNET permission
    if 'android.permission.INTERNET' not in content:
        content = content.replace(
            '<application',
            '    <uses-permission android:name="android.permission.INTERNET" />\n\n    <application',
            1
        )
        changed = True
        print('  + INTERNET permission')

    # PaymentActivity
    act_name = 'com.ideaworks3d.marmalade.s3eAndroidGooglePlayBilling.PaymentActivity'
    if act_name not in content:
        act_xml = (
            '\n        <activity\n'
            f'            android:name="{act_name}"\n'
            '            android:theme="@android:style/Theme.NoTitleBar.Fullscreen"\n'
            '            android:configChanges="orientation|screenSize|keyboardHidden"\n'
            '            android:screenOrientation="sensorLandscape"\n'
            '            android:exported="false" />\n'
        )
        content = content.replace('</application>', act_xml + '    </application>')
        changed = True
        print('  + PaymentActivity registered')

    if changed:
        with open(manifest_path, 'w', encoding='utf-8') as f:
            f.write(content)
    else:
        print('  (already patched)')



# ═══════════════════════════════════════════════════════════════════════════
#  Native host patch: point leftover official API URLs at our server
#  (status server decides server_URL at startup; if it stays official, the game
#   switches to android-mm.makingfun.com and createOrder never reaches us)
# ═══════════════════════════════════════════════════════════════════════════
NEW_HOST = b"gamemm.scddcx.com"
OLD_API_HOSTS = [b"status.mm.makingfun.com", b"android-mm.makingfun.com",
                 b"eternium.makingfun.com", b"mfp.makingfun.com"]


def patch_lib_hosts(dec):
    import re as _re
    total = 0
    for root, _dirs, files in os.walk(os.path.join(dec, 'lib')):
        for fn in files:
            if fn != 'libAPPmageandminions.so':
                continue
            path = os.path.join(root, fn)
            data = bytearray(open(path, 'rb').read())
            size = len(data)
            n = 0
            for host in OLD_API_HOSTS:
                for m in list(_re.finditer(_re.escape(host), bytes(data))):
                    o = m.start()
                    start = data.rfind(b"http", max(0, o - 10), o)
                    if start < 0:
                        continue
                    end = data.index(b"\x00", o)
                    old_url = bytes(data[start:end])
                    hp = old_url.index(host)
                    new_url = old_url[:hp] + NEW_HOST + old_url[hp + len(host):]
                    if len(new_url) > len(old_url):
                        print('  [!] skip (longer):', old_url); continue
                    data[start:start + len(old_url)] = new_url + b"\x00" * (len(old_url) - len(new_url))
                    print('  %s: %s -> %s' % (os.path.relpath(path, dec), old_url.decode(), new_url.decode()))
                    n += 1
            assert len(data) == size, 'size changed'
            if n:
                open(path, 'wb').write(data)
            total += n
    if not total:
        print('  (no official API URLs left)')
    return total

# ═══════════════════════════════════════════════════════════════════════════
#  Build flow
# ═══════════════════════════════════════════════════════════════════════════
def run(cmd, **kw):
    print(f'  $ {cmd}')
    r = subprocess.run(cmd, shell=True, capture_output=True, text=True, **kw)
    if r.returncode != 0:
        print(f'  STDOUT: {r.stdout[:300]}')
        print(f'  STDERR: {r.stderr[:500]}')
        raise RuntimeError(f'Command failed (exit {r.returncode}): {cmd}')
    return r


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    input_apk = os.path.abspath(sys.argv[1])
    if len(sys.argv) >= 3:
        output_apk = os.path.abspath(sys.argv[2])
    else:
        base = os.path.splitext(os.path.basename(input_apk))[0]
        output_apk = os.path.join(os.path.dirname(input_apk), f'{base}_billing.apk')

    if not os.path.isfile(input_apk):
        print(f'[!] APK not found: {input_apk}'); sys.exit(1)

    # Check tools
    for tool in ['apktool', 'java']:
        if subprocess.run(f'which {tool}', shell=True, capture_output=True).returncode != 0:
            print(f'[!] {tool} not found. Install it first.')
            if tool == 'apktool':
                print('    brew install apktool')
                print('    or: https://ibotpeaches.github.io/Apktool/install/')
            sys.exit(1)
    if not os.path.isfile(KEYSTORE):
        print(f'[!] Keystore not found: {KEYSTORE}'); sys.exit(1)

    work = os.path.join(os.path.dirname(input_apk), '_billing_patch_work')
    dec = os.path.join(work, 'decompiled')

    # 1. Decompile
    print(f'\n[1/6] Decompiling APK...')
    if os.path.exists(work):
        shutil.rmtree(work)
    os.makedirs(work)
    run(f'apktool d -f -o "{dec}" "{input_apk}"')

    # 2. Locate billing smali
    print(f'\n[2/6] Locating billing smali...')
    smali_root = None
    for d in sorted(os.listdir(dec)):
        if d.startswith('smali'):
            cand = os.path.join(dec, d, BILLING_PKG)
            if os.path.isdir(cand):
                smali_root = os.path.join(dec, d)
                print(f'  Found in {d}/')
                break
    if not smali_root:
        smali_root = os.path.join(dec, 'smali')
        print('  Not found, creating in smali/')

    billing_dir = os.path.join(smali_root, BILLING_PKG)
    os.makedirs(billing_dir, exist_ok=True)

    # 3. Backup
    print(f'\n[3/6] Backing up originals...')
    bak = os.path.join(work, 'backup')
    os.makedirs(bak, exist_ok=True)
    for f in os.listdir(billing_dir):
        if f.endswith('.smali'):
            shutil.copy2(os.path.join(billing_dir, f), os.path.join(bak, f))
            print(f'  {f}')

    # 4. Write patched smali
    print(f'\n[4/6] Writing patched smali (7 files)...')

    # Clear old
    for f in os.listdir(billing_dir):
        if f.endswith('.smali'):
            os.remove(os.path.join(billing_dir, f))
    # NOTE: keep util/ - util/HCL/* are obfuscated helper classes used by
    # LoaderGL, Firebase, androidx, kotlin etc. Deleting them crashes the game
    # at startup (NoClassDefFoundError util/HCL/fEXdq -> SIGNAL 11).

    files = {
        f'{BILLING_CLS}.smali':                   gen_billing_class_smali(),
        f'{BILLING_CLS}$S3eBillingItemInfo.smali': gen_item_info_smali(),
        f'{BILLING_CLS}$S3eBillingPurchase.smali': gen_purchase_smali(),
        'PaymentActivity.smali':                  gen_payment_activity_smali(),
        'PaymentBridge.smali':                    gen_payment_bridge_smali(),
        'PrivSrvCallbackTask.smali':              gen_task_smali(),
        'PrivSrvCatalogTask.smali':               gen_catalog_task_smali(),
    }
    for name, content in files.items():
        path = os.path.join(billing_dir, name)
        with open(path, 'w', encoding='utf-8') as fh:
            fh.write(content)
        print(f'  {name} ({len(content)} bytes)')

    # 5. Patch manifest
    print(f'\n[5/6] Patching AndroidManifest.xml...')
    patch_manifest(os.path.join(dec, 'AndroidManifest.xml'))

    # 5b. Native host patch (status server -> our server)
    print(f'\n[5b] Patching leftover official API hosts in libAPPmageandminions.so...')
    patch_lib_hosts(dec)

    # 6. Rebuild & sign
    print(f'\n[6/6] Rebuilding APK...')
    rebuilt = os.path.join(work, 'rebuilt.apk')
    run(f'apktool b -o "{rebuilt}" "{dec}"')

    print('  Signing...')
    if os.path.isfile(APKSIGNER):
        run(f'java -jar "{APKSIGNER}" sign '
            f'--ks "{KEYSTORE}" --ks-pass pass:android '
            f'--ks-key-alias androiddebugkey --key-pass pass:android '
            f'--out "{output_apk}" "{rebuilt}"')
    else:
        run(f'jarsigner -keystore "{KEYSTORE}" -storepass android '
            f'-keypass android -signedjar "{output_apk}" '
            f'"{rebuilt}" androiddebugkey')

    sz = os.path.getsize(output_apk) / 1024 / 1024
    print(f'\n{"="*60}')
    print(f'  DONE!  {output_apk}')
    print(f'  Size:  {sz:.1f} MB')
    print(f'{"="*60}')
    print(f'\nProducts:')
    for p in PRODUCTS:
        print(f'  {p["sku"]:30s} {p["price"]:>5s}  {p["title"]}')
    print(f'\nPrices: live from {CATALOG_URL} (admin /admin/prices); built-in fallback above')
    print(f'Flow: Buy -> WebView({PAYMENT_URL}?sku=X) -> Pay -> createOrder -> Vault')


if __name__ == '__main__':
    main()
