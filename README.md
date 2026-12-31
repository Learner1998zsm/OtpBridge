# OtpBridge

把 iPhone 短信验证码同步到 Windows 11 的轻量托盘工具。

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Windows](https://img.shields.io/badge/Windows%2011-x64-0078D4?logo=windows11&logoColor=white)
![License](https://img.shields.io/badge/license-MIT-22C55E)
[![Release](https://img.shields.io/github/v/release/Learner1998zsm/OtpBridge)](https://github.com/Learner1998zsm/OtpBridge/releases)

iPhone 收到短信后，快捷指令自动化会把正文通过 **局域网直连** 或 **自建 ntfy 中继** 发送到 Windows；Windows 端完成去重、验证码解析，然后弹出带“一键复制”按钮的原生 Toast 通知。

不需要越狱，不需要安装描述文件，也不依赖第三方短信云服务。

## 特性

- **双通道**：局域网 Kestrel 直连 + 自建 ntfy SSE 中继，Windows 端可同时启用
- **剪贴板接入**：iPhone 快捷指令可把剪贴板内容推到 Windows，裸 4–8 位验证码直接识别；不监听 Windows 本机剪贴板
- **原生通知**：Windows App SDK `AppNotificationManager`，通知里直接点“复制 482913”
- **验证码识别**：关键词距离评分 + 长度先验 + 金额/日期/电话/订单黑名单，拿不准时给两个候选按钮而不是猜一个
- **去重与过期**：2 分钟内相同内容只弹一次；超过 10 分钟的验证码只进记录、不弹窗
- **现代化托盘应用**：WPF 自定义圆角窗口、开关、状态卡片、最近记录、自定义闪电图标
- **应用内检查更新**：手动检查或启动时自动检查 GitHub Releases；安装版一键下载并校验安装包后启动安装程序，便携版引导打开发布页面
- **隐私优先**：配置与 Token 使用 DPAPI 加密，日志不记录短信正文，剪贴板默认 60 秒后按条件清除

## 工作流程

```mermaid
flowchart LR
    A["iPhone 信息"] --> B["快捷指令自动化"]
    A2["iPhone 剪贴板"] --> B2["剪贴板快捷指令"]
    B -->|"同一 Wi-Fi"| C["局域网入口 · Kestrel /api/sms"]
    B -->|"外出"| D["自建 ntfy 中继 · SSE + 缓存"]
    B2 -->|"同一 Wi-Fi"| C2["局域网入口 · Kestrel /api/clipboard"]
    B2 -->|"外出"| D
    C --> E["统一 Channel"]
    C2 --> E
    D --> E
    E --> F["去重 + 过期判断"]
    F --> G["验证码解析与评分"]
    G --> H["Windows 原生 Toast"]
    H --> I["一键复制到剪贴板"]
```

## 三种传输模式

| 模式 | 路径 | PC 离线/睡眠 | 适用场景 |
|---|---|---|---|
| 局域网直连 | iPhone → `http://<PC-IP>:8765/api/sms` | 请求失败，不补发 | 主要在家/办公室，PC 常开 |
| 自建中继 | iPhone → ntfy → Windows SSE | ntfy 缓存 24 小时，上线后补通知 | 经常外出、PC 可能睡眠 |
| 自动（快捷指令侧） | 按 Wi-Fi SSID 选择前两者 | 在家 PC 睡眠时不会自动回退到中继 | 在家直连、外出中继 |

> 自动模式由 iPhone 快捷指令里的“获取网络详情 + 如果”实现；Windows 端本身不感知模式，只需要能接收对应入口的消息。

## 快速开始

### 使用安装器（推荐）

1. 从 [Releases](https://github.com/Learner1998zsm/OtpBridge/releases) 下载 `OtpBridge-Setup-0.2.0-win-x64.exe`。
2. 双击运行，按向导完成安装（默认安装到 `C:\Program Files\OtpBridge`）。
3. 安装器默认会：
   - 创建开始菜单快捷方式（可选创建桌面快捷方式）
   - 添加仅限“专用网络”的 Windows 防火墙规则，允许 `OtpBridge.App.exe` 接受局域网连接
   - 安装完成后以普通权限启动应用（避免提权导致 Windows 通知不可用）
4. 首次启动会打开设置窗口；之后应用常驻系统托盘，双击托盘图标可重新打开。
5. 卸载：Windows 设置 → 应用 → 已安装的应用 → OtpBridge → 卸载。卸载器会同步删除防火墙规则，配置与日志保留在 `%LocalAppData%\OtpBridge`。

> 安装器与便携版均未做代码签名，首次运行可能被 SmartScreen 提示；选择“更多信息 → 仍要运行”即可。请只从本仓库 Releases 下载。

### 使用便携版

1. 从 [Releases](https://github.com/Learner1998zsm/OtpBridge/releases) 下载 `OtpBridge-v0.2.0-win-x64.zip` 并解压。
2. 运行 `OtpBridge.App.exe`。这是自包含版本，已内置 .NET 10 运行时与 Windows App SDK 运行时，无需额外安装。
3. 便携版不会自动添加防火墙规则；使用局域网直连时，需要用**管理员 PowerShell** 执行：

```powershell
New-NetFirewallRule -DisplayName "OtpBridge LAN" -Direction Inbound -Action Allow -Program "<解压目录>\OtpBridge.App.exe" -Profile Private
```

并确认 Windows 当前 Wi-Fi/以太网为“专用网络”。

### 从源码运行

要求：Windows 11 x64、.NET 10 SDK。

```powershell
git clone https://github.com/Learner1998zsm/OtpBridge.git
cd OtpBridge
dotnet build OtpBridge.sln
dotnet test OtpBridge.sln
dotnet run --project src/OtpBridge.App
```

诊断参数：

```powershell
# 直接打开设置窗口
dotnet run --project src/OtpBridge.App -- --show-settings

# 启动 2 秒后自动发一条测试通知
dotnet run --project src/OtpBridge.App -- --test-notification

# 直接打开检查更新窗口
dotnet run --project src/OtpBridge.App -- --show-update
```

日志位置：`%LocalAppData%\OtpBridge\app.log`  
配置位置：`%LocalAppData%\OtpBridge\config.json`

### 构建安装器

需要 [Inno Setup 6](https://jrsoftware.org/isinfo.php)（`winget install --id JRSoftware.InnoSetup --exact --scope user`）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 0.2.0
```

脚本会先执行自包含 `dotnet publish`，再用 `installer\OtpBridge.iss` 编译，产物位于：

```text
artifacts\OtpBridge-Setup-0.2.0-win-x64.exe
```

## Windows 端配置

右键托盘图标 → **设置...**：

- **局域网直连**
  - 监听端口默认 `8765`
  - 设置窗口会显示本机可用地址（自动过滤 VMware / Hyper-V / Tailscale 等虚拟网卡，优先 Wi-Fi）
  - 多网卡时，选择与 iPhone 处于同一网段的地址
  - 复制“快捷指令地址”和 LAN Token
- **自建中继（ntfy）**
  - 中继地址：例如 `https://ntfy.example.com`
  - 主题：例如 `otp-7f3a9c`
  - 订阅 Token：只读权限，给 Windows 端用
  - 首次补拉范围：默认 `12h`，重连时自动改用最后一条消息 ID
- **通知与启动**
  - 复制后自动清除剪贴板（默认 60 秒，只清除仍然是该验证码的内容）
  - 随 Windows 启动
  - 启动时自动检查更新（只查询 GitHub Releases，不上传本地信息）
- **检查更新**
  - 设置窗口“运行状态”卡片或托盘右键菜单 → **检查更新**
  - 发现新版本时显示版本号与发布说明；安装版可一键下载安装包（SHA-256 校验）并启动安装程序，便携版打开发布页面下载新版压缩包
  - 安装版更新需要管理员权限（会弹出 UAC）；取消后安装包仍保留在 `%LocalAppData%\OtpBridge\updates`
- 点击 **发送测试通知**，再点通知上的“复制 482913”验证通知与剪贴板
- **剪贴板接入**：复用局域网 / 中继入口，无需额外配置；只有 iPhone 快捷指令配置了剪贴板发送时才会收到剪贴板内容

## iPhone 快捷指令配置

以 iOS 26 为例（iOS 27 的入口和开关名称略有不同）：

1. 打开快捷指令 → 自动化 → `+` → 选择“信息”
2. 触发条件选择 **信息包含**，填入 `验证码`（短号不在通讯录里，所以不要用“发件人”条件）
3. 选择 **立即运行**，如有“运行时通知”则关闭
4. 新建快捷指令，添加 **获取 URL 内容**
5. 按下面配置请求：

| 字段 | 局域网模式 | 中继模式 |
|---|---|---|
| URL | `http://<PC-IP>:8765/api/sms` | `https://<ntfy 域名>/<主题>` |
| 方法 | `POST` | `POST` |
| 请求体 | `JSON` | `JSON` |
| Header | `Authorization: Bearer <LAN Token>` | `Authorization: Bearer <发布 Token>` |
| Header | `Content-Type: application/json`（可选） | 同左 |
| 字段 `text` | 快捷指令输入 → **内容** | 同左 |
| 字段 `sender` | 快捷指令输入 → **发件人**（可选） | 同左 |

最终发送的 JSON 类似：

```json
{
  "text": "【支付宝】验证码 482913，5分钟内有效",
  "sender": "1069xxxx"
}
```

注意：

- 字段名必须是 `text`，不是 `message`
- `text` 的值要选“快捷指令输入”的 **内容** 属性，而不是整个快捷指令输入对象
- `ts` 字段可以省略，Windows 端会使用接收时间
- 可选字段 `type` 用于区分内容类型：`sms`（默认）或 `clipboard`；剪贴板模式见下一节
- 第一次局域网请求时，iPhone 会询问“本地网络”权限，选择允许；如果没有弹窗，到 **设置 → 隐私与安全性 → 本地网络** 打开“快捷指令”
- 需要支持“校验码 / 动态码 / code”等关键词时，再建多条自动化指向同一个快捷指令即可；Windows 端会按内容去重，不会重复弹窗
- iOS 27 中自动化内建在快捷指令里：在触发条件箭头里关闭“运行前确认”，并在 `ⓘ → 隐私` 中打开“锁定时允许运行”
- iPhone 重启后需要先解锁一次，自动化才会恢复

### 剪贴板模式（可选）

用于把 iPhone 上刚复制的验证码（例如 App 内展示、邮件或未走短信自动化的验证码）同步到 Windows。iOS 没有剪贴板变化触发器，只能在快捷指令执行时读取一次：

1. 新建快捷指令，添加 **获取剪贴板**
2. 添加 **获取 URL 内容**，按下面配置：

| 字段 | 局域网模式 | 中继模式 |
|---|---|---|
| URL | `http://<PC-IP>:8765/api/clipboard` | `https://<ntfy 域名>/<主题>` |
| 方法 | `POST` | `POST` |
| 请求体 | `JSON` | `JSON` |
| Header | `Authorization: Bearer <LAN Token>` | `Authorization: Bearer <发布 Token>` |
| 字段 `type` | 可省略（默认 `clipboard`） | 必须填 `clipboard` |
| 字段 `text` | 快捷指令输入 → **剪贴板** | 同左 |
| 字段 `ts` | 可省略 | 可省略 |

局域网请求体示例：

```json
{
  "type": "clipboard",
  "text": "482913"
}
```

注意：

- 推荐手动触发（主屏幕/锁屏小组件、操作按钮、轻点背面）；“打开 App 时”自动化会在剪贴板没变时重复发送，Windows 端 30 分钟内相同剪贴板内容只弹一次
- 首次读取剪贴板时 iOS 会询问“允许粘贴”，选择允许；也可在 **设置 → App → 快捷指令 → 从其他 App 粘贴** 中打开
- 整段是 4–8 位数字（或 `482 913` / `482-913` 分组）时直接识别为验证码；带“验证码”等关键词的整段文本复用短信解析规则；`2026`、`20261231` 这类年份/日期不会被当作验证码
- 未识别到验证码时通知标题为“剪贴板内容”，不展示原文摘录，只显示字数；点击“复制全文”才会写入 Windows 剪贴板，并沿用 60 秒自动清除
- 剪贴板内容默认按 10 分钟过期（以 `ts` 或接收时间为准）；与最近 2 分钟内已通知的短信验证码相同时不会重复弹窗
- Windows 端不读取本机剪贴板，仅接收 iPhone 推送的内容

### 自动模式（可选）

在快捷指令里加入“获取网络详情 → 网络名称”，用“如果”判断是否属于家庭 SSID 列表（2.4G / 5G 都加上）：

- 命中：请求局域网地址
- 否则：请求中继地址

快捷指令没有 try/catch，在家但 PC 睡眠时局域网请求会失败，**不会自动改走中继**。如果 PC 经常睡眠，建议始终使用中继模式。

## 自建 ntfy 中继（示例）

中继模式需要一个可访问的 ntfy 服务。以下仅为部署思路，请按自己的域名、证书与路径调整：

```yaml
# server.yml 关键项
base-url: https://ntfy.example.com
listen-http: ":8080"
behind-proxy: true
cache-file: /var/lib/ntfy/cache.db
cache-duration: 24h
auth-file: /var/lib/ntfy/user.db
auth-default-access: deny-all
```

1. 用 Docker 运行 ntfy，前置 Caddy/Nginx 提供 HTTPS
2. 创建两个用户/Token：iPhone 只给某主题的**写权限**，Windows 只给**读权限**
3. 主题使用随机名称，例如 `otp-7f3a9c`
4. Windows 设置里填中继地址、主题、**订阅 Token**
5. iPhone 快捷指令里用 `https://<域名>/<主题>` 和 **发布 Token**

> 不要把验证码发到公共 ntfy.sh 主题；请使用自建服务并开启访问控制。

## 验证码识别与通知策略

| 解析结果 | 通知标题 | 按钮 |
|---|---|---|
| 高置信 | `验证码 482913 · 支付宝` | 复制 482913 / 忽略 |
| 歧义（两个候选） | `找到 2 个候选验证码` | 复制候选 1 / 复制候选 2 / 忽略 |
| 无验证码 | `新短信 · 来源` | 复制全文 / 忽略 |
| 过期（>10 分钟） | 不弹窗，仅记录 | — |

剪贴板来源使用同一套通知策略，标题带“来自剪贴板”；无验证码时标题为“剪贴板内容”且不展示原文摘录。

解析流程：归一化 → 生成 4–8 位数字候选（支持 `482 913` 分组）→ 关键词距离评分 → 黑名单扣分（订单、尾号、金额、日期、电话、URL/邮箱）→ 高置信/歧义/无结果三档输出。

## 安全与隐私

- Token 使用 DPAPI（当前用户）加密后保存在 `%LocalAppData%\OtpBridge\config.json`
- 日志不记录短信正文、剪贴板正文与验证码；剪贴板通知不展示原文摘录
- 剪贴板默认 60 秒后清除，且只清除仍然是该验证码的内容
- 局域网模式默认是 HTTP + Bearer Token，仅应在可信家庭 Wi-Fi 使用；需要加密时可配合 Tailscale Serve 提供 HTTPS
- 任何同步方案都无法防范“Windows 本身被入侵”：PC 被控制时，通知里的验证码同样会暴露

## 项目结构

```text
OtpBridge.sln
src/
  OtpBridge.App/             WPF 托盘、现代化设置窗口、更新窗口、DPAPI 配置、自启
  OtpBridge.Core/            InboundEnvelope、去重、过期判断、验证码解析（含剪贴板裸码）
  OtpBridge.Ingress/         LanIngress（Kestrel）+ RelayIngress（ntfy SSE）
  OtpBridge.Notifications/   AppNotificationManager、按钮回调、剪贴板
  OtpBridge.Updates/         GitHub Releases 检查、SemVer 比较、安装包下载与校验
tests/
  OtpBridge.Tests/           xUnit：解析器、管线、局域网入口、中继入口、更新检查
```

技术栈：C# / .NET 10 LTS、WPF、Windows App SDK 2.7.2、ASP.NET Core Kestrel、ntfy SSE、xUnit。

## 测试

```powershell
dotnet test OtpBridge.sln
```

当前共 101 个测试：解析器 36、管线 16、局域网入口 6、中继入口 6、更新检查 37。

## 已知限制与 Roadmap

- 开机自启需要在应用设置里手动打开（安装器不强制写入启动项）
- 中继模式需要自建 ntfy；尚未提供一键部署脚本
- 自动模式依赖快捷指令的 SSID 分支，PC 睡眠时不会回退
- 局域网模式默认 HTTP + Token；HTTPS 需借助 Tailscale Serve 等方案
- 仅支持数字验证码（4–8 位）；纯字母数字验证码暂未覆盖
- 剪贴板模式依赖 iPhone 快捷指令触发（iOS 不支持剪贴板变化监听）；无法判断复制的是否为旧验证码，过期时间以复制/接收时刻为准
- 安装器与便携版未做代码签名，SmartScreen 可能提示
- 检查更新依赖 GitHub Releases API（未登录请求有频率限制）；安装版一键更新会触发 UAC，便携版需手动下载压缩包覆盖
- 计划：更多短信模板、深色模式、安装器支持自定义端口/开机自启选项

## License

[MIT](LICENSE)
