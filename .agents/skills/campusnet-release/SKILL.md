---
name: campusnet-release
description: >-
  Automates versioning, changelog maintenance, compilation, Git tagging, and GitHub Release
  publishing for the CampusNetGuard (校园网登录工具) Windows project at D:\CampusNetGuard.
  Use this skill whenever the user asks to release a new version, bump the version, publish
  to GitHub Releases, or update release notes for CampusNetGuard / 校园网登录工具.
---

# CampusNetGuard 自动发版指南

本技能用于规范并自动完成 `D:\CampusNetGuard`（校园网登录工具）的版本号递增、更新日志维护、单文件编译、Git 提交打标以及 GitHub Release 发布（供客户端自动检测到新版本并展示更新公告）。

## 版本命名规范（SemVer）

统一采用 **`vMAJOR.MINOR.PATCH`** 语义化版本：

| 级别 | 触发命令 | 适用场景 | 示例 |
| --- | --- | --- | --- |
| **PATCH** | `-Bump patch` | Bug 修复、UI 微调、文案修正、兼容性修补 | `v1.4.0 → v1.4.1` |
| **MINOR** | `-Bump minor` | 新增向后兼容功能、交互体验升级 | `v1.3.0 → v1.4.0` |
| **MAJOR** | `-Bump major` | 架构重写、大版本改版、不兼容的配置格式变更 | `v1.x.x → v2.0.0` |

### 一致性要求
- `VERSION` 文件：纯数字 `MAJOR.MINOR.PATCH`（不带 `v`，例如 `1.4.0`）。
- Git Tag / GitHub Release Title / `CHANGELOG.md` 标题：统一带 `v`（例如 `v1.4.0`、`## [v1.4.0] - YYYY-MM-DD`）。
- 编译产物：`校园网登录工具.exe`，由 `build.ps1` 自动注入 `FileVersion = X.Y.Z.0` 与 `ProductVersion = X.Y.Z`。
- **更新公告同步**：客户端「检查更新」与顶部新版本横幅直接展示 GitHub Release 的 `body`，而 `release.ps1` 自动从 `CHANGELOG.md` 对应版本章节提取 `body`，从而保证 GitHub 仓库日志、Release 页面与软件内公告三处完全一致。

## 自动发版步骤

1. **确定目标版本号**
   - 读取 `D:\CampusNetGuard\VERSION`，结合本次改动按上述 SemVer 规则确定新版本号（`patch` / `minor` / `major`）。
2. **编写更新日志（必填，简要 + 详细两层）**
   - 在 `D:\CampusNetGuard\CHANGELOG.md` 顶部插入新版本章节，采用「**更新摘要（简版）+ 详细说明（详版）**」双层格式：
     ```markdown
     ## [vX.Y.Z] - YYYY-MM-DD

     ### 更新摘要
     - 3～5 条一句话亮点（纯大白话、无反引号/代码术语，软件更新弹窗默认只展示这部分）
     - ...

     ### 详细说明
     - **条目名称**：完整功能与修复细节（展示在 GitHub Releases 页面及弹窗「详细说明」）
     ```
   - 客户端弹窗默认只展示「更新摘要」保持简洁清爽，点「详细说明」或「查看发布页」可看完整版。
3. **预演校验（Dry Run）**
   - 运行：
     ```powershell
     powershell -ExecutionPolicy Bypass -File D:\CampusNetGuard\release.ps1 -SetVersion X.Y.Z -DryRun
     ```
   - 确认能正确提取 `CHANGELOG.md` 更新公告，且无敏感文件（`dormnet-*.exe`、`offline_probe_report.txt`、`*.exe`）进入 Git 追踪列表。
4. **检查 Git 与 GitHub 登录状态**
   - 检查 `git config user.name`、`git config user.email` 以及 `gh auth status`。
   - 若 `gh` 未登录，提示用户先运行 `gh auth login` 完成授权后再执行远程推送（可先用 `-SkipPush` 完成本地发版与构建）。
5. **执行正式发版（云端 Actions 自动构建发布）**
   - 运行：
     ```powershell
     powershell -ExecutionPolicy Bypass -File D:\CampusNetGuard\release.ps1 -SetVersion X.Y.Z
     ```
   - 脚本会自动完成：更新 `VERSION` → 本地编译更新 `校园网登录工具.exe` 并校验版本属性 → `git commit` & `git tag vX.Y.Z` → 推送 `main` 与标签 `vX.Y.Z`。
   - 推送标签后，GitHub Actions（`.github/workflows/release.yml`）会在 `windows-latest` 云端自动透明编译生成 `CampusNetGuard-vX.Y.Z-win.exe`、计算 `SHA256SUMS.txt`、生成 Sigstore Build Provenance 来源证明，并从 `CHANGELOG.md` 提取更新公告自动发布 GitHub Release。（若需绕过 Actions 改为本地直接上传，可附加 `-LocalUpload`。）
6. **发版后验证**
   - 用 `gh run list -R Leslie0957/CampusNetGuard --limit 3` 确认云端 Actions 构建与发版成功（`conclusion: success`）。
   - 用 `gh release view vX.Y.Z -R Leslie0957/CampusNetGuard` 确认 Release URL、更新公告、`CampusNetGuard-vX.Y.Z-win.exe` 与 `SHA256SUMS.txt` 均已就位。
   - 确认本地 `D:\CampusNetGuard\校园网登录工具.exe` 的 `ProductVersion` 与 `VERSION` 一致，且桌面快捷方式仍正常可用。
