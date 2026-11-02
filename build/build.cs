#!/usr/bin/env dotnet
#:sdk Cake.Sdk@6.3.0

// 仓库唯一的构建入口（file-based app，单文件、无 csproj）。
// 本地与 CI 走同一套 target，步骤与 .github/workflows 一一对应：
//   Restore → Build → Test →（Windows）桌面端（含设备互联分区）→ Publish / Pack
//
// 用法（必须在仓库根目录执行，Cake 的相对路径以「进程当前目录」为基准）：
//   dotnet run build/build.cs                       # Default = Clean → Build → Test
//   dotnet run build/build.cs -- --target=Ci        # CI 构建测试作业：构建 + 前端语法 + 测试
//   dotnet run build/build.cs -- --target=BuildDesktop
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

Task("WebSyntaxCheck")
    .Description("前端没有构建链，只做 node --check 语法检查")
    .Does(() =>
    {
        const string script = "src/MiHome.Web/wwwroot/app.js";
        try
        {
            var exitCode = StartProcess("node", new ProcessSettings
            {
                Arguments = $"--check {script}",
            });
            if (exitCode != 0)
            {
                throw new CakeException($"node --check {script} 失败（退出码 {exitCode}）");
            }

            Information($"前端语法检查通过：{script}");
        }
        catch (CakeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Warning($"未找到 node，跳过前端语法检查：{ex.Message}");
        }
    });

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

Task("PublishWeb")
    .Description("发布 Web 自包含（校验 wwwroot 被带进发布目录）")
    .Does(() =>
    {
        var output = $"{artifacts}/publish/web";
        DotNetPublish("src/MiHome.Web", new DotNetPublishSettings
        {
            Configuration = configuration,
            Runtime = runtime,
            SelfContained = true,
            OutputDirectory = output,
            ArgumentCustomization = WithVersion,
        });

        // 「能 build」不等于「能 publish」：wwwroot 漏拷只有发布后才暴露
        foreach (var required in new[] { "wwwroot/index.html", "wwwroot/app.js", "wwwroot/styles.css" })
        {
            var path = $"{output}/{required}";
            if (!FileExists(path))
            {
                throw new CakeException($"发布目录缺少 {path}");
            }
        }

        Information($"Web 产物：{output}");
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
    .Description("CI 构建测试作业：构建 → 前端语法 → 测试")
    .IsDependentOn("Build")
    .IsDependentOn("WebSyntaxCheck")
    .IsDependentOn("Test");

Task("Default")
    .Description("默认：Clean → Build → Test")
    .IsDependentOn("Clean")
    .IsDependentOn("Test");

RunTarget(target);
