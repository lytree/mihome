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
//   dotnet run build/build.cs -- --target=PublishWindows --app-version=1.2.3  # Windows 运行包：平铺目录（exe 与 dll 同级）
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

string WindowsReadmeText(string version) => string.Join(Environment.NewLine, new[]
{
    $"MiHome.NET Windows 运行包（平铺布局）{version}",
    "",
    "目录说明：",
    "- mihome-desktop.exe      桌面端启动器（WinUI 3），双击即可运行。",
    "- *.dll / deps.json / runtimeconfig.json",
    "                          运行时。exe 与 dll 同级，apphost 内嵌路径保持原样，",
    "                          不需要任何改写（2026-11-12 起不再用「根启动器 + bin/」布局）。",
    "- App.xbf / MainWindow.xbf / Views / Controls / Themes / Assets",
    "                          界面资源。WinUI 的 ms-appx:/// 以 exe 所在目录为基准解析，",
    "                          与启动器同级即可。",
    "",
    "根目录不提供 .cmd / .ps1 之类的中转启动脚本：双击 mihome-desktop.exe 即可运行。",
    "",
    "运行要求：",
    "- Windows 10 1809 或更高版本（x64）",
    "- .NET 10 桌面运行时",
    "- Windows App Runtime 2.6",
    "",
    "设备互联 / 妙享桌面：",
    "- 依赖系统安装的「小米互联服务 HyperConnect」：应用启动后探测 MiPcContinuity.exe 并握手",
    "  （设置里的路径 → 注册表 App Paths → Program Files\\MI 等标准目录）；",
    "- 本运行包不再自带原生运行时（原 native-interconnect/win32 约 194 MB）；",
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

        // 必须先清空：DotNetPublish 对输出目录是增量覆盖，旧产物（尤其是以前随包的 native-interconnect/）
        // 会一直留在这里，再被运行包整份拷走。2026-11-12 的平铺回归断言就是被这类残留触发的。
        if (DirectoryExists(output))
        {
            CleanDirectory(output);
        }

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

// ------------------------------------------------------------ 运行包布局
//
// 2026-11-12 起只出「平铺目录」：mihome-desktop.exe 与 mihome-desktop.dll 同级，
// apphost 内嵌的就是同目录文件名，不需要任何字节级改写。
// 原「根启动器 + bin/」布局与 PatchAppHost / AssertAppHostPatched 一并删除：
// 那套布局的唯一动机是把上百 MB 的随包 native-interconnect 挪进 bin/，
// 现在不再随包原生运行时（只认系统安装的 HyperConnect），这份复杂度没有存在理由。

// 删除产物里的空目录（根目录本身保留）：发布产物可能带空子目录（xbf 目录、运行时留下的空目录等），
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

Task("PublishWindows")
    .Description("发布 Windows 桌面端运行包（平铺目录：exe、dll 与 WinUI 资源同级，不做 apphost 改写）")
    .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过 Windows 运行包构建")
    .IsDependentOn("PublishDesktop")
    .Does(() =>
    {
        if (runtime != "win-x64")
        {
            throw new CakeException($"PublishWindows 固定使用 win-x64，当前 --runtime={runtime}");
        }

        var displayVersion = string.IsNullOrWhiteSpace(appVersion) ? "local" : appVersion;
        var packageName = $"mihome-windows-{displayVersion}-x64";
        var parent = $"{artifacts}/publish/windows";
        var output = $"{parent}/{packageName}";
        var archive = $"{parent}/{packageName}.zip";

        CleanDirectory(parent);
        CreateDirectory(output);

        // 1) 桌面端整份产物拷到包根目录：exe / dll / xbf 全平铺，apphost 内嵌路径保持原样
        CopyDirectory($"{artifacts}/publish/desktop", output);

        // 2) 启动器与应用 dll 必须同级（PublishDesktop 已校验 exe 与 xbf，这里守布局本身）
        const string launcher = "mihome-desktop.exe";
        const string appDll = "mihome-desktop.dll";
        if (!FileExists(System.IO.Path.Combine(output, launcher)))
        {
            throw new CakeException($"运行包缺少启动器：{launcher}");
        }

        if (!FileExists(System.IO.Path.Combine(output, appDll)))
        {
            throw new CakeException($"运行包缺少应用 dll：{appDll}");
        }

        // 3) 不许再出现 bin/ 嵌套或随包原生运行时：拦住旧布局 / 旧依赖的回归
        var stale = new[] { "bin", "native-interconnect" }
            .Where(name => System.IO.Directory.Exists(System.IO.Path.Combine(output, name)))
            .ToArray();
        if (stale.Length > 0)
        {
            throw new CakeException($"运行包出现旧布局残留：{string.Join(", ", stale)}");
        }

        // 4) 说明与许可
        CopyFile("LICENSE", System.IO.Path.Combine(output, "LICENSE"));
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "README-WINDOWS.txt"),
            WindowsReadmeText(displayVersion));

        // 5) 根目录不允许出现任何脚本（.cmd / .ps1 / .bat / .sh）：启动器就是 exe 本身，
        //    留一个中转脚本只会多一条失效路径（改目录名、改文件名后脚本还指向旧目标）。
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

        // 6) 打包前清理产物里的空文件夹（目录与 zip 都不留空目录）
        var pruned = PruneEmptyDirectories(output);
        Information($"清理空目录：{pruned} 个");

        Information($"Windows 运行包目录：{output}");
        System.IO.Compression.ZipFile.CreateFromDirectory(
            output,
            archive,
            System.IO.Compression.CompressionLevel.Fastest,
            includeBaseDirectory: true);
        Information($"Windows 运行包压缩文件：{archive}");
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
