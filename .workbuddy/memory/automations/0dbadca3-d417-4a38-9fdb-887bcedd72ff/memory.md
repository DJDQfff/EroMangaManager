# CommunityToolkit.WinUI 对 Uno 7 支持检查 — 执行记录

## 2026-12-08
- 状态：**有重大变化（迁移 PR 已合并），但尚无支持 Uno 7 的 NuGet 包**
- 新稳定版 8.3.261203（发布 2026-12-04T19:07Z），nuspec 仍钉 Uno.WinUI 5.5.87，lib 无 net10.0 → 不支持 Uno 7。
- GitHub：CommunityToolkit/Windows#916「Update Uno Platform to 7.0」已于 2026-12-07T19:00Z **merged**；#908 被关闭（superseded by 916）。Tooling-Windows-Submodule#332 已于 2026-12-07T18:38Z merged（#325 关闭）。
- main 分支现状：global.json .NET SDK 10.0.402；tooling props `CommonUnoPackageVersion=7.0.65`；Uno.Sdk 7.0.22；Behaviors 3.0.3→4.0.1。
- 本地项目核对：Directory.Packages.props L5-8 四个 CommunityToolkit.WinUI.* 仍为 8.2.251219；无 Uno.Microsoft.Xaml.Behaviors 直接引用；MangasGridView.xaml.cs L91 已是注释（MenuFlyout 不再用 DataContext，改走 Target），该阻塞项已解决。
- 待办：等下一版（8.3.2612xx 之后）发布后，把 L5-8 升到该版本 + Uno.Sdk 7.0.22 再验证。

## 2026-12-10
- 状态：**仍未支持 Uno 7**（有新版本，但依赖未变）
- 新稳定版 8.3.261208（NuGet 2026-12-09T01:10Z，GitHub release 01:31Z）。七个包全部同版本。
- Primitives 与 Extensions 的 nuspec 中 net9.0 等四个 Uno 依赖组仍 `Uno.WinUI 5.5.87`；lib 无 net10.0（仅 net7/net8/net9）。
- 8.3.261208 release notes 只含 #927（Deprecate Surface Dial extensions）、#926（Restore 19041 WinAppSDK TFMs），无 Uno 7 条目。
  → 该 release 分支 rel/8.3.261208 是合并 #916 之前的旧线 cherry-pick，Uno 7 迁移只在 main。
- GitHub：Windows#916 merged 2026-12-07T19:00Z 保持 merged；#908 / Tooling#325 仍 closed-not-merged；Tooling#332 merged。
- 本地项目未改动：Directory.Packages.props L5-8 仍 8.2.251219；全项目无 Xaml.Behaviors 引用（Behaviors 4.x 阻塞项不存在）。
- 关注点：8.3.261208 弃用 Surface Dial 后，CS0012 中 RadialControllerMenuKnownIcon 一支的来源已被移除，CoreDispatcher 仍依赖 Uno.dll。

## 2026-12-13
- 状态：**无变化，仍不支持 Uno 7**
- 七个包 NuGet 最新版仍为 8.3.261208（Primitives 共 16 个版本，无新增）；复检 nuspec：仅 net8.0-windows / net9.0* 依赖组，Uno.WinUI 仍 5.5.87；lib 仍无 net10.0（仅 net7/net8/net9 系列）。
- GitHub releases 最新仍 8.3.261208（2026-12-09T01:31Z）；#916 merged / #908 closed-not-merged / Tooling#332 merged / Tooling#325 closed-not-merged，均无变化。
- 未修改任何项目文件。

## 2026-12-21
- 状态：**无变化，仍不支持 Uno 7**
- 七个包 NuGet 最新版仍为 8.3.261208（列表末尾无新增）；GitHub releases 最新仍 8.3.261208（2026-12-09T01:31Z）；#916 / Tooling#332 仍 merged，#908 / Tooling#325 仍 closed-not-merged。
- 未修改任何项目文件。
