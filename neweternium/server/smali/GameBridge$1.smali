# ============================================================
# GameBridge 内部类 - 用于 runOnUiThread 的 Runnable
# 文件路径: 注入到 APK 的 smali 目录
# smali/com/makingfun/mfp/referral/GameBridge$1.smali
# ============================================================

.class Lcom/makingfun/mfp/referral/GameBridge$1;
.super Ljava/lang/Object;
.source "GameBridge.java"

# interfaces
.implements Ljava/lang/Runnable;

# annotations
.annotation system Ldalvik/annotation/EnclosingMethod;
    value = Lcom/makingfun/mfp/referral/GameBridge;->closeWebView()V
.end annotation

.annotation system Ldalvik/annotation/InnerClass;
    accessFlags = 0x0
    name = null
.end annotation

# instance fields
.field final synthetic this$0:Lcom/makingfun/mfp/referral/GameBridge;

# direct methods
.method constructor <init>(Lcom/makingfun/mfp/referral/GameBridge;)V
    .locals 0
    .param p1, "this$0"

    iput-object p1, p0, Lcom/makingfun/mfp/referral/GameBridge$1;->this$0:Lcom/makingfun/mfp/referral/GameBridge;
    invoke-direct {p0}, Ljava/lang/Object;-><init>()V
    return-void
.end method

# virtual methods
.method public run()V
    .locals 1

    # 获取外部类的 activity 字段并 finish
    iget-object v0, p0, Lcom/makingfun/mfp/referral/GameBridge$1;->this$0:Lcom/makingfun/mfp/referral/GameBridge;

    # 通过反射或直接访问 activity 字段
    # 这里简化处理：GameBridge 的 activity 字段需要改为 package-private
    # 或者通过方法访问
    invoke-static {v0}, Lcom/makingfun/mfp/referral/GameBridge;->access$000(Lcom/makingfun/mfp/referral/GameBridge;)Landroid/app/Activity;
    move-result-object v0

    if-eqz v0, :cond_null
    invoke-virtual {v0}, Landroid/app/Activity;->finish()V

    :cond_null
    return-void
.end method
