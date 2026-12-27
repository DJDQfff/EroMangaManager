using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Core.DTOs;
using Core.Models;
using Core.Services;
using Core.ViewModels;

namespace Server;

public class ASPNETCoreServer(
    SearchFilterViewModelFactory filterFactory,
    ObservableCollectionVM collectionVM,
    MangaIO mangaIO
) : IDisposable
{
    /// <summary>
    /// 放在 HttpContext.Items 里，标记“这次请求已经用 manga 卡片记过日志了”，
    /// 中间件看到就不再输出一条带 guid 的文本日志。
    /// </summary>
    private const string MangaLoggedKey = "MangaLogged";

    private Task? _serverTask;

    /// <summary>宿主实例：停止时要用它走 Kestrel 的正常收尾（ApplicationStopping → 停止监听 → 释放端口）</summary>
    private WebApplication? _app;
    private readonly HashSet<string> _loggedMangaGuids = [];
    private readonly Lock _logLock = new();

    /// <summary>guid 查找表，跟随 collectionVM 的内存集合自动重建</summary>
    private readonly MangaGuidIndex _guidIndex = new(collectionVM);

    // ───────── 展示属性 ─────────
    public string Ip { get; private set; } = GetLocalIP();
    public int Port { get; set; } = 12965; // 默认值，启动后可由实际值覆盖

    public string FullAddress => $"http://{Ip}:{Port}";
    public bool IsRunning => _serverTask?.Status == TaskStatus.Running;

    // ───────── 事件 ─────────
    public event Func<Manga, Task<bool>> EventDeleteMang = null!;
    public event Func<Manga, Task> CallCoverSetterSingleWork = null!;

    /// <summary>
    /// 只加载展示信息（文件大小、章节、图片数），不碰封面。列表接口返回前必须走这条，
    /// 否则客户端拿到的是全 0 的卡片（封面由 <see cref="CallCoverSetterSingleWork"/> 后台预热）。
    /// </summary>
    public event Func<Manga, Task> CallMangaInfoLoad = null!;

    // ───────── 封面后台预热 ─────────
    /// <summary>预热并发上限：与原来的并行预热一致，别把宿主线程队列和磁盘同时压满</summary>
    private const int CoverPrewarmConcurrency = 4;

    /// <summary>预热队列容量：满了就丢，不阻塞请求线程，也不会无限堆积</summary>
    private const int CoverPrewarmQueueCapacity = 256;

    /// <summary>
    /// 正在生成封面的本子（guid → 生成任务）。请求与后台预热共用这一张表，保证同一本子单飞。
    /// </summary>
    private readonly Dictionary<string, Task> _coverTasks = [];
    private readonly Lock _coverLock = new();

    /// <summary>已进预热队列、还没处理完的 guid，避免翻页时同一个本子反复排队</summary>
    private readonly ConcurrentDictionary<string, byte> _prewarmPending = new(StringComparer.Ordinal);

    /// <summary>预热队列与停止信号；服务未运行时为 null，预热请求直接丢弃</summary>
    private Channel<Manga>? _prewarmChannel;
    private CancellationTokenSource? _prewarmCts;

    // ───────── 日志 ─────────
    /// <summary>
    /// 日志流：元素要么是 <see cref="Manga"/>（已发往客户端的本子），
    /// 要么是 <see cref="LogEntry"/>（连接、接口调用等文字信息）。
    /// </summary>
    public ObservableCollection<object> Logs { get; } = [];

    /// <summary>新增一条日志，元素类型见 <see cref="Logs"/></summary>
    public event Action<object> AddLog = null!;

    public void ClearLogs()
    {
        lock (_logLock)
            _loggedMangaGuids.Clear();
        Logs.Clear();
    }

    /// <summary>
    /// 记录一个已经发出去的 manga。同一个本子只记一次，避免封面/重试请求刷屏。
    /// </summary>
    private void LogManga(HttpContext context, Manga manga)
    {
        // 本次请求由这张 manga 卡片代表，中间件不必再补一条文本日志
        context.Items[MangaLoggedKey] = true;

        lock (_logLock)
        {
            if (!_loggedMangaGuids.Add(manga.Guid))
                return;
        }
        AddLog?.Invoke(manga);
    }

    /// <summary>
    /// 获取本机在局域网中的 IPv4 地址。
    /// </summary>
    /// <remarks>
    /// 优先用 UDP socket「连接」一个外部地址，让内核按路由表选出默认出口网卡的源地址
    /// （UDP 的 Connect 不会真的发包）。这样在 Windows 上不会取到 Hyper-V/VMware 的虚拟网卡，
    /// 在 Linux 上也不会取到 127.0.0.1。
    /// 没有默认路由时（离线、纯内网）退化为枚举网卡：跳过环回/隧道/虚拟网卡与 169.254 地址。
    /// </remarks>
    private static string GetLocalIP()
    {
        try
        {
            using var socket = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Dgram,
                ProtocolType.Udp
            );
            socket.Connect(new IPEndPoint(IPAddress.Parse("8.8.8.8"), 65530));

            if (
                socket.LocalEndPoint is IPEndPoint { Address: var address }
                && !IPAddress.IsLoopback(address)
            )
                return address.ToString();
        }
        catch (SocketException) { }
        catch (PlatformNotSupportedException) { }

        return GetFallbackLocalIP();
    }

    /// <summary>
    /// 兜底：按网卡类型优先级（有线 &gt; 无线 &gt; 其他）挑一个局域网 IPv4 地址，跳过虚拟网卡。
    /// </summary>
    private static string GetFallbackLocalIP()
    {
        try
        {
            var candidates = new List<(int Priority, string Address)>();

            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                if (IsVirtualAdapter(ni))
                    continue;

                int priority = ni.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Ethernet => 0,
                    NetworkInterfaceType.Wireless80211 => 1,
                    _ => 2,
                };

                foreach (var unicast in ni.GetIPProperties().UnicastAddresses)
                {
                    var ip = unicast.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip))
                        continue;
                    if (IsApipa(ip)) // 169.254.x.x：DHCP 失败，客户端访问不到
                        continue;

                    candidates.Add((priority, ip.ToString()));
                }
            }

            return candidates.Count == 0
                ? IPAddress.Loopback.ToString()
                : candidates.OrderBy(x => x.Priority).Select(x => x.Address).First();
        }
        catch (NetworkInformationException)
        {
            return IPAddress.Loopback.ToString();
        }
    }

    /// <summary>名字/描述里带这些关键词的网卡（Hyper-V、VMware、Docker、各类 VPN 等）不作为对外地址</summary>
    private static readonly string[] VirtualAdapterKeywords =
    [
        "virtual",
        "vethernet",
        "vmware",
        "vmnet",
        "virtualbox",
        "vbox",
        "hyper-v",
        "docker",
        "wsl",
        "tailscale",
        "zerotier",
        "wireguard",
        "openvpn",
        "hamachi",
        "loopback",
    ];

    private static bool IsVirtualAdapter(NetworkInterface ni) =>
        VirtualAdapterKeywords.Any(keyword =>
            ni.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || ni.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        );

    private static bool IsApipa(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254;
    }

    public void ValidatePort(int expectedPort = 12965)
    {
        if (Port != expectedPort)
            throw new InvalidOperationException(
                $"端口不匹配！实际端口：{Port}，预设端口：{expectedPort}"
            );
    }

    public async Task DeleteManga(Manga manga) => await mangaIO.Delete(manga);

    public void RemoveManga(Manga manga) => collectionVM.RemoveManga(manga);

    public async Task StartServer()
    {
        if (IsRunning)
            return;

        // Ip 在构造时算过一次；启动时重算，避免 DI 初始化之后网络才就绪/切换了网络
        Ip = GetLocalIP();

        var builder = WebApplication.CreateBuilder();

        // 添加这行代码，允许同步 IO，downloads中使用的是同步方法
        builder.WebHost.ConfigureKestrel(options => { options.AllowSynchronousIO = true; });
        //  注册 CORS 服务
        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy
                    .AllowAnyOrigin() // 允许 WebAssembly 的地址
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            });
        });

        // ... 构建 app

        var app = builder.Build();

        //  启用 CORS 中间件
        app.UseCors();

        // linux：sudo ufw allow from 192.168.0.0/24 to any port 12965 proto tcp
        app.Urls.Add($"http://*:{Port}");
        MapHttpMethod(app);
        StartCoverPrewarm(app);

        _serverTask = app.RunAsync();
        _app = app;
    }

    /// <summary>
    /// 优雅停止内置服务：Kestrel 不再接受新连接，等在途请求收尾，
    /// 然后触发 ApplicationStopping（封面预热收尾）并释放端口，日志里能看到正常的停止记录。
    /// </summary>
    /// <param name="timeout">
    /// 停止超时；到点仍没停完就继续往下走（调用方随后会结束进程），避免退出被卡住。
    /// </param>
    public async Task StopAsync(TimeSpan? timeout = null)
    {
        // 先摘掉引用：重复调用/并发调用时只有第一个能拿到实例
        var app = Interlocked.Exchange(ref _app, null);
        var runTask = Interlocked.Exchange(ref _serverTask, null);

        if (app is null && runTask is null)
            return;

        try
        {
            if (app is not null)
                await app.StopAsync(timeout ?? TimeSpan.FromSeconds(3));
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[Server] 停止服务超时或失败：{e.Message}");
        }
        finally
        {
            // RunAsync 在宿主停止后完成，等它收尾（日志刷出）再释放实例
            if (runTask is not null)
            {
                try
                {
                    await runTask;
                }
                catch (Exception e)
                {
                    Debug.WriteLine($"[Server] 服务运行任务结束异常：{e.Message}");
                }
            }

            if (app is not null)
            {
                try
                {
                    await app.DisposeAsync();
                }
                catch (Exception e)
                {
                    Debug.WriteLine($"[Server] 释放服务实例失败：{e.Message}");
                }
            }
        }
    }

    /// <summary>
    /// 兜底释放：正常退出流程会先 await <see cref="StopAsync"/>，
    /// 这里只保证容器销毁服务时端口和宿主不会漏掉。
    /// 同步释放（不阻塞等 Kestrel 收尾），避免在 UI 线程上阻塞导致死锁。
    /// </summary>
    public void Dispose()
    {
        var app = Interlocked.Exchange(ref _app, null);
        Interlocked.Exchange(ref _serverTask, null);

        if (app is null)
            return;

        try
        {
            ((IDisposable)app).Dispose();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[Server] Dispose 释放服务实例失败：{e.Message}");
        }
    }

    /// <summary>
    /// 把文件夹形态的本子边读边打包成 zip，直接写进响应流。
    /// </summary>
    /// <remarks>
    /// 不能再用 SharpCompress 的 AddAllFromDirectory + SaveTo：那套写法要先把目录里所有文件
    /// 枚举、打开完才写出第一个字节。文件数多的本子首字节要等好几秒，客户端那边看起来就是
    /// “点了没反应”（请求超时后连网速都不动），而且会同时占用上千个文件句柄。
    /// 这里先 flush 响应头，再逐个文件异步写入，首字节立刻返回，内存/句柄占用也与文件数无关。
    /// </remarks>
    private static async Task<IResult> SendFolderAsZipAsync(FolderManga folder, HttpContext context)
    {
        if (!Directory.Exists(folder.FilePath))
            return Results.NotFound();

        // 只枚举路径（不打开文件），几千个文件也只是毫秒级；排序保证包内顺序稳定
        var files = Directory
            .EnumerateFiles(
                folder.FilePath,
                "*.*",
                new EnumerationOptions { RecurseSubdirectories = true }
            )
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        //context.Response.ContentLength = folder.FileSize;
        context.Response.ContentType = "application/zip";
        context.Response.Headers["X-Estimated-Size"] = folder.FileSize.ToString();
        // 先把响应头发出去：客户端立刻收到响应，不会因为等首字节而超时
        await context.Response.StartAsync(context.RequestAborted);

        var token = context.RequestAborted;
        // CompressionLevel.NoCompression：图片本身已压缩，再压只是白耗 CPU
        using (var zip = new ZipArchive(context.Response.Body, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();

                // 保留子目录结构，避免不同章节里的同名文件互相覆盖
                var entryName = Path.GetRelativePath(folder.FilePath, file).Replace('\\', '/');
                var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression);

                await using var entryStream = entry.Open();
                await using var fileStream = new FileStream(
                    file,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    81920,
                    useAsync: true
                );
                await fileStream.CopyToAsync(entryStream, 81920, token);
            }
        }

        // 结束响应
        await context.Response.CompleteAsync();
        return Results.Empty;
    }

    /// <summary>
    /// 从 source 中随机抽取不重复的 take 个元素。
    /// </summary>
    private static List<Manga> PickRandom(IReadOnlyList<Manga> source, int take)
    {
        take = Math.Min(take, source.Count);
        if (take <= 0)
            return [];

        // 取得多（或全取）时整体打乱再截断，避免 HashSet 采样在 take≈count 时反复重试
        if (take * 2 >= source.Count)
        {
            var all = source.ToList();
            Random.Shared.Shuffle(CollectionsMarshal.AsSpan(all));
            return all.GetRange(0, take);
        }

        var picked = new HashSet<int>(take);
        while (picked.Count < take)
            picked.Add(Random.Shared.Next(source.Count));

        return picked.Select(i => source[i]).ToList();
    }

    /// <summary>
    /// 返回列表前补齐展示信息（大小/章节/图片数）。
    /// </summary>
    /// <remarks>
    /// 只做文件与压缩包条目的统计，不生成封面，所以比封面预热便宜得多；
    /// 并发上限与预热一致，避免一次请求把磁盘打满。
    /// </remarks>
    private async Task LoadMangaInfosAsync(IReadOnlyList<Manga> mangas)
    {
        var loader = CallMangaInfoLoad;
        if (mangas.Count == 0 || loader is null)
            return;

        await Parallel.ForEachAsync(
            mangas,
            new ParallelOptions { MaxDegreeOfParallelism = CoverPrewarmConcurrency },
            async (manga, _) => await loader.Invoke(manga)
        );
    }

    /// <summary>
    /// 确保某个本子的封面已生成。同一个本子同时只跑一份生成任务：
    /// 后台预热正在生成时又来了 <c>/covers/file</c>，后来者直接等同一份任务，不会并发生成同一个封面文件。
    /// </summary>
    private Task EnsureCoverAsync(Manga manga)
    {
        lock (_coverLock)
        {
            if (_coverTasks.TryGetValue(manga.Guid, out var running))
                return running;

            var task = CallCoverSetterSingleWork.Invoke(manga);
            _coverTasks[manga.Guid] = task;

            // 完成后立刻摘表：表项只覆盖“生成中”这段窗口，不会随本子数量增长
            _ = task.ContinueWith(
                completed =>
                {
                    _ = completed.Exception; // 标记已观察：后台预热失败不该变成未处理异常
                    lock (_coverLock)
                        _coverTasks.Remove(manga.Guid);
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );

            return task;
        }
    }

    /// <summary>
    /// 把一批本子放进后台预热队列，调用方立即返回。
    /// </summary>
    /// <remarks>
    /// 队列有界：满了直接丢弃（封面仍可由 <c>/covers/file</c> 按需生成），
    /// 并去重同一本子，避免客户端连续翻页时任务无限堆积。
    /// </remarks>
    private void QueueCoverPrewarm(IReadOnlyList<Manga> mangas)
    {
        var channel = _prewarmChannel;
        if (channel is null || mangas.Count == 0 || CallCoverSetterSingleWork is null)
            return;

        foreach (var manga in mangas)
        {
            if (!_prewarmPending.TryAdd(manga.Guid, 0))
                continue;

            if (!channel.Writer.TryWrite(manga))
                _prewarmPending.TryRemove(manga.Guid, out _);
        }
    }

    /// <summary>
    /// 启动固定数量的预热工作线程，随服务一起停止。
    /// </summary>
    private void StartCoverPrewarm(WebApplication app)
    {
        _prewarmCts = new CancellationTokenSource();
        _prewarmChannel = Channel.CreateBounded<Manga>(
            new BoundedChannelOptions(CoverPrewarmQueueCapacity)
            {
                SingleReader = false,
                SingleWriter = false,
                // 满了让 TryWrite 返回 false，绝不让请求线程等队列
                FullMode = BoundedChannelFullMode.Wait,
            }
        );

        var reader = _prewarmChannel.Reader;
        var token = _prewarmCts.Token;
        for (var i = 0; i < CoverPrewarmConcurrency; i++)
            _ = RunCoverPrewarmWorkerAsync(reader, token);

        // 服务停止（应用退出/宿主关闭）时收尾，不会留下孤立的预热任务
        app.Lifetime.ApplicationStopping.Register(StopCoverPrewarm);
    }

    private async Task RunCoverPrewarmWorkerAsync(ChannelReader<Manga> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var manga in reader.ReadAllAsync(ct))
            {
                try
                {
                    await EnsureCoverAsync(manga);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"封面预热失败 {manga.Guid}：{ex.Message}");
                }
                finally
                {
                    _prewarmPending.TryRemove(manga.Guid, out _);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 服务已停止：丢掉剩下的预热请求，进行中的那本生成完就退出
        }
    }

    /// <summary>
    /// 停止预热：不再接新请求，队列里的直接丢弃。
    /// </summary>
    /// <remarks>
    /// 委托没有取消参数，正在生成的那一本无法中断，跑完当前这本工作线程就退出。
    /// </remarks>
    private void StopCoverPrewarm()
    {
        var channel = _prewarmChannel;
        var cts = _prewarmCts;
        _prewarmChannel = null;
        _prewarmCts = null;

        channel?.Writer.TryComplete();
        cts?.Cancel();
        _prewarmPending.Clear();
    }

    private void MapHttpMethod(WebApplication app)
    {
        //中间件：记录日志
        app.Use(async (context, next) =>
            {
                var start = DateTime.Now;
                var method = context.Request.Method;
                var path = context.Request.Path;
                var clientIp = context.Connection.RemoteIpAddress;

                await next();

                // 这次请求是关于某个 manga 的（封面/下载/列表），界面已经用 manga 卡片记过了，
                // 不再补一条只有 guid 的文本日志，否则日志里全是 guid。
                if (context.Items.ContainsKey(MangaLoggedKey))
                    return;

                var elapsed = DateTime.Now - start;
                var statusCode = context.Response.StatusCode;

                var entry = new LogEntry
                {
                    Time = DateTime.Now,
                    Level = "INFO",
                    IPAddress = clientIp!,
                    StatusCode = statusCode,
                    Method = method,
                    Path = path,
                    ElapsedTime = elapsed,
                };
                AddLog?.Invoke(entry);
            }
        );

        app.MapGet("/api/health", () => Results.Ok());
        app.MapGet("/tags", () => Results.Ok(collectionVM.AllTags));

        app.MapGet(
            "/folders/basicinfo",
            () => Results.Ok(collectionVM.MangasGroups.Select(x => new MangasGroupDTO(x)))
        );

        app.MapGet(
            "/folders/{guid}",
            (string guid) =>
            {
                var folder = _guidIndex.FindGroup(guid);
                return folder != null ? Results.Ok(new MangasGroupDTO(folder)) : Results.NotFound();
            }
        );
        app.MapGet(
            "/folders/{guid}/count",
            (string guid) =>
            {
                var group = _guidIndex.FindGroup(guid);
                return group is null ? Results.NotFound() : Results.Ok(group.Count);
            }
        );
        _ = app.MapGet(
            "/folders/{guid}/{index}/{amount}",
            async (string guid, int index, int amount, HttpContext context) =>
            {
                var group = _guidIndex.FindGroup(guid);
                if (group is null)
                    return Results.NotFound();

                var mangas = group.Mangas.Skip(index).Take(amount).ToList();
                // 这些就是要发给客户端的本子，先在日志里以卡片形式列出来
                foreach (var manga in mangas)
                    LogManga(context, manga);

                // 大小/章节/图片数必须在序列化前补齐，否则客户端卡片永远显示 0
                await LoadMangaInfosAsync(mangas);

                // 封面交给后台预热，列表立刻返回；客户端随后请求 /covers/file 一般已命中文件
                QueueCoverPrewarm(mangas);
                return Results.Ok(mangas);
            }
        );
        _ = app.MapGet(
            "/folders/{guid}/random/{amount}",
            async (string guid, int amount, HttpContext context) =>
            {
                var group = _guidIndex.FindGroup(guid);
                if (group is null)
                    return Results.NotFound();

                // 拷一份快照：抽样、Count 都基于同一份数据，避免刷新/删除时下标错位
                var snapshot = group.Mangas.ToList();
                var mangas = PickRandom(snapshot, Math.Clamp(amount, 1, 50));

                // 这些就是要发给客户端的本子，先在日志里以卡片形式列出来
                foreach (var manga in mangas)
                    LogManga(context, manga);

                await LoadMangaInfosAsync(mangas);
                QueueCoverPrewarm(mangas);
                return Results.Ok(
                    new RandomMangasDTO
                    {
                        Guid = guid,
                        Count = snapshot.Count,
                        Mangas = mangas,
                    }
                );
            }
        );

        app.MapGet("/mangas", () => Results.Ok(collectionVM.MangaList));

        app.MapGet(
            "/mangas/{guid}",
            (string guid, HttpContext context) =>
            {
                var manga = _guidIndex.FindManga(guid);
                if (manga is null)
                    return Results.NotFound();

                LogManga(context, manga);
                return Results.Ok(manga);
            }
        );
        app.MapGet(
            "/mangas/with_tag/{tag}",
            async (string tag, HttpContext context, CancellationToken ct) =>
            {
                // 每次请求建一个（源是实时 Func，轻量）
                var searchViewModel = filterFactory.CreateForGlobal();
                // 1. 直接调用异步流式方法，并将 CancellationToken 传递进去
                var mangasStream = searchViewModel.FilterMangasAsync(null, [tag], ct);

                // 定义一个异步迭代器，逐个处理并返回
                async IAsyncEnumerable<Manga> StreamMangas(
                    [System.Runtime.CompilerServices.EnumeratorCancellation]
                    CancellationToken ct = default
                )
                {
                    await foreach (var manga in mangasStream)
                        // 1. 触发委托处理单个 manga (假设委托内部已更新 manga 的属性)
                        // 如果委托支持单条处理，建议传入 [manga]
                        if (manga != null)
                        {
                            await EnsureCoverAsync(manga);
                            // 边发边记：这条已经发给客户端了
                            LogManga(context, manga);
                            // 2. 立即返回当前处理好的 manga
                            yield return manga;
                        }
                }

                return Results.Ok(StreamMangas(ct));
            }
        );
        app.MapGet(
            "downloads/{guid}",
            async (string guid, HttpContext context) =>
            {
                var manga = _guidIndex.FindManga(guid);
                if (manga is not null)
                    LogManga(context, manga);

                switch (manga)
                {
                    case FolderManga folder:
                        return await SendFolderAsZipAsync(folder, context);

                    case ArchiveManga archiveManga:
                        return Results.File(archiveManga.FilePath);

                    default:
                        return Results.NotFound();
                }
            }
        );

        #region 另一种传输方式，有问题，会中断连接

        //有问题，会中断连接
        //       app.MapGet("/downloads2/{guid}", async (string guid, HttpContext context) =>
        //       {
        //           var manga = viewmodel.MangaList.FirstOrDefault(x => x.Guid == guid);
        //           if(manga != null && manga is ArchiveManga)
        //           {
        //               return Results.File(manga.FilePath, contentType: "application/octet-stream", fileDownloadName: $"{manga.Guid}.zip");
        //           }

        //           //MemoryStream stream = new();
        //           //Stream outputStream = context.Response.Body;

        //                   // 1. 获取文件夹路径
        //                   var directoryPath = manga.FilePath;
        //                   if (!Directory.Exists(directoryPath)) return Results.NotFound();

        //           // 2. 获取所有图片文件 (支持常见格式，按需添加)
        //           var files = Directory.GetFiles(directoryPath, "*", new EnumerationOptions() { RecurseSubdirectories = true })
        //                                //.Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
        //                                //            f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
        //                                //            f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
        //                                .OrderBy(f => f) // 建议排序，保证压缩包内顺序一致
        //   .ToList();
        //                  // 3. 设置响应头
        //                   context.Response.ContentType = "application/zip";
        //           context.Response.ContentLength = manga.FileSize;

        //           context.Response.Headers.Append("Content-Disposition", $"attachment; filename=\"{manga.Guid}.zip\"");
        //                   // 4. 创建 ZipArchive (直接写入 Response.Body)
        //                   // 注意：这里不需要 using，因为当方法结束时，ASP.NET Core 会自动关闭 Response.Body
        //                   using (var archive = new ZipArchive(context.Response.Body, ZipArchiveMode.Create, leaveOpen: true))
        //                   {
        //                       foreach (var filePath in files)
        //                       {
        //                           // 5. 为每个文件创建一个 Zip 条目
        //                           // 这里使用 Path.GetFileName 确保压缩包里没有绝对路径
        //                           var entry = archive.CreateEntry(Path.GetFileName(filePath), CompressionLevel.NoCompression);

        //                           // 6. 打开源文件的读取流 (File.OpenRead 是异步友好的)
        //                           using (var fileStream = File.OpenRead(filePath))
        //                           {
        //                               // 7. 打开 Zip 条目的写入流
        //                               using (var entryStream = entry.Open())
        //                               {
        //                                   // 8. 核心：将文件流异步复制到 Zip 流中
        //                                   // 这一步是“流式”的关键：读一点 -> 压一点 -> 发一点
        //                                   await fileStream.CopyToAsync(entryStream);
        //                               }
        //                           }
        //                       }
        //                   }
        //           context.Response.Body.Position = 0;
        //                   // 结束响应
        //                   //await context.Response.CompleteAsync();
        //           return Results.Empty;
        //       }
        //);

        #endregion

        //app.MapGet("/covers/all", () => Results.Ok(viewmodel.MangaList.Select(x => x.CoverUri)));
        app.MapGet(
            "/covers/file/{guid}",
            async (string guid, HttpContext httpContext) =>
            {
                var file = _guidIndex.GetManga(guid);

                LogManga(httpContext, file);
                await EnsureCoverAsync(file);
                var cover = file?.CoverUri;

                return File.Exists(cover) ? Results.File(cover) : Results.NotFound();
            }
        );
        app.MapGet(
            "/covers/base64/{guid}",
            async (string guid, HttpContext context) =>
            {
                var file = _guidIndex.GetManga(guid);
                LogManga(context, file);
                await EnsureCoverAsync(file);
                var cover = file?.CoverUri;
                if (cover is null || !File.Exists(cover))
                    return Results.NotFound();
                var bytes = await File.ReadAllBytesAsync(cover);
                // 直接返回 byte[]，让 ASP.NET Core 自动处理 Base64 序列化
                return Results.Ok(bytes);
            }
        );
        app.MapDelete(
            "/mangas/{guid}",
            async (string guid) =>
            {
                var manga = _guidIndex.FindManga(guid);
                if (manga is null)
                    return Results.NotFound();

                if (EventDeleteMang is null)
                    return Results.StatusCode(500);

                try
                {
                    var success = await EventDeleteMang.Invoke(manga);
                    return success ? Results.Ok() : Results.StatusCode(500);
                }
                catch
                {
                    return Results.StatusCode(500);
                }
            }
        );
    }
}