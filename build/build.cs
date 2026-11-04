#!/usr/bin/env dotnet
#:sdk Cake.Sdk@6.3.0

// 仓库唯一的构建入口（file-based app，单文件、无 csproj）。
// 本地与 CI 走同一套 target，步骤与 .github/workflows 一一对应：
//   Restore → Build → Test →（Windows）桌面端（含设备互联分区）→ Publish / Pack
//
// 用法（必须在仓库根目录执行，Cake 的相对路径以「进程当前目录」为基准）：
//   dotnet run build/build.cs                       # Default = Clean → Build → Test
//   dotnet run build/build.cs -- --target=Ci        # CI 构建测试作业：构建 + 测试
//   dotnet run build/build.cs -- --target=BuildDesktop
//   dotnet run build/build.cs -- --target=PublishDesktop --app-version=1.2.3
//   dotnet run build/build.cs -- --target=PublishWindows --app-version=1.2.3  # 本地完整运行包：CLI + 桌面端
//   dotnet run build/build.cs -- --target=PublishCli --runtime=linux-x64 --app-version=1.2.3
//   dotnet run build/build.cs -- --description      # 列出全部 target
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
// 产物目录可改：发布流水线把 nupkg 直接打进 dist/
var artifacts = Argument("artifacts", "./artifacts");

var solution = "./MiHome.sln";

// net10.0-windows + XAML 编译器只在 Windows 上有，桌面端（含设备互联分区）也不在 sln 里
var windowsOnlyProjects = new Dictionary<string, string>
{
    ["BuildDesktop"] = "src/MiHome.Desktop/MiHome.Desktop.csproj",
};

// 需要打 nupkg 的两个库（与发布流水线一致）
var packableProjects = new[]
{
    "src/MiHome.Core/MiHome.Core.csproj",
    "src/MiHome.Ble/MiHome.Ble.csproj",
};

// 版本号只在显式传了 --app-version 时注入，否则沿用 Directory.Build.props 的 0.1.0
string? VersionArg() => string.IsNullOrWhiteSpace(appVersion) ? null : appVersion;

ProcessArgumentBuilder WithVersion(ProcessArgumentBuilder args)
    => VersionArg() is { } v ? args.Append($"-p:Version={v}") : args;

string WindowsReadmeText(string version) => string.Join(Environment.NewLine, new[]
{
    $"MiHome.NET Windows 完整运行包 {version}",
    "",
    "目录说明：",
    "- cli/                    命令行 mihome（自包含单文件，win-x64）",
    "- desktop/                桌面端 mihome-desktop（WinUI 3）",
    "- mihome.cmd              命令行启动脚本（参数原样透传）",
    "- Start-MiHomeDesktop.cmd 桌面端启动脚本",
    "",
    "运行要求：",
    "- Windows 10 1809 或更高版本（x64）",
    "- .NET 10 桌面运行时",
    "- Windows App Runtime 2.6",
    "",
    "设备互联 / 妙享桌面：",
    "- 唯一依赖是「小米互联服务 HyperConnect」原生宿主 MiPcContinuity.exe：应用启动后自动探测并握手，",
    "  小米互传、妙享桌面、设备互联、跨设备剪贴板都走它的 JSON-RPC；",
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
    .Description("发布 CLI 自包含单文件")
    .Does(() =>
    {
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
            "Views/ScreenPage.xbf",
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

Task("PublishWindows")
    .Description("本地完整运行包：CLI + 桌面端 + 启动脚本，输出目录与 zip")
    .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过 Windows 运行包构建")
    .IsDependentOn("PublishCli")
    .IsDependentOn("PublishDesktop")
    .Does(() =>
    {
        if (runtime != "win-x64")
        {
            throw new CakeException($"PublishWindows 固定使用 win-x64 CLI，当前 --runtime={runtime}");
        }

        var displayVersion = string.IsNullOrWhiteSpace(appVersion) ? "local" : appVersion;
        var packageName = $"mihome-windows-{displayVersion}-x64";
        var parent = $"{artifacts}/publish/windows";
        var output = $"{parent}/{packageName}";
        var archive = $"{parent}/{packageName}.zip";

        CleanDirectory(parent);
        CreateDirectory(output);

        CopyDirectory($"{artifacts}/publish/cli", $"{output}/cli");
        CopyDirectory($"{artifacts}/publish/desktop", $"{output}/desktop");
        CopyFile("LICENSE", $"{output}/LICENSE");
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "README-WINDOWS.txt"),
            WindowsReadmeText(displayVersion));

        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "Start-MiHomeDesktop.cmd"),
            "@echo off\r\nstart \"\" \"%~dp0desktop\\mihome-desktop.exe\"\r\n");
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "mihome.cmd"),
            "@echo off\r\n\"%~dp0cli\\mihome.exe\" %*\r\n");

        Information($"Windows 完整运行包目录：{output}");
        System.IO.Compression.ZipFile.CreateFromDirectory(
            output,
            archive,
            System.IO.Compression.CompressionLevel.Fastest,
            includeBaseDirectory: true);
        Information($"Windows 完整运行包压缩文件：{archive}");
    });

Task("Pack")
    .Description("打 MiHome.Core / MiHome.Ble 的 nupkg")
    .Does(() =>
    {
        foreach (var project in packableProjects)
        {
            DotNetPack(project, new DotNetPackSettings
            {
                Configuration = configuration,
                OutputDirectory = artifacts,
                ArgumentCustomization = WithVersion,
            });
        }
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
