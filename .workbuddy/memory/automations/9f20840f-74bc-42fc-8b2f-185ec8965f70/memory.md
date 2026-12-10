# 自动化：Uno AppxManifest 循环依赖 bug 跟踪（每周一 09:00）

## 2026-12-10（补跑）
- 讨论 unoplatform/uno#26649 仍 Open，无上游修复结论；uno.resizetizer#338 仍 Open（triage/untriaged）。
- 最新 stable Uno.Resizetizer 2.0.1（2026-11）与最新 preview 2.1.0-dev.5 均实测仍报 MSB4006。
- 结论：未修复，保持现状（Desktop.csproj 不声明 AppxManifest）。未修改仓库文件。
