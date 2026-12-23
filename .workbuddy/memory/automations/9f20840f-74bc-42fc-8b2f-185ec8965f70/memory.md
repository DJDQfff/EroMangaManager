# 自动化：Uno AppxManifest 循环依赖 bug 跟踪（每周一 09:00）

## 2026-12-10（补跑）
- 讨论 unoplatform/uno#26649 仍 Open，无上游修复结论；uno.resizetizer#338 仍 Open（triage/untriaged）。
- 最新 stable Uno.Resizetizer 2.0.1（2026-11）与最新 preview 2.1.0-dev.5 均实测仍报 MSB4006。
- 结论：未修复，保持现状（Desktop.csproj 不声明 AppxManifest）。未修改仓库文件。

## 2026-12-21
- 讨论 unoplatform/uno#26649 仍为 Unanswered（最新回复 2026-11-27，无新进展/修复结论）；uno.resizetizer#338 仍 Open；无相关修复 PR。
- uno.resizetizer main 分支 HEAD 仍是 3ed33f83（2026-11-10）；解包核对 2.0.1 与 2.1.0-dev.5 的 targets：UnoGeneratePackageAppxManifestBeforeTargets 仍复用含 UnoResizetizeCollectItems 的 DependsOn 列表，bug 仍在。
- 结论：仍未修复，保持现状。未修改仓库文件。
