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
