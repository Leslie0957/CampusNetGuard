<div align="center">

<img src="assets/cqcai_icon_256.png" alt="CampusNetGuard Logo" width="76" />

# 校园网登录工具（CampusNetGuard）

面向 **重庆人工智能学院（CQCAI）** Dr.COM 校园网的 Windows 自动登录与后台守护工具<br />
单文件免安装 · 零第三方依赖 · 基于 Windows 10/11 自带 .NET Framework 4.5+

[![Latest Release](https://img.shields.io/github/v/release/Leslie0957/CampusNetGuard?label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC&color=C41A21)](https://github.com/Leslie0957/CampusNetGuard/releases/latest)
[![Build and Release](https://img.shields.io/github/actions/workflow/status/Leslie0957/CampusNetGuard/release.yml?branch=main&label=%E6%9E%84%E5%BB%BA%E7%8A%B6%E6%80%81)](https://github.com/Leslie0957/CampusNetGuard/actions/workflows/release.yml)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6)](#快速上手)
[![License: MIT](https://img.shields.io/badge/License-MIT-2E7D32)](./LICENSE)

**[下载最新版 (Releases)](https://github.com/Leslie0957/CampusNetGuard/releases/latest)** · [更新日志](./CHANGELOG.md) · [快速上手](#快速上手) · [常见问题](#常见问题) · [English](#english-overview)

<br />

<img src="docs/images/main-overview.png" alt="校园网登录工具主界面" width="380" />

<sub>主界面使用演示账号和模拟数据。下方「界面展示」可查看守护设置、托盘更新提醒、月报与网络诊断示例。</sub>

</div>

---

## 快速上手

1. 前往 **[GitHub Releases 最新版](https://github.com/Leslie0957/CampusNetGuard/releases/latest)** 下载 `CampusNetGuard-v*-win.exe`（免安装单文件，约 450 KB）。
2. 连接本校校园网（有线或校园 WiFi），双击运行程序。
3. 输入学号 / 工号与校园网密码（首次输入默认明文可见，方便核对防输错；保存后自动切换为圆点掩码），选择 **PC 端** 或 **移动端**，点击 **开启守护** 并确认上线方式即可在后台持续守护。
4. 首次运行默认开启「开机自启动」（开机时静默启动至托盘），可在「守护设置」中随时调整。点击最小化会保留底部任务栏图标，点击关闭则隐藏至右下角系统托盘继续运行。

> [!NOTE]
> 官方发布附件由 **GitHub Actions 云端从公开源码自动编译**，附带 `SHA256SUMS.txt` 校验文件与 GitHub Build Provenance 构建来源证明。当前二进制尚未申请到商业代码签名证书，首次运行若触发 Windows SmartScreen 提示，可点击「更多信息 → 仍要运行」，或按下方步骤直接从源码本地编译。

---

## 核心功能

### 校园网环境识别与阶梯重连
- **四态精准判定**：严格解析本校 Dr.COM 状态接口的 HTTP 状态码、回调名与认证结果，区分「在线」「已确认离线」「网关暂不可达」「未识别到校园网」，仅在确认离线后发起登录。
- **跨网段动态参数与多网卡精准匹配**：离线认证时优先直连公网裸 IP（`223.5.5.5` / `1.1.1.1`）绕过离线 DNS 超时，快速捕获不同楼栋/网段的真实接入设备参数（AC IP 与 AC 名称成对覆盖并按网段缓存）；结合网关返回的本机 IP 精确匹配对应物理网卡 MAC，避开 VPN 与虚拟网卡干扰。
- **非校园网自动休眠**：切到家庭 WiFi 或手机热点时自动暂停认证并每 5 分钟只读复查，不产生无效请求。
- **阶梯退避与秒级唤醒**：网关抖动或重登连续失败时按 `5 秒 → 15 秒 → 30 秒 → 60 秒 → 5 分钟` 逐步退避，恢复在线后重置；系统休眠唤醒或切网约 3.5 秒后自动检测。
- **可取消后台任务**：暂停守护、切网或系统休眠时立即取消等待中的任务并尝试中止在途网络请求（已送达网关的请求无法撤回）。

### PC / 移动端切换与防冲突熔断
- **终端标识一键切换**：首页直接切换 **PC 端** / **移动端**（带二次确认），联动切换 Dr.COM 所需的 `User-Agent`、`terminal_type`、账号前缀与 `callback`，方便多设备分别使用电脑与手机名额。
- **防同端抢占熔断**：登录后短时间窗口（至少 6 分钟）内反复被挤下线时，第 1～4 次弹出疑似冲突警告并提示剩余次数，第 5 次自动熔断并停止守护，防止多台设备无限互踢；连续账密错误 2 次同样触发防锁号保护。
- **彻底注销下线**：主界面学号右侧与系统托盘均提供注销入口，严格按本校网关规则先解绑 MAC 再执行登出并复查离线状态，避免注销后立即被无感知认证重连。

### 守护设置、定时刷新与在线统计
- **可折叠守护设置**：五项常用开关统一为圆角滑动开关，首次配置默认展开、开启守护后自动收起；展开后仅点击「收起」按钮才折叠防误触。支持自定义圆角下拉检测周期（`30 秒` / `60 秒` / `2 分钟` / `5 分钟`）、默认开启的开机静默自启动（老用户保留原有配置，移动程序位置后自动修复自启路径）、重连成功弹窗与「显示本次登录信息」开关。
- **闹钟式定时刷新重登**：支持在开关关闭状态下预设每周刷新星期与时刻（`HH:mm`），未启用时自动置灰降噪，开启前二次确认计划并提示会短暂断网。
- **全屏防打扰提醒**：非全屏状态下重连成功可弹窗提示本次重连与下次检测时间；全屏游戏、视频或演示模式下不弹窗打断，改为任务栏与托盘图标闪烁提醒。
- **运行统计**：收起时可查看累计在线时长、成功重连次数、本次在线时长和下次检测或重试时间。将鼠标移到本次在线时长上可查看计时起点。展开后可查看累计、今日、周报和月报，包含在线时长、自动重连、重连成功、异常掉线和最近重连时间。累计页另显示近 7 天的在线趋势。
- **查看历史**：周报按本机时间从周一到周日统计，月报按自然月统计。点击「上周」或「上月」翻阅历史，点击日期返回本期。每根柱子代表一天，越高表示当天累计在线越久。把鼠标移到图表上可查看当天的在线、重连和掉线情况。没有记录的日期不补算。
- **后台计时**：开启守护后，最小化到任务栏或隐藏至托盘均可持续累计在线时长。退出、休眠、离线、网络状态未知，以及暂停守护且隐藏窗口时停止累计。手动注销和主动刷新不计入异常掉线。升级时保留旧版统计文件中的一天，无法恢复此前已被旧版清除的记录。
- **托盘快捷控制与更新角标**：统一白底圆角托盘右键菜单，顶部卡片实时展示连接状态与在线时长；支持打开主界面、立即检测（只读）、暂停 / 开启守护、注销下线与退出程序。检测到新版本时，托盘图标自动短时闪烁（全屏静默防打扰）并常驻右上角暖橙色角标圆点，悬停提示新版本号，右键菜单顶部直达「发现新版本」一键更新。

### 一键只读网络诊断与软件更新
- **运行日志**：默认显示最近四行，长消息自动换行，可向上滚动或拉高窗口查看更多记录，脱敏记录认证参数来源与网关返回码便于排错。
- **五步网络诊断**：运行日志区内置「网络诊断」入口，只读检查本机网络、IPv4 地址、校园网网关、认证状态接口与当前设备登录状态，关闭窗口自动取消检测，并可一键复制不含账号、密码、IP、MAC 或日志原文的脱敏排查报告。
- **软件更新**：启动约 5 秒后及每 4 小时静默检查。发现新版时通过顶部横幅、托盘图标短时闪烁与常驻角标圆点以及托盘右键入口同步提醒，用户确认后下载。客户端核对 GitHub 发布记录和官方清单，直连及镜像下载均强制校验 SHA-256，新版启动并确认前保留备份。

---

## 界面展示

| 守护设置展开 | 托盘更新角标与右键菜单 |
| :---: | :---: |
| <img src="docs/images/main-settings.png" alt="守护设置展开界面" width="360" /> | <img src="docs/images/tray-update.png" alt="右下角托盘更新角标与白底圆角右键菜单" width="360" /> |
| 统一滑动开关、圆角周期/时间选择器与每周计划 | 深浅任务栏常驻更新角标、悬停提示与右键直达更新 |

| 运行统计月报（模拟数据） | 一键网络诊断（只读） |
| :---: | :---: |
| <img src="docs/images/statistics-month.png" alt="月报示例，包含在线时长、重连、掉线与每日在线趋势" width="360" /> | <img src="docs/images/network-diagnostics.png" alt="校园网网络诊断弹窗" width="360" /> |
| 累计 / 今日 / 周报 / 月报与每日在线时长趋势图 | 5 项状态排查与一键复制脱敏报告 |

---

## 常见问题

**首次运行出现 Windows SmartScreen「已保护你的电脑」提示怎么办？**  
由于个人开源项目暂未配备商业代码签名证书，Windows 首次遇到新版本可执行文件时可能提示未知发布者。点击「更多信息 → 仍要运行」即可；如需自行验证文件一致性，可核对 Release 中的 `SHA256SUMS.txt` 或直接本地从源码编译。

**两台电脑同时用同一个账号登录，会一直互相挤下线吗？**  
如果在两台电脑上都选择「PC 端」且同时开启守护，确实会争夺同一名额。建议将其中一台切换为「移动端」分占不同名额；即使忘记切换，内置的 5 次防冲突熔断机制也会在连续被挤 5 次后自动停止守护，避免死循环。

**为什么点「注销」后不会立刻又自动连上了？**  
本校网关启用了 MAC 无感知认证（`un_bind_mac = 1`）。程序在注销时会先解绑当前设备 MAC，再调用登出接口、重置门户配置缓存并复核下线状态，确保主动注销后真正保持离线。

**点击最小化和关闭按钮有什么区别？**  
点击顶部最小化按钮或底部任务栏图标会执行标准最小化，保留底部任务栏图标，再次点击即可快速恢复窗口；点击关闭按钮（`×`）会将程序隐藏至右下角系统托盘继续后台守护，双击托盘图标可重新打开，右键托盘菜单可彻底退出程序。

**校园网未开启代理，软件内检查更新和一键更新能用吗？**  
这取决于当前网络能否访问 GitHub 官方来源。客户端会同时请求正式发布记录和官方清单，必要时参考备用清单。仅能访问镜像时，无法独立核实版本和摘要，软件会停止更新。可稍后点击「重试更新」或换网络查看发布页。遇到错误可点「复制诊断」，报告只列来源域名，不包含账号、IP、MAC、文件路径或完整链接。

使用 2.0.x 时，如果提示已是最新或校验文件下载失败，可从[正式发布页](https://github.com/Leslie0957/CampusNetGuard/releases)下载同一版本的 EXE 和 `SHA256SUMS.txt`。用 PowerShell 的 `Get-FileHash -Algorithm SHA256 -LiteralPath '下载的文件路径'` 核对同名条目。校验一致后从托盘退出旧版，保持原路径和文件名替换并启动。校验不一致时请停止安装。

**开机自启动或电脑休眠唤醒后需要手动点吗？**  
首次运行默认开启「开机自启动」（可在「守护设置」中随时关闭），开机时会以最小化到托盘的方式静默启动（`--minimized`）；只要退出前守护处于开启状态，开机后与休眠唤醒约 3.5 秒后都会自动检测并维持在线。

---

## 从源码编译与测试

Windows 10 / 11 系统自带 .NET Framework 4 编译器（`csc.exe`），**无需安装 Visual Studio**。克隆或下载源码后，在仓库根目录运行：

```powershell
# 一键编译单文件 校园网登录工具.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 运行离线回归测试（覆盖状态分类、退避重试、登录前置、任务取消、每日统计、冲突计数、更新与发布校验）
powershell -ExecutionPolicy Bypass -File .\tests\run.ps1

# 可选的跨版本升级测试，需要 Python 3 和本地 v2.0.0、v2.0.1、v2.0.2、v2.1.0 标签，仅使用回环服务和 obj 下的测试副本
powershell -ExecutionPolicy Bypass -File .\tests\run.ps1 -Upgrade
```

版本号由根目录 `VERSION` 统一管理，支持在编译时同步递增或指定版本：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Bump patch
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SetVersion 2.0.0
```

### 目录结构

```text
.
├── .github/workflows/
│   └── release.yml         # GitHub Actions 云端编译、离线测试、SHA-256、来源证明、Release 与 release-meta 清单
├── src/
│   ├── Program.cs          # 程序入口、单实例互斥与更新通道元数据
│   ├── Core/               # 配置与 DPAPI 加密、Dr.COM 认证、四态策略、阶梯退避、冲突熔断、统计与诊断
│   ├── Schools/            # 高校预设与设备类型（UA）参数（预留多校扩展）
│   ├── Updater/            # GitHub 与免代理备用通道检查更新、SHA-256 校验与原位自升级
│   └── UI/                 # 高分屏自绘控件、确认/更新/重连/诊断弹窗与主界面
├── tests/                  # 480+ 项离线回归测试（GuardTests / UpdateTests / StatisticsTests / ReleaseTests）
├── docs/images/            # README 界面展示截图（已脱敏）
├── assets/                 # 编译内嵌图标与校徽资源
├── build.ps1               # 调用系统自带 .NET 4 csc.exe 的一键编译脚本
├── release.ps1             # 本地校验、打标与触发云端发版脚本
├── offline_probe.ps1       # 校园网楼栋/网段深度抓包排查脚本（本地报告含网络地址，分享前请脱敏）
├── VERSION                 # 语义化版本号（MAJOR.MINOR.PATCH）
└── CHANGELOG.md            # 双层结构更新日志（自动同步至 Release 与软件内更新弹窗）
```

### 校园网协议参数（CQCAI Dr.COM）

默认适配重庆人工智能学院 Dr.COM ePortal 认证网关（`172.22.184.89:801`），登录与注销请求均强制直连内网（`Proxy = null`），离线时优先通过裸 IP 探测（`223.5.5.5` / `1.1.1.1`）及网关跳转、`a79.htm` 动态提取 `wlanuserip`、`wlanusermac`、`wlanacip`、`wlanacname`，并按本机 IP 精确匹配对应物理网卡：

| 设备类型 | `terminal_type` | `user_account` 前缀 | `callback` | `User-Agent` |
| --- | :---: | :---: | :---: | --- |
| **PC 端** | `1` | `,0,` | `dr1020` | Windows 10 Edge Desktop UA |
| **移动端** | `2` | `,1,` | `dr1012` | Android Edge Mobile UA |

---

## 数据与隐私

- **本地文件**：
  - `%APPDATA%\CampusNetGuard\config.json`：账号与守护配置，密码经 **Windows DPAPI（CurrentUser）** 加密存储，不保存明文。
  - `%APPDATA%\CampusNetGuard\statistics.json` 保存当前统计日的数据，沿用旧版格式。
  - 同目录下的 `statistics-history.json` 按日期长期保留每日汇总，`.bak` 保存上一次归档。统计文件不含账号、密码、IP 或 MAC，不上传。
  - `%APPDATA%\CampusNetGuard\guard.log`：运行状态日志，仅记录时间与认证结果，不记录密码。
  - `%APPDATA%\CampusNetGuard\update.log` 从 v2.2.1 发起更新时记录替换阶段、时间、错误码和回退结果。相同方括号短编号的记录属于同一次更新。达到 128 KB 后，下次准备替换时重新开始记录。
- **网络访问**：
  - 仅在校园网检测与认证时访问学校认证网关及离线跳转探测地址（`223.5.5.5`、`1.1.1.1` 及 Windows / Apple 连通性检测地址，仅用于捕获校园网认证跳转参数，不提交凭据）。
  - 仅在检查或下载更新时访问 GitHub，直连失败时回退至 `jsDelivr` / `gh-proxy` 备用镜像（所有更新包均使用官方摘要校验 SHA-256）。更新请求不携带校园网账号、密码、运行统计或诊断报告，软件无任何遥测上报。
- **传输说明**：本校 Dr.COM 认证接口使用 HTTP GET 并在参数中以 Base64 编码提交凭据。DPAPI 仅保护本机存储安全，请仅在可信的校园网络环境中使用，切勿对外分享原始登录请求链接。

---

## 致谢与协议

- PC / 移动端设备标识（UA）参数参考自开源项目 [DormNet](https://github.com/sgpublic/dormnet)。
- 本项目基于 [MIT License](./LICENSE) 开源，仅用于改善重庆人工智能学院师生的正常校园网登录与断线重连体验，请遵守学校网络管理规定。

---

## English Overview

### About
**CampusNetGuard** is an open-source, single-file Windows utility (.NET Framework 4.5+ WinForms, zero third-party runtime dependencies) built for students and faculty at **Chongqing College of Artificial Intelligence (CQCAI)** to maintain reliable Dr.COM campus network access. It features four-state campus network detection, raw-IP captive portal discovery with exact IP-to-MAC physical NIC matching across subnets and VPNs, stepped exponential backoff, cancellable background operations, PC/Mobile terminal profile switching, anti-conflict circuit breaking, scheduled refresh, cumulative statistics with daily, weekly and monthly reports, read-only anonymized diagnostics, restrained system tray update badges & right-click menu controls, and dual-channel self-updating with mandatory SHA-256 verification.

### Privacy Policy
All configuration, statistics, and runtime logs stay strictly on the local device. Saved passwords are encrypted per user with Windows DPAPI (`CurrentUser`). The application collects no telemetry and never uploads diagnostics, credentials, or statistics. Network requests are limited to the campus Dr.COM gateway, offline captive-portal probes (`223.5.5.5`, `1.1.1.1`, and OS connectivity check URLs without credentials), and GitHub Releases (with optional proxy-free fallback mirrors verified via SHA-256). Because the campus Dr.COM portal itself uses HTTP GET with Base64-encoded credentials, use the client only on trusted campus networks and never share raw login URLs.

### Build Verification & Code Signing Policy
- **Transparent Cloud Builds**: Official release binaries (`CampusNetGuard-v*.exe`) are compiled directly from public source code on tagged `main` commits via GitHub Actions (`.github/workflows/release.yml`), published together with `SHA256SUMS.txt` and GitHub Build Provenance Attestations.
- **Maintainer**: [@Leslie0957](https://github.com/Leslie0957) (GitHub account protected with Two-Factor Authentication).
- **Code Signing Status**: Release binaries are currently unsigned. We intend to apply for free open-source code signing through [SignPath Foundation](https://signpath.org/) once the repository meets its community visibility criteria. Until then, users may verify downloads against `SHA256SUMS.txt` / GitHub Attestations or compile directly from source with `./build.ps1`.
