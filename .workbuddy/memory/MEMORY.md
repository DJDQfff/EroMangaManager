# 项目长期记忆

- 用户偏好：这台电脑仅通过 AI 客户端开发，不安装 Visual Studio 等 IDE；C# 工具链保持 CLI 化、用户级安装（本机无管理员权限）。
- 语言版本统一在根 `Directory.Build.props` 里设 `LangVersion=latest`（不放 Directory.Packages.props，那个只被 NuGet 读取）。
- `Manga` 是 **closed 基类**，只有 `FolderManga`（文件夹）和 `ArchiveManga`（压缩包，不叫 ZipManga 因为覆盖 zip/7z/rar/cbz）两个派生类。
  - 判断类型用模式匹配，不写 default（漏分支会报 CS8509）。
  - `Extension` 只用于拼路径和显示，不要再拿它判断类型。
  - `closed` 在 net10.0 需要 `Core/IsClosedTypeAttribute.cs` 这个 polyfill；target net11+ 时该文件自动不编译。
  - JSON 跨进程用 `[JsonDerivedType]`（"folder"/"archive"），FilePath/Extension 都不序列化。
- `BracketBasedStringParser.Split` 是单遍扫描，一次同时产出 Outside/Inside；别再用 Get_OutsideContent + Get_InsideContent 各跑一遍。
- 压缩包条目名编码：唯一真相是 `ArchiveManga.EntryNameEncoding`（`Encoding?`，null=不覆盖，懒探测一次后缓存；赋 null = 回到自动探测）。
  - 探测在 `Core/Services/ArchiveEncodingDetector.cs`（原 ZipEncodingDetector 已删）：严格 UTF-8 全过 → null；否则在 GBK(936)/Shift_JIS(932) 里按“能否严格解码 + 假名数量”挑。7z / RAR-Unicode 名字不走自定义解码器，自然返回 null。
  - 打开压缩包一律用 `ArchiveManga.OpenArchive()` / `OpenArchive(Stream)`，不要自己 `new ReaderOptions` 或直接 `ArchiveFactory.OpenArchive(manga.FilePath)`，否则编码/格式差异会漏。
  - 该属性 `[JsonIgnore]`：远端没有 FilePath，无从探测。
- 加载性能基准工程在 `D:\tmp\MangaBench`（ProjectReference 到 Core）。
- XAML 资源 key 统一 PascalCase（两个 `ValueConverters.xaml` 都是），调用处大小写必须一致，否则 StaticResource 静默找不到。
- `ms-appx:///` 相对「正在运行的宿主头」解析；Uno 的 svg 必须放 `Assets/Svg/`（Resizetizer 只处理该目录），文件名全小写。
- WinApp（WinUI3 旧工程）已于 2026-12-08 删除，内容全在 Desktop + UnoLibrary；只剩 Desktop、Client 两个头。
- 已知 Uno bug（discussion #26649）：csproj 里只要有 `<AppxManifest Include>` 项，`net10.0-desktop` 头就报 MSB4006
  循环依赖（UnoGeneratePackageAppxManifest ↔ UnoResizetizeCollectItems）。所以 Desktop 暂不声明 AppxManifest，
  `Package.Debug.appxmanifest` 不参与打包。绕过：给该 ItemGroup 加
  `Condition="'$([MSBuild]::GetTargetPlatformIdentifier($(TargetFramework)))' == 'windows'"`。已建每周一 09:00 的自动化跟踪上游修复。
