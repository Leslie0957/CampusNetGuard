# 校园网登录工具（CampusNetGuard）

[![Latest Release](https://img.shields.io/github/v/release/Leslie0957/CampusNetGuard?label=%E4%B8%8B%E8%BD%BD%E6%9C%80%E6%96%B0%E7%89%88&color=C41A21)](https://github.com/Leslie0957/CampusNetGuard/releases/latest)
[![Build and Release](https://github.com/Leslie0957/CampusNetGuard/actions/workflows/release.yml/badge.svg)](https://github.com/Leslie0957/CampusNetGuard/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](./LICENSE)

> **直接下载可执行程序（Windows 免安装单文件）**：👉 **[前往 Releases 下载最新版（校园网登录工具.exe）](https://github.com/Leslie0957/CampusNetGuard/releases/latest)**

面向 **重庆人工智能学院（CQCAI）** Dr.COM 校园网认证环境的 Windows 轻量级校园网登录与自动守护工具。

单文件免安装、零第三方依赖（基于 Windows 10/11 自带的 .NET Framework 4），无需每次手动打开浏览器输入账号密码，支持断网自动重登、PC / 移动端设备标识（UA）切换、防多设备冲突熔断保护及定时刷新重登。

---

## 核心功能

- **断网自动重登与休眠秒级恢复（后台守护）**
  - 按设定周期（`30 秒` / `60 秒` / `2 分钟` / `5 分钟`）检测校园网在线状态，掉线后自动直连认证网关完成重新登录，不受本机 HTTP 代理影响。
  - 自动监听电脑休眠唤醒与有线/WiFi 网络切换事件，约 3.5 秒网络就绪后立即检测并重登，无需等待完整轮询周期。
  - 首次打开默认不自动守护；点击「开启守护」时弹出上线方式确认框，可选择以 **电脑端** 或 **手机端** 刷新登录一次后再进入守护。
- **在线时长横幅与可收缩「守护设置」**
  - 实时读取本校网关会话时长，顶部横幅精确显示**本次登录持续时间**与**预计下次重登时间**，支持一键关闭或随时通过开关恢复。
  - 「守护设置」卡片首次配置时默认展开，开启守护后自动收起为精简摘要栏；展开后提供「开机自启动」「重连成功弹窗」「显示在线时长横幅」独立滑动开关，检测周期默认 `60 秒`。
- **设备类型（UA）切换**
  - 在首页一键切换 **PC 端** 与 **移动端** 登录标识（带二次确认，确认后自动注销当前会话并以新设备标识重新登录）。
  - 完整联动 Dr.COM 认证所需的 `User-Agent`、`terminal_type`、`user_account` 前缀与 `callback` 参数，方便同一账号在多台电脑上分别使用 PC / 移动端名额，避免互相挤下线。
- **防同端设备冲突熔断（5 次保护）**
  - 登录后短时间内（至少 6 分钟窗口）若再次被网关挤下线，判定为疑似同账号同端设备抢占：
    - 第 **1～4 次**：弹出非阻塞警告窗与托盘提示，显示当前冲突次数与剩余熔断次数，本次仍尝试重登；
    - 第 **5 次**：触发熔断，自动停止守护并停止自动登录，避免两台电脑无限互相踢下线。
  - 连续密码/账号错误 2 次同样触发防锁号保护并自动暂停守护。
- **闹钟式定时刷新重登**
  - 支持按星期一至星期日任意组合与指定时刻（`HH:mm`）定时主动注销并重新登录。
- **本地加密存储与静默驻留**
  - 账号密码仅保存在本机 `%APPDATA%\CampusNetGuard\config.json`，密码使用 **Windows DPAPI（CurrentUser）** 加密，不保存明文。
  - 支持最小化到系统托盘后台运行及 Windows 开机静默自启动（`--minimized`），移动程序位置后启动时自动修复自启动路径。
- **重连成功通知（全屏防打扰与静默开关）**
  - 每次守护重连成功时，非全屏状态下弹出提示框，清晰显示本次重连时间与预计下一次重连时间；弹窗左下角支持勾选「不再弹出此框」，并可随时在「守护设置」中通过开关重新开启；
  - 若当前处于全屏游戏/视频/演示模式，不弹出窗口打断画面，改为在底部任务栏与系统托盘状态栏增加闪烁图标提醒，点击即可查看详情。
- **版本管理与软件内一键自更新**
  - 通过根目录 `VERSION` 与 `CHANGELOG.md` 统一管理语义化版本（`vMAJOR.MINOR.PATCH`）与更新公告。
  - 启动 5 秒后及之后每 4 小时静默检测 GitHub Releases 新版本（支持 `ETag` / `304` 节省配额）；检测到新版时自动在**软件最顶部显示更新横幅**（隐藏在托盘且非全屏时还会弹出一次轻量气泡提醒），支持在软件内点击「一键更新」自动下载、校验 `SHA256SUMS.txt` 并原位替换重启。
  - 也可随时点击软件右上角「检查更新」手动查询；系统托盘右键菜单精简为「打开主界面」与「退出」。

---

## 使用方法

### 方式一：直接下载运行（推荐）
1. 前往 **[Releases 最新版页面](https://github.com/Leslie0957/CampusNetGuard/releases/latest)** 下载 `CampusNetGuard-v*-win.exe`（`校园网登录工具`）。
2. 连接到本校校园网（有线或校园 WiFi），双击运行。
3. 输入自己的学号/工号与校园网密码，选择 `PC 端` 或 `移动端`，点击 **开启守护** 并确认上线方式即可。

> **提示**：Releases 附件由 **GitHub Actions 云端从公开源码自动编译生成**，附带 `SHA256SUMS.txt` 校验值与 GitHub Build Provenance 来源证明，确保二进制与源码完全一致。由于暂未购买商业代码签名证书，首次双击若出现 Windows SmartScreen 提示，选择「更多信息 → 仍要运行」即可；也可采用下方「方式二」在本地从源码一键编译。

### 方式二：从源码一键编译（无需安装 Visual Studio）
Windows 10 / 11 系统已自带 .NET Framework 4 编译器（`csc.exe`），克隆或下载本仓库后，在项目根目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

约 1～2 秒即可在当前目录生成单文件 `校园网登录工具.exe`（约 300 KB）。版本统一由根目录 `VERSION` 文件管理，也支持编译时自动升级版本号：

```powershell
# 递增修订号 / 次版本号 / 主版本号，或指定版本号
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Bump patch
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SetVersion 1.3.0
```

---

## 校园网协议与设备标识说明

本工具默认适配重庆人工智能学院 Dr.COM ePortal 认证网关（`172.22.184.89:801`），参考了开源项目 DormNet 对 CQCAI 终端标识的适配参数：

| 设备类型 | `terminal_type` | `user_account` 前缀 | `callback` | `User-Agent` |
| --- | :---: | :---: | :---: | --- |
| **PC 端** | `1` | `,0,` | `dr1020` | Windows 10 Edge Desktop UA |
| **移动端** | `2` | `,1,` | `dr1012` | Android Edge Mobile UA |

- 登录与注销请求均强制直连内网（`Proxy = null`），并自动从网关跳转与 `a79.htm` 提取 `wlanuserip`、`wlanusermac`、`wlanacip`、`wlanacname` 等参数。
- 如需排查不同楼栋/网段的离线认证页参数，可运行仓库内附带的只读脱敏诊断脚本 `运行离线检测.bat`（调用 `offline_probe.ps1`，不会读取或记录任何密码）。

---

## 目录结构

```text
.
├── .github/workflows/
│   └── release.yml         # GitHub Actions 云端自动编译、SHA-256、来源证明与发版
├── src/
│   └── Program.cs          # 全部客户端认证、守护、冲突熔断与 WinForms UI 源码
├── assets/
│   ├── cqcai_icon.ico      # 程序图标（编译时内嵌）
│   └── cqcai_icon_256.png  # 界面校徽（编译时内嵌）
├── build.ps1               # 一键编译与版本号注入脚本（调用系统自带 .NET 4 csc.exe）
├── release.ps1             # 一键自动发版脚本（校验日志、编译、打标、推 GitHub Release）
├── VERSION                 # 统一版本号文件（MAJOR.MINOR.PATCH）
├── CHANGELOG.md            # 版本更新日志（发版时自动同步为客户端更新公告）
├── offline_probe.ps1       # 校园网离线认证页只读脱敏诊断脚本
├── 运行离线检测.bat          # 诊断脚本启动入口
├── LICENSE                 # MIT 开源协议
└── README.md
```

---

## 数据与隐私

- 配置文件路径：`%APPDATA%\CampusNetGuard\config.json`（密码经 Windows DPAPI 绑定当前用户加密）
- 运行日志路径：`%APPDATA%\CampusNetGuard\guard.log`（仅记录时间与认证状态，不记录密码）
- 联网行为说明：仅访问本校内网认证网关（及系统连通性跳转探测地址）用于校园网登录维护，以及只读访问 GitHub Releases API 用于检查新版本，**不采集任何遥测数据，不向任何其他第三方服务器上传数据**。

---

## 致谢与声明

- 设备类型（PC / 移动端）与 UA 切换协议参数参考自开源项目 [DormNet](https://github.com/sgpublic/dormnet)。
- 本工具仅用于改善重庆人工智能学院师生的正常校园网登录与断线重连体验，请遵守学校网络管理规定，合理使用本人账号。

---

## English Overview & Code Signing Policy

### About
**CampusNetGuard** is an open-source, lightweight Windows utility (.NET Framework 4 WinForms, zero third-party runtime dependencies) designed to help students and faculty at Chongqing College of Artificial Intelligence (CQCAI) maintain stable Dr.COM campus network connectivity, with automatic disconnect recovery, PC/Mobile terminal profile switching, anti-conflict circuit-breaking, scheduled refresh, and GitHub Release update checking.

### Privacy Policy
This program does **not** collect telemetry, analytics, usage statistics, or personal information, and does **not** transmit user data to any third-party tracking servers. Its only network requests are:
1. **Campus authentication portal** (`http://172.22.184.89:801` and captive-portal redirect probe `http://www.msftconnecttest.com/connecttest.txt`): used exclusively to check login status and authenticate/logout with the user's own campus network credentials.
2. **GitHub Releases API** (`https://api.github.com/repos/Leslie0957/CampusNetGuard/releases/latest`): read-only check for newer public releases using `ETag` conditional requests, sending no user identifiers or credentials.

User credentials are stored exclusively on the local machine (`%APPDATA%\CampusNetGuard\config.json`) and encrypted with Windows DPAPI (`DataProtectionScope.CurrentUser`).

### Code Signing Policy
- **Build & Signing Scope**: Official release binaries (`CampusNetGuard-v*.exe`) are built strictly from public source code in this repository via GitHub Actions (`.github/workflows/release.yml`) from tagged releases (`v*.*.*`) on the `main` branch, published alongside `SHA256SUMS.txt` and GitHub Build Provenance Attestations.
- **Team Roles**:
  - Maintainer / Committer / Approver: [@Leslie0957](https://github.com/Leslie0957) (protected with GitHub Two-Factor Authentication).
- **Signing Provider**: Planned for / applicable to official signed releases via free open-source code signing by [SignPath.io](https://signpath.io/) with a certificate by [SignPath Foundation](https://signpath.org/).
