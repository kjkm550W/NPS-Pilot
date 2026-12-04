# NPS Pilot 安装包制作

本目录包含一个**可直接生成安装 EXE 的 WinForms 安装器**，以及一份可选的 Inno Setup 6 脚本。

最终用户只需要运行一个文件：

```text
dist\NpsPilot-Setup-1.5.0.exe
```

安装器会把应用装到：

```text
%ProgramFiles%\NPS Pilot
```

需要管理员权限，安装位置可在向导中修改，默认 Program Files。

## 1. 先发布应用

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

输出：

```text
dist\NpsPilot\
dist\NpsPilot-win-x64.zip
```

安装器会把 `NpsPilot-win-x64.zip` 嵌入安装 EXE，所以请先完成这一步。

## 2. 生成安装程序

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-installer.ps1
```

输出：

```text
dist\NpsPilot-Setup-1.5.0.exe
```

安装器本身使用 Windows 自带的 **.NET Framework 4.8** 编译，Windows 10/11 默认具备，不需要额外安装运行时。它会在安装前检测 **.NET 8 Desktop Runtime**（NPS Pilot 本体需要）；缺少时会打开微软官方下载页。

安装器功能：

- 关闭正在运行的 `NpsPilot.exe` / `npc.exe`；
- 解压应用到 `%ProgramFiles%\NPS Pilot`；
- 可选桌面快捷方式、开始菜单快捷方式；
- 可选安装完成后启动；
- 写入全机卸载项（HKLM）；
- 生成 `uninstall.cmd`，可从「设置 → 应用」卸载；
- 保留 `%LOCALAPPDATA%\NpsPilot` 下的用户设置/应用日志；npc 服务日志在 `%ProgramData%\NpsPilot\logs`。

## 3. 安装器源码

`Installer.cs` 是一个独立的 WinForms 安装器，由 `build-installer.ps1` 用 .NET Framework 的 `csc.exe` 编译：

```text
csc.exe /target:winexe /platform:x64
        /resource:dist\NpsPilot-win-x64.zip,payload.zip
        /win32icon:src\NpsPilot\Assets\app.ico
        installer\Installer.cs
```

修改应用版本时，同时修改：

- `src\NpsPilot\NpsPilot.csproj` 的 `Version`；
- `src\NpsPilot\Infrastructure\AppInfo.cs` 的 fallback；
- `installer\Installer.cs` 的 `AppVersion` 和 assembly 版本；
- 本文档中的输出文件名。

## 4. 可选：Inno Setup 6（正式发布推荐）

Inno Setup 的安装向导、开始菜单和卸载项更规范。安装 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 后：

```powershell
iscc.exe .\installer\NpsPilot.iss
```

输出同样是 `dist\NpsPilot-Setup-1.5.0.exe`。`.iss` 已包含：

- 全机安装，需要管理员权限；
- 可选桌面快捷方式；
- `.NET 8 Desktop Runtime` 检查；
- 整个 `dist\NpsPilot\` 目录打包；
- 卸载项。

## 5. 让“检查应用更新”工作

NPS Pilot 会优先读取「设置 → 软件更新」里的应用更新清单地址；留空时读取程序目录的 `update.json`。

清单格式：

```json
{
  "version": "1.2.1",
  "published_at": "2026-12-01T10:00:00+08:00",
  "notes": "修复内容……",
  "download_url": "https://your-domain.example/npspilot/NpsPilot-Setup-1.2.1.exe",
  "sha256": "安装包 SHA-256（可选，建议填写）"
}
```

发布新版本：

1. 修改版本号并重新发布；
2. 生成新的便携包和安装包；
3. 把新的 `update.json` 和安装包上传到静态文件服务器；
4. 在用户机器上把「设置 → 软件更新 → 应用更新清单地址」设为清单 URL，或把 `update.json` 放到程序目录。

`download_url` 可以是绝对 URL；相对地址会相对于清单地址解析。下载完成后，NPS Pilot 会提示运行安装程序并退出自身。

## 6. npc 核心更新规则

「关于 → npc 核心更新」会：

1. 读取本机 `npc.exe -version`；
2. 请求服务端 `/api/v1/auth/bootstrap` 的 `app.version`；
3. 两者不一致时**不推荐更新**，并隐藏更新按钮；
4. 一致时才查询 GitHub 最新 nps release；
5. 最新核心版本仍须与服务端版本一致，才会提供更新。

因此服务端升级后，应先使用与服务端一致的新核心；核心不一致时不要盲目点更新。

## 7. 代码签名（正式分发必做）

未签名的 EXE 会触发 SmartScreen。准备代码签名证书后：

```powershell
signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /a "dist\NpsPilot-Setup-1.5.0.exe"
```

同时建议对 `NpsPilot.exe` 签名。签名文件不要提交到源码仓库。

## 8. 常见问题

- **安装器提示缺少 .NET 8**：安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)，或改用 self-contained 发布（需要 NuGet 下载 runtime pack）。
- **安装后首次启动空白**：确认 `Assets\app.ico` 和 `core\npc.exe` 在安装目录内。
- **设置没保留**：设置位于 `%LOCALAPPDATA%\NpsPilot\settings.json`，不会随安装目录删除。
- **升级安装**：直接覆盖安装到同一目录即可，用户设置和 VKey 不会被覆盖。
- **卸载**：不会删除 `%LOCALAPPDATA%\NpsPilot` 中的用户设置；需要彻底清理时手动删除该目录。
