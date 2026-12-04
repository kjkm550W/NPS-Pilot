<<<<<<< HEAD
# NPS-Pilot
NPS内网穿透客户端程序
=======
# NPS Pilot

NPS Pilot 是面向 [djylb/nps](https://github.com/djylb/nps) 的 Windows 桌面客户端与隧道管理工具。它把官方 `npc.exe` 的启动、nps 登录验证、在线状态、到期时间、隧道管理和 P2P 连接整合到一个界面中，不需要手工编辑 `npc.conf` 或拼接命令行参数。

> 当前版本：**v1.4.6**  
> 技术栈：.NET 8 / WPF  
> 平台：Windows 10 / 11 x64  
> 测试服务端：nps v0.35.6  
> 发布者：宇梦科技

## 功能概览

### 主页工作台

- 显示客户端在线状态、服务端地址、客户端名称和版本。
- 显示实时上传/下载速度、累计流量、服务端 RTT 和到期时间。
- 汇总隧道、在线隧道和 P2P 通道数量。
- 未连接、无隧道、服务异常时有明确的状态提示。
- 剩余时间不足时显示到期提醒，并支持 Windows 托盘通知。

### 启动与连接

- 服务端管理地址、用户名、密码 / VKey、客户端 VKey 配置。
- 支持 `auto`、`tls`、`wss`、`http`、`https`、`tcp`、`ws`、`quic` 连接方式。
- 分步测试管理接口、登录、客户端 VKey 和桥接端口。
- 测试通过后显示服务端桥接地址、客户端 IP、版本和延迟。
- 使用官方协议启动 `npc.exe`，作为 Windows 服务运行，GUI 退出后隧道仍然保持连接。
- 启动页显示 NPC 核心日志和访客连接记录。
- 支持停止客户端、复制日志、清空日志。

### 隧道管理

支持读取和管理 nps 服务端上的：

- 域名转发
- TCP 隧道
- UDP 隧道
- 混合代理（HTTP + SOCKS5）
- 点对点访问（P2P）

可以查看、创建、编辑、启停和删除隧道，支持按类型筛选和搜索。编辑时会读取服务端完整详情，并保留界面没有直接展示的高级字段。

### P2P 连接

- 读取当前客户端下的 P2P 隧道。
- 为每条 P2P 隧道设置本地入口端口。
- 显示 `127.0.0.1:端口`，点击复制。
- 检测端口冲突；客户端已连接时禁用冲突操作。
- P2P 操作与客户端连接状态互斥，避免本地端口和连接状态冲突。

### 设置

- 开机自启动（任务计划程序，登录时不弹 UAC）。
- 启动时自动连接。
- 启动时最小化。
- 关闭窗口时最小化到托盘。
- **自动关闭软件**：可选不自动关闭、15 分钟、30 分钟、1 小时、2 小时或 4 小时。
- 自动关闭只退出 GUI，不会停止 NPC Windows 服务，也不会断开隧道。
- 明暗主题、跟随系统主题。
- 到期提醒开关和提醒天数。

### 关于与更新

- 显示应用版本、核心版本、服务端版本、核心路径和运行状态。
- 软件更新通过固定更新清单检查。
- NPC 核心只在本地核心低于服务端版本时推荐更新。
- 核心更新目标为**与服务端相同的版本**，不会直接升级到 GitHub 最新版。
- 软件与核心每 6 小时自动检查一次；发现更新后弹窗提示。
- 手动检查更新仍可在“关于”页使用。

### 单实例与托盘

- 同一用户只运行一个 NPS Pilot 实例。
- 通过桌面快捷方式再次启动时，不会重复打开进程，而是激活已有窗口。
- 托盘图标左键单击、双击或右键菜单“打开 NPS Pilot”都可以打开主界面。
- 关闭主窗口时按设置最小化到托盘或退出；NPC 服务不受影响。

## 日志

### 界面日志

启动页日志区最多保留 **100 条**，超过后自动隐藏最旧记录。日志按批次刷新，避免大量 NPC trace 输出导致界面卡顿。

日志来源包括：

```text
[npc]   NPC 核心日志
[访客]  访问隧道的用户 IP、端口、目标
[ui]    应用事件
```

访问日志示例：

```text
[访客] time=... level=INFO module=core src_ip=42.80.117.156 src_port=21948
       target=127.0.0.1:22729 msg="visitor connection"
```

> 访客 IP 由内置定制 NPC 核心直接记录，不依赖 nps 服务端日志接口，也不需要 nps 管理员网页账号。

### 日志文件

- 应用日志：`%LOCALAPPDATA%\NpsPilot\logs\npspilot.log`
- 单个日志文件最大 **2 MB**。
- 超过 2 MB 时自动轮换为 `npspilot.previous.log`。
- 超过 7 天的旧日志在定期清理时删除。
- NPC 服务日志：`%ProgramData%\NpsPilot\logs\npc-service.log`

## 安装

### 安装版

运行：

```text
NpsPilot-Setup-1.4.6.exe
```

安装程序会请求管理员权限，用于注册 NPC Windows 服务和创建开始菜单/桌面快捷方式。

安装程序会自动读取已安装位置：

```text
HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\NpsPilot
```

如果检测到旧版本，会直接在原目录升级，安装位置保持不变。首次安装可以自定义安装目录。

### 便携版

解压 `NpsPilot-win-x64.zip`，运行 `NpsPilot.exe`。首次启动仍需要管理员权限，用于注册 NPC 服务。

### 运行要求

- Windows 10 / 11 x64
- .NET 8 Desktop Runtime
- 服务端 nps 建议 v0.35.x
- 防火墙放行 nps Web 端口和桥接端口（默认 `8081`、`8024`）

## 快速使用

### 1. 准备 nps 服务端

在服务端 `conf/nps.conf` 中确认：

```ini
web_port=8081
mix_port=8024
web_username=admin
web_password=请替换为强密码
web_require_password=true
open_captcha=false
```

在 nps 后台创建一个客户端，复制客户端的 VKey。

### 2. 配置 Windows 客户端

打开 NPS Pilot，进入“启动”：

- 服务端管理地址：`http://服务器IP:8081`
- 用户名：nps 管理员账号
- 密码 / VKey：管理员密码
- 客户端 VKey：刚才复制的 VKey
- 连接方式：建议保持“自动”

先点击“测试连接”，四项测试通过后点击“启动连接”。

### 3. 创建隧道

进入“隧道管理”，点击“新建隧道”，选择域名转发、TCP、UDP、混合代理或点对点访问，填写目标地址并保存。

### 4. 使用 P2P

进入“P2P 连接”，选择隧道，设置本地端口（默认 2000），连接后复制 `127.0.0.1:端口` 给访问方。

## 从源码构建

### 环境

- Windows 10 / 11 x64
- .NET 8 SDK
- PowerShell 5.1 或 PowerShell 7
- 安装程序编译需要 .NET Framework 4.x 的 `csc.exe`（Windows 自带）

### 还原和编译

```powershell
dotnet restore .\NpsPilot.sln
dotnet build .\NpsPilot.sln -c Release
```

### 发布应用

```powershell
dotnet publish .\src\NpsPilot\NpsPilot.csproj `
  -c Release -r win-x64 --self-contained false `
  -o .\dist\NpsPilot
```

复制核心和说明文件：

```powershell
Copy-Item .\src\NpsPilot\core\npc.exe .\dist\NpsPilot\core\npc.exe
Copy-Item .\README.md .\dist\NpsPilot\
```

### 一键打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Release
```

脚本会生成：

```text
dist\NpsPilot-win-x64.zip
```

### 生成安装程序

```powershell
powershell -NoProfile -ExecutionPolicy Bypass `
  -File .\installer\build-installer.ps1 -Version 1.4.6 -SkipAppBuild
```

输出：

```text
dist\NpsPilot-Setup-1.4.6.exe
```

安装程序是一个自包含的 .NET Framework WinForms 引导程序，会把 `NpsPilot-win-x64.zip` 嵌入到 EXE 资源中。

### 自定义 NPC 核心

仓库包含一个定制 NPC 核心，只新增了访客连接日志输出。应用源码不依赖 nps 服务端日志接口。

定制源码修改点在：

```text
source\nps-core-patch\exit.go
```

该文件对应上游 nps `internal/coreproto/session/exit.go`，在 `serveLink` 中读取 `o.Source` 并输出：

```text
src_ip、src_port、target、network
```

上游项目：<https://github.com/djylb/nps>

## 项目结构

```text
NpsPilot.sln                    解决方案
build.ps1                       WPF 发布与 ZIP 打包
src/NpsPilot/
  App.xaml.cs                   应用启动、托盘、单实例、自动关闭、定时更新
  MainWindow.xaml               主窗口与导航
  Views/                        主页、启动、隧道、P2P、设置、关于
  Windows/                      隧道编辑器
  Services/                     API、NPC、日志、单实例、更新
  Models/                       设置、隧道、客户端模型
  Infrastructure/               路径、主题、日志基础设施
  core/npc.exe                  定制 NPC 核心
installer/
  Installer.cs                  WinForms 安装程序
  build-installer.ps1           安装程序构建脚本
docs/screenshots/               界面截图
releases/                       GitHub 发布产物
source/nps-core-patch/          定制核心源码修改
```

## 数据与安全

- 设置：`%LOCALAPPDATA%\NpsPilot\settings.json`
- 密码和 VKey 使用 Windows DPAPI 加密保存。
- 应用和安装程序需要管理员权限，因为要管理 `Npc` Windows 服务。
- NPC 服务独立于 GUI 运行；关闭或自动退出客户端不会停止隧道。
- 不要公开 `settings.json`、VKey 或包含 VKey 的启动命令。
- 访客日志会记录访问者 IP；请遵守当地隐私法规。

## 常见问题

### 测试连接失败

确认：

1. 管理地址可访问，端口正确；
2. 服务端用户名/密码或客户端 VKey 正确；
3. 防火墙放行 Web 端口和桥接端口；
4. 连接方式与服务端配置匹配，优先使用“自动”。

### 客户端在线但隧道不通

检查 nps 后台隧道目标、目标端口和访问控制。目标地址必须是 NPC 所在机器能访问的地址。

### 日志看不到访客 IP

确认使用的是内置 `core/npc.exe`，并在启动页查看 `[访客]` 记录。日志级别 trace 会产生大量日志，界面只显示最近 100 条，完整内容写入日志文件。

### 托盘图标消失

重新打开 NPS Pilot，程序会激活已有实例。若仍然异常，退出应用后重新启动。

## 许可证

本项目使用 GPL-3.0。上游 nps 项目及其依赖遵循各自许可证，详见 `LICENSE` 和 `THIRD-PARTY-NOTICES.md`。

## 作者

宇梦科技  
项目主页：<https://blog.yumeng-kj.com/>
>>>>>>> be093d5 (first commit)
