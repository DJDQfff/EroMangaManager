# CommunityToolkit.WinUI Uno 7 支持检查

## 2026-12-07
- 7 个包版本列表一致，最新为 **8.3.261203**（首个 8.3 稳定版，2026-12-04T19:07Z 发布，tag `8.3.261203`，非 prerelease）——比基线 8.3.260402-preview2 更新。
- 但 Uno 支持状态未变：nuspec 的 net9.0 / net9.0-android35.0 / net9.0-ios18.0 / net9.0-maccatalyst18.0 / net9.0-windows10.0.26100 组仍全部钉 `Uno.WinUI 5.5.87`（每包 4 处命中）；lib 只有 net7/net8/net9 目标，**无 net10.0**。
- net8.0-windows / net9.0-windows 组改用 `Microsoft.WindowsAppSDK.WinUI 1.8.260204000`（非 Uno）。
- release notes 里有 "Upgrade to .NET 10, runner images windows-2025"（PR #885），但那是 WASDK 侧 CI/构建，与 Uno 无关；无 Uno 7 条目。
- PR 状态仍 open：#908 "Adopt Uno.Sdk tooling on Uno Platform 7.0"（Windows，更新于 2026-12-03）、#325 "Migrate to Uno.Sdk and Uno Platform 7.0"（Tooling-Windows-Submodule，更新于 2026-12-01）。
- 结论：Uno 7 仍被阻塞；8.3.261203 可在 Uno 6.x 下尝试升级，但仍不解决 CS0012。

## 复检要点（下次直接照做）
- api.nuget.org 在本机会 301 到 nuget.azure.cn，curl 必须加 `-L`。
- 判定顺序：看 lib 有无 net10.0 → 有则大概率支持；否则读 nuspec net9.0 组的 Uno.WinUI 版本，>= 7.0 才算支持。
