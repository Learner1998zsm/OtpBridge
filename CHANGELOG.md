# Changelog

## v0.1.1 (2026-12-31)

### 新增

- Inno Setup 安装器（`OtpBridge-Setup-0.1.1-win-x64.exe`）
  - 安装到 `Program Files\OtpBridge`，创建开始菜单快捷方式与可选桌面快捷方式
  - 默认添加仅限“专用网络”的 Windows 防火墙规则（按程序放行 `OtpBridge.App.exe`）
  - 安装完成后以普通权限启动应用
  - 卸载时删除防火墙规则，保留 `%LocalAppData%\OtpBridge` 配置与日志
- `scripts/build-installer.ps1`：一键发布 + 编译安装器 + 输出 SHA256
- 应用版本号与 exe 版本信息更新为 `0.1.1`
- 安装器界面提供简体中文与英文

## v0.1.0 (2026-12-31)

首个公开预览版本。

### 新增

- iPhone 快捷指令双通道接入：局域网 Kestrel 直连、自建 ntfy 中继（SSE + 断点续传）
- 验证码解析器：关键词距离评分、长度先验、金额/日期/电话/订单黑名单、歧义降级
- 统一处理管线：2 分钟内容去重、10 分钟过期判断
- Windows 原生通知：Windows App SDK `AppNotificationManager`，支持一键复制、双候选、复制全文
- 剪贴板自动清除（默认 60 秒，按条件清除）
- 现代化 WPF 托盘应用：自定义设置窗口、状态卡片、最近记录、暂停通知、测试通知、开机自启
- 自定义应用图标（exe / 任务栏 / 托盘 / 通知来源）
- DPAPI 加密配置、单实例、诊断日志
- 39 个 xUnit 测试

### 已知限制

- 暂无安装器，局域网防火墙规则需要手动添加
- 中继模式需要自行部署 ntfy
- 自动模式由快捷指令按 Wi-Fi SSID 实现，PC 睡眠时不会回退到中继
- 未做代码签名
