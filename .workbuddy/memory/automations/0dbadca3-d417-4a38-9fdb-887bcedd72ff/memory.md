# CommunityToolkit.WinUI 对 Uno 7 支持检查 — 执行记录

## 2026-12-08
- 状态：**有重大变化（迁移 PR 已合并），但尚无支持 Uno 7 的 NuGet 包**
- 新稳定版 8.3.261203（发布 2026-12-04T19:07Z），nuspec 仍钉 Uno.WinUI 5.5.87，lib 无 net10.0 → 不支持 Uno 7。
- GitHub：CommunityToolkit/Windows#916「Update Uno Platform to 7.0」已于 2026-12-07T19:00Z **merged**；#908 被关闭（superseded by 916）。Tooling-Windows-Submodule#332 已于 2026-12-07T18:38Z merged（#325 关闭）。
- main 分支现状：global.json .NET SDK 10.0.402；tooling props `CommonUnoPackageVersion=7.0.65`；Uno.Sdk 7.0.22；Behaviors 3.0.3→4.0.1。
- 本地项目核对：Directory.Packages.props L5-8 四个 CommunityToolkit.WinUI.* 仍为 8.2.251219；无 Uno.Microsoft.Xaml.Behaviors 直接引用；MangasGridView.xaml.cs L91 已是注释（MenuFlyout 不再用 DataContext，改走 Target），该阻塞项已解决。
- 待办：等下一版（8.3.2612xx 之后）发布后，把 L5-8 升到该版本 + Uno.Sdk 7.0.22 再验证。
