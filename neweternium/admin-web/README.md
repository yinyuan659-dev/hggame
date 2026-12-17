# Eternium Admin(Vue3 + Vite + Element Plus)

后台前端。打包产物输出到 `../server/admin_dist/`,由游戏服务器在 `https://<域名>/admin` 提供;
接口在 `/admin/api/*`(见 `server/admin.py`),登录态为 httponly cookie。

## 开发
```bash
npm install
npm run dev            # http://localhost:5173/admin/ ,接口代理到线上私服
# ADMIN_API=https://其他地址 npm run dev   可改代理目标
```

## 打包部署
```bash
npm run build          # 输出到 ../server/admin_dist/
```
把 `server/admin.py` 和整个 `server/admin_dist/` 目录上传到服务器 `/root/eternium_server/`,
然后 `rm -rf __pycache__ && docker restart eternium`。

服务器目录需有 `admin_password.txt`(至少 8 位),否则后台不启用。
