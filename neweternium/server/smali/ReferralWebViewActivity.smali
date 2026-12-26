# ============================================================
# 推广中心 WebView Activity
# 文件路径: 注入到 APK 的 smali 目录
# smali/com/makingfun/mfp/referral/ReferralWebViewActivity.smali
#
# 功能: 在游戏内打开推广中心 H5 页面的 WebView Activity
# ============================================================

.class public Lcom/makingfun/mfp/referral/ReferralWebViewActivity;
.super Landroid/app/Activity;
.source "ReferralWebViewActivity.java"

# 字段
.field private webView:Landroid/webkit/WebView;

# ============================================================
# 构造函数
# ============================================================
.method public constructor <init>()V
    .locals 0
    invoke-direct {p0}, Landroid/app/Activity;-><init>()V
    return-void
.end method

# ============================================================
# onCreate
# ============================================================
.method protected onCreate(Landroid/os/Bundle;)V
    .locals 6
    .param p1, "savedInstanceState"

    # 调用父类 onCreate
    invoke-super {p0, p1}, Landroid/app/Activity;->onCreate(Landroid/os/Bundle;)V

    # 创建 LinearLayout 作为根布局
    new-instance v0, Landroid/widget/LinearLayout;
    invoke-direct {v0, p0}, Landroid/widget/LinearLayout;-><init>(Landroid/content/Context;)V
    const/4 v1, 0x1
    invoke-virtual {v0, v1}, Landroid/widget/LinearLayout;->setOrientation(I)V

    # 设置背景色为深色 (#0a0e1a)
    const v1, -0xf5f1e6    # 0xFF0A0E1A
    invoke-virtual {v0, v1}, Landroid/widget/LinearLayout;->setBackgroundColor(I)V

    # 创建 WebView
    new-instance v1, Landroid/webkit/WebView;
    invoke-direct {v1, p0}, Landroid/webkit/WebView;-><init>(Landroid/content/Context;)V
    iput-object v1, p0, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;->webView:Landroid/webkit/WebView;

    # 设置 WebView 布局参数（宽度 MATCH_PARENT，高度 MATCH_PARENT）
    new-instance v2, Landroid/widget/LinearLayout$LayoutParams;
    const/4 v3, -0x1    # MATCH_PARENT
    const/4 v4, -0x1    # MATCH_PARENT
    invoke-direct {v2, v3, v4}, Landroid/widget/LinearLayout$LayoutParams;-><init>(II)V

    # 配置 WebSettings
    invoke-virtual {v1}, Landroid/webkit/WebView;->getSettings()Landroid/webkit/WebSettings;
    move-result-object v3

    # 启用 JavaScript
    const/4 v4, 0x1
    invoke-virtual {v3, v4}, Landroid/webkit/WebSettings;->setJavaScriptEnabled(Z)V

    # 启用 DOM Storage
    invoke-virtual {v3, v4}, Landroid/webkit/WebSettings;->setDomStorageEnabled(Z)V

    # 设置编码
    const-string v4, "UTF-8"
    invoke-virtual {v3, v4}, Landroid/webkit/WebSettings;->setDefaultTextEncodingName(Ljava/lang/String;)V

    # 适配视口
    const/4 v4, 0x1
    invoke-virtual {v3, v4}, Landroid/webkit/WebSettings;->setUseWideViewPort(Z)V
    invoke-virtual {v3, v4}, Landroid/webkit/WebSettings;->setLoadWithOverviewMode(Z)V

    # 添加 JavaScript Interface (GameBridge)
    new-instance v3, Lcom/makingfun/mfp/referral/GameBridge;
    invoke-direct {v3, p0}, Lcom/makingfun/mfp/referral/GameBridge;-><init>(Landroid/app/Activity;)V
    const-string v4, "GameBridge"
    invoke-virtual {v1, v3, v4}, Landroid/webkit/WebView;->addJavascriptInterface(Ljava/lang/Object;Ljava/lang/String;)V

    # 设置 WebViewClient（让链接在 WebView 内打开）
    new-instance v3, Landroid/webkit/WebViewClient;
    invoke-direct {v3}, Landroid/webkit/WebViewClient;-><init>()V
    invoke-virtual {v1, v3}, Landroid/webkit/WebView;->setWebViewClient(Landroid/webkit/WebViewClient;)V

    # 将 WebView 添加到布局
    invoke-virtual {v0, v1, v2}, Landroid/widget/LinearLayout;->addView(Landroid/view/View;Landroid/view/ViewGroup$LayoutParams;)V

    # 设置内容视图
    invoke-virtual {p0, v0}, Landroid/app/Activity;->setContentView(Landroid/view/View;)V

    # 获取 Intent 中的 URL
    invoke-virtual {p0}, Landroid/app/Activity;->getIntent()Landroid/content/Intent;
    move-result-object v3
    const-string v4, "url"
    invoke-virtual {v3, v4}, Landroid/content/Intent;->getStringExtra(Ljava/lang/String;)Ljava/lang/String;
    move-result-object v3

    # 如果 URL 为空，使用默认 URL
    if-nez v3, :cond_url_ok
    const-string v3, "https://gamemm.scddcx.com/h5/referral-center"
    :cond_url_ok

    # 加载 URL
    iget-object v1, p0, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;->webView:Landroid/webkit/WebView;
    invoke-virtual {v1, v3}, Landroid/webkit/WebView;->loadUrl(Ljava/lang/String;)V

    return-void
.end method

# ============================================================
# onBackPressed - 返回键处理
# ============================================================
.method public onBackPressed()V
    .locals 1

    iget-object v0, p0, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;->webView:Landroid/webkit/WebView;

    # 检查 WebView 是否可以后退
    invoke-virtual {v0}, Landroid/webkit/WebView;->canGoBack()Z
    move-result v0

    if-eqz v0, :cond_finish

    # 可以后退则后退
    iget-object v0, p0, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;->webView:Landroid/webkit/WebView;
    invoke-virtual {v0}, Landroid/webkit/WebView;->goBack()V
    return-void

    # 不能后退则关闭 Activity
    :cond_finish
    invoke-virtual {p0}, Landroid/app/Activity;->finish()V
    return-void
.end method

# ============================================================
# onDestroy - 清理 WebView
# ============================================================
.method protected onDestroy()V
    .locals 1

    iget-object v0, p0, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;->webView:Landroid/webkit/WebView;
    if-eqz v0, :cond_skip

    invoke-virtual {v0}, Landroid/webkit/WebView;->stopLoading()V
    invoke-virtual {v0}, Landroid/webkit/WebView;->destroy()V

    :cond_skip
    invoke-super {p0}, Landroid/app/Activity;->onDestroy()V
    return-void
.end method
