# ============================================================
# JS Bridge - 供 H5 页面调用的 Android 接口
# 文件路径: 注入到 APK 的 smali 目录
# smali/com/makingfun/mfp/referral/GameBridge.smali
#
# 功能: 提供 closeWebView 方法，让 H5 页面可以关闭 WebView
# JS 调用方式: window.GameBridge.closeWebView()
# ============================================================

.class public Lcom/makingfun/mfp/referral/GameBridge;
.super Ljava/lang/Object;
.source "GameBridge.java"

# 字段 - 持有 Activity 引用
.field private activity:Landroid/app/Activity;

# ============================================================
# 构造函数
# ============================================================
.method public constructor <init>(Landroid/app/Activity;)V
    .locals 0
    .param p1, "activity"

    invoke-direct {p0}, Ljava/lang/Object;-><init>()V
    iput-object p1, p0, Lcom/makingfun/mfp/referral/GameBridge;->activity:Landroid/app/Activity;
    return-void
.end method

# ============================================================
# closeWebView - 关闭 WebView Activity
# 注解 @JavascriptInterface 使其可被 JS 调用
# ============================================================
.method public closeWebView()V
    .locals 2
    .annotation runtime Landroid/webkit/JavascriptInterface;
    .end annotation

    # 获取 Activity 引用
    iget-object v0, p0, Lcom/makingfun/mfp/referral/GameBridge;->activity:Landroid/app/Activity;
    if-eqz v0, :cond_null

    # 在 UI 线程上执行 finish
    new-instance v1, Lcom/makingfun/mfp/referral/GameBridge$1;
    invoke-direct {v1, p0}, Lcom/makingfun/mfp/referral/GameBridge$1;-><init>(Lcom/makingfun/mfp/referral/GameBridge;)V
    invoke-virtual {v0, v1}, Landroid/app/Activity;->runOnUiThread(Ljava/lang/Runnable;)V

    :cond_null
    return-void
.end method

# ============================================================
# getPlayerToken - 获取当前玩家 token 供 H5 使用
# ============================================================
.method public getPlayerToken()Ljava/lang/String;
    .locals 3
    .annotation runtime Landroid/webkit/JavascriptInterface;
    .end annotation

    # 从 SharedPreferences 获取玩家 token
    iget-object v0, p0, Lcom/makingfun/mfp/referral/GameBridge;->activity:Landroid/app/Activity;
    if-eqz v0, :cond_empty

    const-string v1, "game_prefs"
    const/4 v2, 0x0    # MODE_PRIVATE
    invoke-virtual {v0, v1, v2}, Landroid/app/Activity;->getSharedPreferences(Ljava/lang/String;I)Landroid/content/SharedPreferences;
    move-result-object v0

    const-string v1, "player_token"
    const-string v2, ""
    invoke-interface {v0, v1, v2}, Landroid/content/SharedPreferences;->getString(Ljava/lang/String;Ljava/lang/String;)Ljava/lang/String;
    move-result-object v0

    return-object v0

    :cond_empty
    const-string v0, ""
    return-object v0
.end method

# ============================================================
# getAnchorId - 获取当前包的主播 ID
# ============================================================
.method public getAnchorId()Ljava/lang/String;
    .locals 3
    .annotation runtime Landroid/webkit/JavascriptInterface;
    .end annotation

    iget-object v0, p0, Lcom/makingfun/mfp/referral/GameBridge;->activity:Landroid/app/Activity;
    if-eqz v0, :cond_empty

    const-string v1, "game_prefs"
    const/4 v2, 0x0
    invoke-virtual {v0, v1, v2}, Landroid/app/Activity;->getSharedPreferences(Ljava/lang/String;I)Landroid/content/SharedPreferences;
    move-result-object v0

    const-string v1, "anchor_id"
    const-string v2, "0"
    invoke-interface {v0, v1, v2}, Landroid/content/SharedPreferences;->getString(Ljava/lang/String;Ljava/lang/String;)Ljava/lang/String;
    move-result-object v0

    return-object v0

    :cond_empty
    const-string v0, "0"
    return-object v0
.end method

# ============================================================
# access$000 - 合成访问器，供内部类访问 activity 字段
# ============================================================
.method static synthetic access$000(Lcom/makingfun/mfp/referral/GameBridge;)Landroid/app/Activity;
    .locals 0
    .param p0, "x0"

    iget-object p0, p0, Lcom/makingfun/mfp/referral/GameBridge;->activity:Landroid/app/Activity;
    return-object p0
.end method
