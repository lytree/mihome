#!/usr/bin/env dotnet
#:sdk Cake.Sdk@6.3.0

// 仓库唯一的构建入口（file-based app，单文件、无 csproj）。
// 本地与 CI 走同一套 target，步骤与 .github/workflows 一一对应：
//   Restore → Build → Test →（Windows）桌面端（含设备互联分区）→ Publish
//
// 用法（必须在仓库根目录执行，Cake 的相对路径以「进程当前目录」为基准）：
//   dotnet run build/build.cs                       # Default = Clean → Build → Test
//   dotnet run build/build.cs -- --target=Ci        # CI 构建测试作业：构建 + 测试
//   dotnet run build/build.cs -- --target=BuildDesktop
//   dotnet run build/build.cs -- --target=PublishDesktop --app-version=1.2.3
//   dotnet run build/build.cs -- --target=PublishBin --app-version=1.2.3      # 唯一运行包布局：根启动器 + bin/（dnSpy 式）
//   dotnet run build/build.cs -- --target=PublishCli --runtime=win-x64 --app-version=1.2.3
//   dotnet run build/build.cs -- --description      # 列出全部 target
//
// 只发 Windows 产物：发布链路上不产 nupkg、也不出非 Windows 的 CLI（2026-11-08）。
//
// 注意：file-based app 是 .NET 10 的特性，跑这个脚本需要 SDK 10（CI 各作业装的都是 10.0.x）。

if (!FileExists("MiHome.sln"))
{
    throw new CakeException(
        $"请在仓库根目录执行（当前：{System.Environment.CurrentDirectory}），" +
        "例：dotnet run build/build.cs -- --target=Build");
}

var target = Argument("target", "Default");
var configuration = Argument("configuration", "Release");
var runtime = Argument("runtime", "win-x64");
// 叫 app-version 而不是 version：--version 是 Cake 自己的命令行标志，会被拒绝
var appVersion = Argument("app-version", string.Empty);
// 产物目录（发布流水线用默认的 ./artifacts）
var artifacts = Argument("artifacts", "./artifacts");

var solution = "./MiHome.sln";

// net10.0-windows + XAML 编译器只在 Windows 上有，桌面端（含设备互联分区）也不在 sln 里
var windowsOnlyProjects = new Dictionary<string, string>
{
    ["BuildDesktop"] = "src/MiHome.Desktop/MiHome.Desktop.csproj",
};

// 版本号只在显式传了 --app-version 时注入，否则沿用 Directory.Build.props 的 0.3.0
string? VersionArg() => string.IsNullOrWhiteSpace(appVersion) ? null : appVersion;

ProcessArgumentBuilder WithVersion(ProcessArgumentBuilder args)
    => VersionArg() is { } v ? args.Append($"-p:Version={v}") : args;

string BinReadmeText(string version) => string.Join(Environment.NewLine, new[]
{
    $"MiHome.NET Windows 运行包（根启动器 + bin/ 布局）{version}",
    "",
    "目录说明：",
    "- mihome-desktop.exe      桌面端启动器（WinUI 3）；运行时 dll 全在 bin/ 下，",
    "                          它的内嵌应用路径已改写成 bin\\mihome-desktop.dll，",
    "                          所以 bin/ 不能改名、不能只拷 exe。",
    "- App.xbf / MainWindow.xbf / Views / Controls / Themes / Assets",
    "                          界面资源。WinUI 的 ms-appx:/// 以 exe 所在目录为基准解析，",
    "                          这些必须和 exe 放在一起，不能挪进 bin/。",
    "- bin/                    桌面端运行时：dll / deps.json / runtimeconfig.json /",
    "                          native-interconnect（互联原生运行时）",
    "",
    "根目录不提供 .cmd / .ps1 之类的中转启动脚本：双击 mihome-desktop.exe 即可运行。",
    "",
    "运行要求：",
    "- Windows 10 1809 或更高版本（x64）",
    "- .NET 10 桌面运行时",
    "- Windows App Runtime 2.6",
    "",
    "设备互联 / 妙享桌面：",
    "- 唯一依赖是「小米互联服务 HyperConnect」原生宿主 MiPcContinuity.exe：应用启动后自动探测并握手，",
    "  随包那份在 bin/native-interconnect/win32/ 下，优先于本机安装的 HyperConnect；",
    "- 找不到原生宿主时界面保持未连接并显示原因，不回退进程内演示数据。",
});

Task("Info")
    .Description("打印本次构建用到的参数")
    .Does(() =>
    {
        Information($"target        : {target}");
        Information($"configuration : {configuration}");
        Information($"runtime       : {runtime}");
        Information($"version       : {VersionArg() ?? "(Directory.Build.props 默认)"}");
        Information($"artifacts     : {artifacts}");
        Information($"windows       : {IsRunningOnWindows()}");
        Information($"working dir   : {System.Environment.CurrentDirectory}");
    });

Task("Clean")
    .Description("清理产物目录与各项目的 obj/bin")
    .Does(() =>
    {
        CleanDirectory(artifacts);
        try
        {
            DotNetClean(solution, new DotNetCleanSettings
            {
                Configuration = configuration,
                ArgumentCustomization = WithVersion,
            });
        }
        catch (Exception ex)
        {
            // 从没构建过时 dotnet clean 会退出非零，这里不算失败
            Warning($"dotnet clean 跳过：{ex.Message}");
        }
    });

Task("Restore")
    .Description("还原 MiHome.sln")
    .Does(() =>
    {
        DotNetRestore(solution, new DotNetRestoreSettings
        {
            ArgumentCustomization = WithVersion,
        });
    });

Task("Build")
    .Description("构建 MiHome.sln（Debug / Release 由 --configuration 控制）")
    .IsDependentOn("Restore")
    .Does(() =>
    {
        DotNetBuild(solution, new DotNetBuildSettings
        {
            Configuration = configuration,
            NoRestore = true,
            ArgumentCustomization = WithVersion,
        });
    });

foreach (var (taskName, project) in windowsOnlyProjects)
{
    Task(taskName)
        .Description($"构建 {project}（WinUI 3，仅 Windows）")
        .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过 WinUI 3 构建")
        .IsDependentOn("Restore")
        .Does(() =>
        {
            DotNetBuild(project, new DotNetBuildSettings
            {
                Configuration = configuration,
                ArgumentCustomization = WithVersion,
            });
        });
}

Task("BuildWindowsOnly")
    .Description("编译 WinUI 3 桌面端（设备控制 + 设备互联，仅 Windows）")
    .IsDependentOn("BuildDesktop");

Task("Test")
    .Description("跑测试（不重新编译，trx 落到产物目录）")
    .IsDependentOn("Build")
    .Does(() =>
    {
        DotNetTest(solution, new DotNetTestSettings
        {
            Configuration = configuration,
            NoBuild = true,
            ArgumentCustomization = args => WithVersion(args)
                .Append("--logger").AppendQuoted("trx;LogFileName=tests.trx")
                .Append("--results-directory").AppendQuoted(artifacts),
        });
    });

Task("PublishCli")
    .Description("发布 CLI 自包含单文件（win-x64；非 Windows 产物已移出发布范围）")
    .Does(() =>
    {
        if (runtime != "win-x64")
        {
            throw new CakeException(
                $"PublishCli 固定使用 win-x64（2026-11-08 起只发 Windows 产物），当前 --runtime={runtime}");
        }

        var output = $"{artifacts}/publish/cli";

        DotNetPublish("src/MiHome.Cli", new DotNetPublishSettings
        {
            Configuration = configuration,
            Runtime = runtime,
            SelfContained = true,
            OutputDirectory = output,
            ArgumentCustomization = args => WithVersion(args)
                .Append("-p:PublishSingleFile=true")
                .Append("-p:IncludeNativeLibrariesForSelfExtract=true"),
        });

        Information($"CLI 产物：{output}");
    });

Task("PublishDesktop")
    .Description("发布桌面端（WinUI 3，win-x64，框架依赖）")
    .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过 WinUI 3 发布")
    .Does(() =>
    {
        var output = $"{artifacts}/publish/desktop";
        DotNetPublish("src/MiHome.Desktop/MiHome.Desktop.csproj", new DotNetPublishSettings
        {
            Configuration = configuration,
            Runtime = "win-x64",
            OutputDirectory = output,
            ArgumentCustomization = args => WithVersion(args),
        });

        // 发布清单必须带 WinUI 松散资源：缺 App.xbf / 页面 xbf 时启动会在 Microsoft.UI.Xaml.dll 里 0xC000027B
        var required = new[]
        {
            "mihome-desktop.exe",
            "App.xbf",
            "MainWindow.xbf",
            "Themes/ControlBorders.xbf",
            "Views/SettingsPage.xbf",
            "MiHome.Core.dll",
            "MiHome.Interconnect.dll",
        };
        var missing = required
            .Where(file => !FileExists(System.IO.Path.Combine(output, file.Replace('/', System.IO.Path.DirectorySeparatorChar))))
            .ToArray();
        if (missing.Length > 0)
        {
            throw new CakeException(
                $"桌面端发布产物不完整，缺少：{string.Join(", ", missing)}（目录 {output}）");
        }

        Information($"桌面端产物：{output}");
    });

// ------------------------------------------------------------ 根启动器 + bin/ 布局
//
// 唯一运行包布局：PublishWindows（desktop/ 整套目录）已于 2026-11-06 移除，
// 桌面端运行包只出这一种「根启动器 + bin/」，不再维护第二套平铺布局。

// apphost 内嵌的是「与自身同目录的 <name>.dll」；把运行时挪进 bin/ 后必须改写，
// 否则双击启动会找不到 mihome-desktop.dll（0x80008083）。
//
// 改写逻辑原先放在独立脚本 build/AppHostPatcher.cs 里、由 dotnet run 起子进程调用；
// 2026-11-09 并入本文件：只是一次字节级字符串覆盖，不值得为它多启一个进程（多一次
// restore + 编译，CI 上还多一条「脚本是否还能跑」的失败路径）。
void PatchAppHost(string launcherPath, string subDirectory)
{
    const int MaxPathBytes = 1024; // apphost 应用路径预留区大小（与 SDK hostmodel 一致）

    if (!System.IO.File.Exists(launcherPath))
    {
        throw new CakeException($"找不到 apphost 文件：{launcherPath}");
    }

    // Windows apphost 带 .exe 后缀，Unix apphost 无后缀。按目标文件自身的后缀决定
    // 分隔符与 DLL 名，而不是按当前构建主机 OS —— 允许在任意平台为另一平台产物打补丁。
    var windowsLayout = launcherPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    var appDll = windowsLayout
        ? System.IO.Path.GetFileNameWithoutExtension(launcherPath) + ".dll"
        : System.IO.Path.GetFileName(launcherPath) + ".dll";
    var newPath = subDirectory.TrimEnd('/', '\\') + (windowsLayout ? '\\' : '/') + appDll;

    var originalBytes = System.Text.Encoding.UTF8.GetBytes(appDll + "\0");
    var newBytes = System.Text.Encoding.UTF8.GetBytes(newPath + "\0");

    if (newBytes.Length > MaxPathBytes)
    {
        throw new CakeException($"新路径超过 apphost 预留区（> {MaxPathBytes} 字节）：{newPath}");
    }

    var bytes = System.IO.File.ReadAllBytes(launcherPath);
    var offset = bytes.AsSpan().IndexOf(originalBytes);
    if (offset < 0)
    {
        throw new CakeException($"未找到内嵌路径 '{appDll}'（不是 .NET apphost，或已改写）：{launcherPath}");
    }

    // 新路径可能比旧路径更长：越界部分必须仍在 apphost 的零填充预留区内，
    // 否则会覆盖相邻数据、破坏可执行文件。
    var end = offset + Math.Max(originalBytes.Length, newBytes.Length);
    if (end > bytes.Length)
    {
        throw new CakeException($"新路径超出文件末尾：{newPath}");
    }

    for (var i = offset + Math.Min(originalBytes.Length, newBytes.Length); i < end; i++)
    {
        if (bytes[i] != 0)
        {
            throw new CakeException($"内嵌路径预留空间不足（偏移 {i} 处不是零填充）：{newPath}");
        }
    }

    Buffer.BlockCopy(newBytes, 0, bytes, offset, newBytes.Length);
    // 新路径比旧路径短时清空残留字符
    for (var i = offset + newBytes.Length; i < end; i++)
    {
        bytes[i] = 0;
    }

    System.IO.File.WriteAllBytes(launcherPath, bytes);
    Information($"已改写 apphost 内嵌路径：{System.IO.Path.GetFileName(launcherPath)} -> {newPath}");
}

void AssertAppHostPatched(string launcherPath, string relativeDll)
{
    var bytes = System.IO.File.ReadAllBytes(launcherPath);
    var needle = System.Text.Encoding.UTF8.GetBytes(relativeDll);
    if (bytes.AsSpan().IndexOf(needle) < 0)
    {
        throw new CakeException(
            $"apphost 内嵌路径未改写成功：{launcherPath} 里找不到 '{relativeDll}'");
    }
}

// 删除产物里的空目录（根目录本身保留）：桌面端发布产物可能带空子目录
// （xbf 被提到根目录后留下的 Views/、随包原生运行时的空子目录等），
// 重复发布时这些目录会一层层残留。自底向上删，父目录下一次递归就能判断为空。
int PruneEmptyDirectories(string directory)
{
    var removed = 0;
    foreach (var child in System.IO.Directory.GetDirectories(directory))
    {
        removed += PruneEmptyDirectories(child);
        if (!System.IO.Directory.EnumerateFileSystemEntries(child).Any())
        {
            System.IO.Directory.Delete(child);
            removed++;
        }
    }

    return removed;
}

Task("PublishBin")
    .Description("发布 Windows「根启动器 + bin/」布局（dnSpy 式：根目录只留启动器，运行时全在 bin/）")
    .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过 Windows 运行包构建")
    .IsDependentOn("PublishDesktop")
    .Does(() =>
    {
        if (runtime != "win-x64")
        {
            throw new CakeException($"PublishBin 固定使用 win-x64，当前 --runtime={runtime}");
        }

        var displayVersion = string.IsNullOrWhiteSpace(appVersion) ? "local" : appVersion;
        var packageName = $"mihome-windows-{displayVersion}-x64-bin";
        var parent = $"{artifacts}/publish/bin";
        var output = $"{parent}/{packageName}";
        var archive = $"{parent}/{packageName}.zip";

        CleanDirectory(parent);
        CreateDirectory(output);

        // 1) 桌面端整份产物进 bin/
        var binDir = System.IO.Path.Combine(output, "bin");
        CopyDirectory($"{artifacts}/publish/desktop", binDir);

        // 2) WinUI 的 XAML 资源必须留在启动器旁边：ms-appx:/// 的解析基准是 exe 所在目录，
        //    不是 AppContext.BaseDirectory。xbf / Assets 留在根目录，其余（dll、deps.json、
        //    runtimeconfig.json、native-interconnect）都在 bin/ 里由 apphost 改写后的路径加载。
        foreach (var resource in System.IO.Directory
                     .GetFiles(binDir, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".xbf", StringComparison.OrdinalIgnoreCase) ||
                                 f.EndsWith(".pri", StringComparison.OrdinalIgnoreCase)))
        {
            var relative = System.IO.Path.GetRelativePath(binDir, resource);
            var target = System.IO.Path.Combine(output, relative);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            System.IO.File.Move(resource, target);
        }

        var assetsInBin = System.IO.Path.Combine(binDir, "Assets");
        if (System.IO.Directory.Exists(assetsInBin))
        {
            System.IO.Directory.Move(assetsInBin, System.IO.Path.Combine(output, "Assets"));
        }

        // 3) 启动器提到根目录，并把内嵌应用路径改写成 bin\<name>.dll
        const string launcher = "mihome-desktop.exe";
        var launcherInBin = System.IO.Path.Combine(binDir, launcher);
        if (!FileExists(launcherInBin))
        {
            throw new CakeException($"桌面端发布产物缺少启动器：{launcherInBin}");
        }

        var launcherPath = System.IO.Path.Combine(output, launcher);
        System.IO.File.Move(launcherInBin, launcherPath);
        PatchAppHost(launcherPath, "bin");
        AssertAppHostPatched(launcherPath, @"bin\mihome-desktop.dll");

        // 4) 说明与许可
        CopyFile("LICENSE", System.IO.Path.Combine(output, "LICENSE"));
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "README-WINDOWS.txt"),
            BinReadmeText(displayVersion));

        // 5) 根目录只允许启动器 + XAML 资源 + bin/，多一个都说明布局没整理干净
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", launcher,
            "README-WINDOWS.txt", "LICENSE",
            // WinUI 资源（必须与 exe 同目录）
            "App.xbf", "MainWindow.xbf", "Views", "Controls", "Themes", "Assets",
        };
        var unexpected = System.IO.Directory.GetFileSystemEntries(output)
            .Select(System.IO.Path.GetFileName)
            .Where(name => name is not null && !expected.Contains(name))
            .ToArray();
        if (unexpected.Length > 0)
        {
            throw new CakeException($"根目录出现预期外的条目：{string.Join(", ", unexpected)}");
        }

        // 6) 根目录不允许出现任何脚本（.cmd / .ps1 / .bat / .sh）：启动器就是 exe 本身，
        //    留一个中转脚本只会多一条失效路径（改目录名、改文件名后脚本还指向旧目标）。
        //    只查根目录：bin/ 下随包的原生运行时目录归原生宿主自己管（可能带驱动脚本）。
        string[] scriptExtensions = [".cmd", ".bat", ".ps1", ".sh"];
        var leftoverScripts = System.IO.Directory.GetFiles(output, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => scriptExtensions.Contains(
                System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => System.IO.Path.GetFileName(f))
            .ToArray();
        if (leftoverScripts.Length > 0)
        {
            throw new CakeException($"运行包里不允许遗留脚本：{string.Join(", ", leftoverScripts)}");
        }

        // 7) 发布完成后清理产物里的空文件夹（打包前执行，目录与 zip 都不留空目录）
        var pruned = PruneEmptyDirectories(output);
        Information($"清理空目录：{pruned} 个");

        Information($"bin 布局运行包目录：{output}");
        System.IO.Compression.ZipFile.CreateFromDirectory(
            output,
            archive,
            System.IO.Compression.CompressionLevel.Fastest,
            includeBaseDirectory: true);
        Information($"bin 布局运行包压缩文件：{archive}");
    });

// CI 的「构建与测试」作业：跨平台，不含 WinUI 3（那两个项目在各自作业里编）
Task("Ci")
    .Description("CI 构建测试作业：构建 → 测试")
    .IsDependentOn("Build")
    .IsDependentOn("Test");

Task("Default")
    .Description("默认：Clean → Build → Test")
    .IsDependentOn("Clean")
    .IsDependentOn("Test");

RunTarget(target);
