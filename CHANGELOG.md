# Changelog

## v0.1.3 (2026-12-31)

### 修复

- 修复安装完成后由安装器启动应用时通知注册失败（`0x800701C0`：无法遍历该路径，因为它包含不受信任的装入点 / `Unable to load resource dll. Microsoft.WindowsAppRuntime.Insights.Resource.dll`）
  - 随包附带 Windows App SDK 2.7.2 的 `Microsoft.WindowsAppRuntime.Insights.Resource.dll`，补齐自包含发布缺失的资源 DLL
  - 应用清单增加 `Microsoft.WindowsAppRuntime.Insights.Resource.dll` 文件重定向，把裸名加载限制在应用目录，避免加载器遍历 PATH / 当前目录时碰到不受信任的装入点

## v0.1.2 (2026-12-31)

### 新增

- 应用内检查更新
  - 设置窗口“运行状态”卡片与托盘右键菜单新增“检查更新”，显示当前版本、新版本号与发布说明
  - 安装版可一键下载安装程序（SHA-256 校验）、启动安装器并退出当前进程
  - 便携版引导打开发布页面获取新版压缩包
  - 启动时自动检查更新（可在“通知与启动”中关闭），发现新版本时弹出托盘气泡提醒并在设置页提示
  - 检查更新请求带 15 秒超时，对 404 / 频率受限 / 网络错误给出中文提示
- 新增 `OtpBridge.Updates` 类库：SemVer 版本比较、GitHub Releases 解析、安装包流式下载与 SHA-256 校验
- 新增 37 个更新模块测试（版本比较、Release 解析、检查/下载/校验异常路径）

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
