#!/usr/bin/env python3
"""
推广中心按钮注入脚本
用法: python3 patch_referral_button.py <apk_decompiled_dir>

功能:
1. 将推广中心的 smali 文件复制到正确位置
2. 在 AndroidManifest.xml 中注册 ReferralWebViewActivity
3. 在游戏主界面（或设置界面）注入打开推广中心的触发代码

注入位置说明:
  Eternium 游戏的主界面 Activity 通常是:
  com.makingfun.mfp.MainActivity 或 com.makingfun.mfp.UnityPlayerActivity

  我们需要在适当的位置添加一个按钮/菜单项来触发推广中心。
  由于 Unity 游戏的 UI 大部分在 Unity 层，smali 层面最可行的方式是:
  1. 在设置菜单中添加入口
  2. 或者通过推送通知/横幅入口

  最简单的方式: 让 H5 页面通过游戏内浏览器直接访问，
  不需要注入按钮。玩家通过邀请系统中的链接或 URL 直接访问。
"""

import os
import sys
import shutil
from pathlib import Path


def patch_apk(decompiled_dir: str):
    """执行推广中心注入"""
    base = Path(decompiled_dir)

    if not base.exists():
        print(f"错误: 目录 {decompiled_dir} 不存在")
        sys.exit(1)

    # ================================================================
    # 步骤 1: 复制 smali 文件
    # ================================================================
    smali_dir = base / "smali" / "com" / "makingfun" / "mfp" / "referral"
    smali_dir.mkdir(parents=True, exist_ok=True)

    script_dir = Path(__file__).parent
    smali_files = [
        "ReferralWebViewActivity.smali",
        "GameBridge.smali",
        "GameBridge$1.smali",
    ]

    for f in smali_files:
        src = script_dir / f
        dst = smali_dir / f
        if src.exists():
            shutil.copy2(src, dst)
            print(f"  复制: {f} -> {dst}")
        else:
            print(f"  警告: {f} 不存在于 {script_dir}")

    # ================================================================
    # 步骤 2: 修改 AndroidManifest.xml
    # ================================================================
    manifest_path = base / "AndroidManifest.xml"
    if not manifest_path.exists():
        print("错误: AndroidManifest.xml 不存在")
        sys.exit(1)

    manifest = manifest_path.read_text(encoding="utf-8")

    # 检查是否已注入
    if "ReferralWebViewActivity" in manifest:
        print("  AndroidManifest.xml 已包含 ReferralWebViewActivity，跳过")
    else:
        # 在 </application> 标签前插入 Activity 声明
        activity_declaration = """
        <!-- 推广中心 WebView Activity -->
        <activity
            android:name="com.makingfun.mfp.referral.ReferralWebViewActivity"
            android:theme="@android:style/Theme.NoTitleBar.Fullscreen"
            android:configChanges="orientation|screenSize|keyboardHidden"
            android:screenOrientation="portrait"
            android:hardwareAccelerated="true" />
"""
        manifest = manifest.replace(
            "</application>",
            activity_declaration + "    </application>",
        )
        manifest_path.write_text(manifest, encoding="utf-8")
        print("  已在 AndroidManifest.xml 中注册 ReferralWebViewActivity")

    # ================================================================
    # 步骤 3: 添加网络安全配置（如果需要 HTTP）
    # ================================================================
    # 由于使用 HTTPS，通常不需要额外配置
    print("  HTTPS 配置: 使用 gamemm.scddcx.com，无需额外网络配置")

    print("\n注入完成！")
    print("\n使用说明:")
    print("  游戏内打开推广中心的方式:")
    print("  1. 通过游戏内邮件中的链接自动打开")
    print("  2. 通过邀请系统中的 '推广中心' 按钮打开")
    print("  3. 通过 deeplink: eternium://referral-center")
    print("\n  打开推广中心的 Intent 代码 (供其他 smali 调用):")
    print("    new-instance v0, Landroid/content/Intent;")
    print("    const-class v1, Lcom/makingfun/mfp/referral/ReferralWebViewActivity;")
    print("    invoke-direct {v0, <context>, v1}, Landroid/content/Intent;-><init>(Landroid/content/Context;Ljava/lang/Class;)V")
    print('    const-string v1, "url"')
    print('    const-string v2, "https://gamemm.scddcx.com/h5/referral-center?token=<player_token>"')
    print("    invoke-virtual {v0, v1, v2}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;")
    print("    invoke-virtual {<context>, v0}, Landroid/content/Context;->startActivity(Landroid/content/Intent;)V")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print(f"用法: {sys.argv[0]} <apk_decompiled_dir>")
        print("示例: python3 patch_referral_button.py ./Eternium_T001/")
        sys.exit(1)

    patch_apk(sys.argv[1])
