# OtpBridge

把 iPhone 短信验证码同步到 Windows 11 的托盘工具：iPhone 快捷指令自动化把短信正文通过「自建中继」或「局域网直连」发送到 Windows，Windows 端解析验证码并弹出带一键复制按钮的原生 Toast。

## 当前状态

- 已创建 `OtpBridge.sln` 与四个项目、一个 xUnit 测试项目
- `OtpParser`：候选生成、关键词距离评分、金额/日期/电话/订单黑名单、高置信与歧义降级
- `OtpPipeline`：2 分钟内容去重、10 分钟过期判断（兼容手机时钟偏快）、`Channel` 单消费者 Runner
- `LanIngress`：内嵌 Kestrel，`POST /api/sms`、Bearer Token 常量时间校验、8KB 请求体限制、按 IP 限流、`GET /api/health`
- `RelayIngress`：ntfy SSE 订阅、`since` 断点续传、指数退避重连、JSON/纯文本兜底
- `dotnet test OtpBridge.sln` 通过：39 个测试（解析器 22 + 管线 10 + 局域网入口 3 + 中继入口 4）
- 下一步：Notifications 原生 Toast 与剪贴板、App 托盘与设置界面

## 构建

```powershell
dotnet build OtpBridge.sln
dotnet test OtpBridge.sln
```

## 目标技术栈

- Windows 端：C# / .NET 10 LTS + WPF 托盘应用
- 通知：Windows App SDK `AppNotificationManager`（当前引用 2.7.2）
- 局域网入口：内嵌 ASP.NET Core Kestrel（HTTP + Token，仅专用网络）
- 中继入口：ntfy SSE（`HttpClient` + 内置 `SseParser`）
- 验证码解析：`[GeneratedRegex]` + 上下文评分 + 黑名单 + 歧义降级
- 测试：xUnit
- 安装：Inno Setup 或 WiX

## 目录规划

```text
OtpBridge.sln
src/
  OtpBridge.App/             WPF 托盘、设置、历史、开机自启
  OtpBridge.Core/            InboundEnvelope、去重、解析评分
  OtpBridge.Ingress/         LanIngress（Kestrel）+ RelayIngress（SSE）
  OtpBridge.Notifications/   AppNotificationManager、按钮回调、剪贴板
tests/
  OtpBridge.Tests/           解析器模板回归、去重、过期判断
```

## 三种运行模式

- 中继模式：任意网络可用，PC 离线时由 ntfy 缓存，上线后补通知
- 局域网模式：同一 Wi-Fi 直连 Windows，延迟最低，PC 必须在线
- 自动模式：按家庭 Wi-Fi SSID 选择局域网，外出走中继
