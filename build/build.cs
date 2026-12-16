#!/usr/bin/env dotnet
#:sdk Cake.Sdk@7.0.0

// 仓库唯一的构建入口（file-based app，单文件、无 csproj）。
// 本地与 CI 走同一套 target，步骤与 .github/workflows 一一对应：
//   Restore → Build → Test →（Windows）桌面端（含设备互联分区）→ Publish
//
// 用法（必须在仓库根目录执行，Cake 的相对路径以「进程当前目录」为基准）：
//   dotnet run build/build.cs                       # Default = Clean → Build → Test
//   dotnet run build/build.cs -- --target=Ci        # CI 构建测试作业：构建 + 测试
//   dotnet run build/build.cs -- --target=BuildDesktop
//   dotnet run build/build.cs -- --target=PublishDesktop --app-version=1.2.3  # 桌面端运行包：应用 + host/ + shared/ 共享运行时（不产 zip）
//   dotnet run build/build.cs -- --description      # 列出全部 target
//
// 运行包布局（2026-11-21 起，仿 OpenList.Net/build）：
//   应用本体按「框架依赖 + RID」发布 —— 目录里只有本应用自己的程序集与资源，**没有**运行时；
//   .NET 运行时单独摊在包根的 host/ + shared/ 两个文件夹里（= 一台机器上 dotnet-install 装出来的
//   目录形状，不是自包含发布那种扁平形状），由 apphost 内嵌的 AppHostRelativeDotNet="." 指过去。
//
//     mihome-desktop.exe ─┐
//     mihome-desktop.dll  ├─→ host/fxr/<ver>/hostfxr.dll
//     Assets/             │   shared/Microsoft.NETCore.App/<ver>/
//     MiHome.*.dll        └
//
//   界面栈是 AwAUI（2026-12-16 由 WPF 替换），不再引用 Microsoft.WindowsDesktop.App；
//   目标机不再需要预装 .NET 10 运行时，运行时也不以「上百个 dll 平铺在根目录」的形式出现。
//
// 只发 Windows 产物，且发版链路上只出桌面端（2026-11-17 起不再发 CLI）：
// CLI 项目保留、可本地自行 dotnet publish，但不进脚本 target，也不进 Release 附件。
//
// 注意：file-based app 是 .NET 10 的特性，跑这个脚本需要 SDK 10（CI 各作业装的都是 10.0.x）。

using System.Text.Json;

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
const string DesktopProject = "src/MiHome.Desktop/MiHome.Desktop.csproj";

// 共享 .NET 运行时布局的两个子目录，直接摊在发布目录（= 运行包根）下，没有外层包裹目录。
// 这正是 apphost 在 AppHostRelativeDotNet 指向的位置要找的东西：先 host/fxr/<ver>/hostfxr.dll，
// 再由它按 shared/<框架>/<ver> 解析框架。
static string[] RuntimeRootEntries() => new[] { "host", "shared" };

// net10.0-windows 桌面端（含设备互联分区）不进 sln，只在 Windows 上单独构建
var windowsOnlyProjects = new Dictionary<string, string>
{
    ["BuildDesktop"] = DesktopProject,
};

// 版本号只在显式传了 --app-version 时注入，否则沿用 Directory.Build.props 的 0.3.0
string? VersionArg() => string.IsNullOrWhiteSpace(appVersion) ? null : appVersion;

ProcessArgumentBuilder WithVersion(ProcessArgumentBuilder args)
    => VersionArg() is { } v ? args.Append($"-p:Version={v}") : args;

string WindowsReadmeText(string version) => string.Join(Environment.NewLine, new[]
{
    $"MiHome.NET Windows 运行包 {version}",
    "",
    "目录说明：",
    "- mihome-desktop.exe      桌面端启动器（AwAUI），双击即可运行。",
    "- mihome-desktop.dll 等  本应用自己的程序集（框架依赖发布，这里面没有 .NET 运行时）。",
    "- host/ shared/          .NET 运行时本体（hostfxr + Microsoft.NETCore.App），单独放在这两个目录里；",
    "                          apphost 已内嵌「运行时在本目录下」的路径，不需要 PATH / DOTNET_ROOT，",
    "                          也**不需要**预装 .NET（2026-11-21 起随包，形状与 dotnet-install 装出来的一致）。",
    "- Assets/icons            控制中心 SVG 图标（按当前主题选 Light / Dark 变体）。",
    "- Assets/font 等           MiSans 字体、背景图与设备产品图（随包按路径加载）。",
    "- Styles/app.css           全局样式表（色板由主题变量注入）。",
    "- Assets/mihome.ico       窗口与托盘图标。",
    "",
    "exe / dll / Assets / Styles / host / shared 必须保持相对位置：只把 mihome-desktop.exe 单独拷出去是跑不起来的。",
    "根目录不提供 .cmd / .ps1 之类的中转启动脚本：双击 mihome-desktop.exe 即可运行。",
    "",
    "运行要求：",
    "- Windows 10 1809 或更高版本（x64）",
    "- 不需要安装 .NET（运行时在 host/ + shared/，也不依赖 Windows App Runtime / WebView2）",
    "",
    "设备互联 / 妙享桌面：",
    "- 依赖本机安装的小米电脑管家（MiSmartShareHost.exe）；应用启动后自动连接它的 SmartShare 宿主，",
    "- 找不到小米电脑管家时界面保持未连接并显示原因，不回退进程内演示数据。",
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
        .Description($"构建 {project}（AwAUI 桌面端，仅 Windows）")
        .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过桌面端构建")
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
    .Description("编译 AwAUI 桌面端（设备互联，仅 Windows）")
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

// ------------------------------------------------------------ 共享 .NET 运行时（host/ + shared/）
//
// 仿 OpenList.Net/build: 应用按「框架依赖 + RID」发布（exe 里只有本应用程序集），.NET 运行时
// 单独摊成一份安装布局放在运行包根下，由每个 apphost 内嵌的 AppHostRelativeDotNet 指过去。
//
//   <root>/host/fxr/<ver>/hostfxr.dll
//   <root>/shared/Microsoft.NETCore.App/<ver>/            ← AwAUI 只需基础 .NET 运行时
//
// 内容直接取自 NuGet 的 runtime pack（`runtimes/<rid>/native` + `runtimes/<rid>/lib/<tfm>`）：
// native 里除 hostfxr 之外的 dll + lib 下的托管程序集，与机器上 `shared/<框架>/<ver>/` 的文件对应
// （安装版多出来的只是各语言的 .resources.dll 卫星程序集，运行时不装也不影响启动）。
// 版本不猜：先用一次自包含还原把 pack 拉进缓存（CI 干净机器上本来就没有），再从
// project.assets.json 的 downloadDependencies 读出 SDK 实际选定的版本号。

// project.assets.json 的 packageFolders 才是这次还原真正用的包目录（NUGET_PACKAGES、nuget.config
// 都可能把它挪走，猜 ~/.nuget/packages 会落空）。
string PackageRootFromAssets(JsonDocument doc)
{
    if (doc.RootElement.TryGetProperty("packageFolders", out var folders))
    {
        foreach (var folder in folders.EnumerateObject())
        {
            var path = folder.Name.TrimEnd('/', '\\');
            if (!string.IsNullOrEmpty(path)) return path;
        }
    }

    var fromEnv = System.Environment.GetEnvironmentVariable("NUGET_PACKAGES");
    if (!string.IsNullOrEmpty(fromEnv)) return fromEnv;

    return System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
        ".nuget", "packages");
}

// `[10.0.15, 10.0.15]` → `10.0.15`（SDK 钉的是精确区间，两端相等）
static string TrimVersionRange(string version)
    => version.Trim('[', ']').Split(',')[0].Trim();

// 只读需要的框架：AwAUI 桌面端的 runtimeconfig 里只有 Microsoft.NETCore.App。
// （自包含还原还会顺手带上 WindowsDesktop / AspNetCore 的 pack，本项目不再引用，不往包里放。）
(string Core, string? WindowsDesktop) ReadRuntimePackVersions(string assetsPath, JsonDocument doc)
{
    if (!doc.RootElement.TryGetProperty("project", out var project) ||
        !project.TryGetProperty("frameworks", out var frameworks))
    {
        throw new CakeException($"{assetsPath} 里没有 project.frameworks 段");
    }

    string core = string.Empty, desktop = string.Empty;
    foreach (var framework in frameworks.EnumerateObject())
    {
        if (!framework.Value.TryGetProperty("downloadDependencies", out var deps)) continue;
        foreach (var dep in deps.EnumerateArray())
        {
            var name = dep.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var version = dep.TryGetProperty("version", out var v) ? TrimVersionRange(v.GetString() ?? string.Empty) : string.Empty;
            if (string.IsNullOrEmpty(version)) continue;
            if (name == $"Microsoft.NETCore.App.Runtime.{runtime}") core = version;
            if (name == $"Microsoft.WindowsDesktop.App.Runtime.{runtime}") desktop = version;
        }
    }

    if (string.IsNullOrEmpty(core))
    {
        throw new CakeException(
            $"没从 {assetsPath} 解析出 {runtime} 的 Microsoft.NETCore.App 运行时版本（core='{core}'）——" +
            "自包含还原没跑或 RID 写错了");
    }

    return (core, string.IsNullOrEmpty(desktop) ? null : desktop);
}

// 把一个 runtime pack 的 runtimes/<rid> 摊成安装布局：
//   *hostfxr* 进 host/fxr/<ver>/，其余（native + 托管）进 shared/<框架>/<ver>/。
// 框架自己的 <框架>.deps.json / .runtimeconfig.json 就在 lib 目录里，一起拷过去——
// hostpolicy 靠它们解析框架内的程序集，缺了会出现「找不到 System.Private.CoreLib」。
void CopyRuntimePack(string packRoot, string frameworkName, string version, string destDir)
{
    var sharedDir = System.IO.Path.Combine(destDir, "shared", frameworkName, version);
    var fxrDir = System.IO.Path.Combine(destDir, "host", "fxr", version);
    System.IO.Directory.CreateDirectory(sharedDir);

    var nativeDir = System.IO.Path.Combine(packRoot, "runtimes", runtime, "native");
    if (System.IO.Directory.Exists(nativeDir))
    {
        foreach (var file in System.IO.Directory.GetFiles(nativeDir))
        {
            var name = System.IO.Path.GetFileName(file);
            if (name.StartsWith("hostfxr.", StringComparison.OrdinalIgnoreCase))
            {
                // 加载器本身，不是框架程序集：hostpolicy.dll / coreclr.dll 留在 shared/ 里
                System.IO.Directory.CreateDirectory(fxrDir);
                System.IO.File.Copy(file, System.IO.Path.Combine(fxrDir, name), overwrite: true);
            }
            else
            {
                System.IO.File.Copy(file, System.IO.Path.Combine(sharedDir, name), overwrite: true);
            }
        }
    }

    var libRoot = System.IO.Path.Combine(packRoot, "runtimes", runtime, "lib");
    if (System.IO.Directory.Exists(libRoot))
    {
        foreach (var libDir in System.IO.Directory.GetDirectories(libRoot))
        {
            foreach (var file in System.IO.Directory.GetFiles(libDir))
            {
                System.IO.File.Copy(file, System.IO.Path.Combine(sharedDir, System.IO.Path.GetFileName(file)), overwrite: true);
            }
        }
    }
}

// 在 destDir 下摊出 host/ + shared/（destDir 本身就是运行包根，不套 framework/ 之类的外层目录）。
void BuildRuntimeRoot(string destDir)
{
    Information($"布置共享 .NET 运行时（{runtime}）→ {destDir}");

    // 自包含还原：只有它会把 Microsoft.NETCore.App.Runtime.<rid> / Microsoft.WindowsDesktop.App.Runtime.<rid>
    // 拉进包缓存，并把 SDK 选定的版本写进 assets 的 downloadDependencies。
    DotNetRestore(DesktopProject, new DotNetRestoreSettings
    {
        MSBuildSettings = new DotNetMSBuildSettings()
            .WithProperty("RuntimeIdentifier", runtime)
            .WithProperty("SelfContained", "true"),
    });

    var assetsPath = $"{System.IO.Path.GetDirectoryName(DesktopProject)?.Replace('\\', '/')}/obj/project.assets.json";
    using var assets = JsonDocument.Parse(System.IO.File.ReadAllText(assetsPath));
    var (coreVer, desktopVer) = ReadRuntimePackVersions(assetsPath, assets);
    var nuget = PackageRootFromAssets(assets);
    Information($"运行时包：Microsoft.NETCore.App {coreVer}"
        + (desktopVer is null ? string.Empty : $"、Microsoft.WindowsDesktop.App {desktopVer}")
        + $"（{nuget}）");

    // 只清 host/ 与 shared/ 两个子目录——destDir 里还躺着刚发布的应用本体。
    System.IO.Directory.CreateDirectory(destDir);
    foreach (var entry in RuntimeRootEntries())
    {
        var sub = System.IO.Path.Combine(destDir, entry);
        if (System.IO.Directory.Exists(sub)) CleanDirectory(sub);
    }

    var packs = desktopVer is null
        ? new[] { (Name: "Microsoft.NETCore.App", Version: coreVer) }
        : new[]
        {
            (Name: "Microsoft.NETCore.App", Version: coreVer),
            (Name: "Microsoft.WindowsDesktop.App", Version: desktopVer!),
        };
    foreach (var (name, version) in packs)
    {
        var pack = System.IO.Path.Combine(nuget, $"{name.ToLowerInvariant()}.runtime.{runtime}", version);
        if (!System.IO.Directory.Exists(pack))
        {
            throw new CakeException($"找不到 {name}/{runtime} 的运行时包：{pack}（还原没把它拉下来？）");
        }

        CopyRuntimePack(pack, name, version, destDir);
    }

    var hostFiles = System.IO.Directory.GetFiles(System.IO.Path.Combine(destDir, "host"), "*", System.IO.SearchOption.AllDirectories).Length;
    var sharedFiles = System.IO.Directory.GetFiles(System.IO.Path.Combine(destDir, "shared"), "*", System.IO.SearchOption.AllDirectories).Length;
    Information($"运行时布局就绪：host/ {hostFiles} 个文件、shared/ {sharedFiles} 个文件");
}

// 运行包（或发布目录）里真正的运行时校验：hostfxr 到位、所需框架目录存在，
// 且运行时不许又漏回根目录（自包含发布的残留就是那种形状：coreclr.dll 躺在 exe 旁边）。
void AssertRuntimeRoot(string root)
{
    var fxrRoot = System.IO.Path.Combine(root, "host", "fxr");
    var fxr = System.IO.Directory.Exists(fxrRoot)
        ? System.IO.Directory.GetFiles(fxrRoot, "hostfxr.dll", System.IO.SearchOption.AllDirectories)
        : Array.Empty<string>();
    if (fxr.Length == 0)
    {
        throw new CakeException($"运行时布局不完整：{fxrRoot} 下没有 hostfxr.dll");
    }

    foreach (var framework in new[] { "Microsoft.NETCore.App" })
    {
        var dir = System.IO.Path.Combine(root, "shared", framework);
        if (!System.IO.Directory.Exists(dir) || !System.IO.Directory.EnumerateFiles(dir, "*", System.IO.SearchOption.AllDirectories).Any())
        {
            throw new CakeException($"运行时布局不完整：缺 {dir}");
        }
    }

    var leaked = new[]
        {
            "hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "clrjit.dll",
            "System.Private.CoreLib.dll", "PresentationFramework.dll", "Microsoft.WindowsDesktop.App.deps.json",
        }
        .Where(name => System.IO.File.Exists(System.IO.Path.Combine(root, name)))
        .ToArray();
    if (leaked.Length > 0)
    {
        throw new CakeException(
            $"根目录出现运行时文件：{string.Join(", ", leaked)}——说明发布又变回自包含（运行时要单独放 host/ + shared/）");
    }
}

// 删除产物里的空目录（根目录本身保留）：发布产物可能带空子目录（运行时留下的空目录等），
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

// 发布产物就是运行包（2026-11-21 起只保留这一个 target）：
//
//   artifacts/publish/desktop/
//     mihome-desktop.exe               启动器
//     mihome-desktop.dll / *.dll       应用自己的程序集（框架依赖，里面没有 .NET 运行时）
//     Assets/                          SVG 图标、ico（字体已打进程序集）
//     host/ shared/                    .NET 运行时，单独放在这两个目录里
//     LICENSE / README-WINDOWS.txt
//
// 不再有「publish/desktop 发布 → publish/windows/<版本> 复制一份」这一步：复制只是把同一份
// 产物再拷一遍，还引入「名字里带版本 / 目录名要对上附件名」的额外约束。发版要的压缩包与命名
// 由 release 作业从这一份目录现打现改。
Task("PublishDesktop")
    .Description("发布桌面端运行包（AwAUI，win-x64：应用 + 单独的 host/ + shared/ 运行时；只出目录，不产 zip）")
    .WithCriteria(IsRunningOnWindows(), "非 Windows 平台跳过桌面端发布")
    .Does(() =>
    {
        if (runtime != "win-x64")
        {
            throw new CakeException($"桌面端固定使用 win-x64，当前 --runtime={runtime}");
        }

        var displayVersion = string.IsNullOrWhiteSpace(appVersion) ? "local" : appVersion;
        var output = $"{artifacts}/publish/desktop";

        // 必须先清空：DotNetPublish 对输出目录是增量覆盖，旧产物（尤其是以前随包的 native-interconnect/、
        // 以及自包含时代堆进来的 coreclr / System.Private.CoreLib）会一直留在这里，被当成这次的产物。
        if (DirectoryExists(output))
        {
            CleanDirectory(output);
        }

        // 1) 应用本体：框架依赖 + RID，apphost 内嵌「运行时在本目录下」
        PublishDesktopApp(output);

        // 2) 运行时单独摊在发布目录里（host/ + shared/）
        BuildRuntimeRoot(output);

        // 3) 发布清单必须带启动器、应用 dll 与资源文件：
        //    AwAUI 界面由程序集里的标记与样式驱动，但图标 / 字体 / 背景 / 全局 CSS 都是按路径加载的，
        //    少了它们界面会降级成「只剩文字」或丢失样式，所以这里守住它们。
        var required = new[]
        {
            "mihome-desktop.exe",
            "mihome-desktop.dll",
            "mihome-desktop.runtimeconfig.json",
            "Assets/mihome.ico",
            "Assets/icons/btnicon/general-more.svg",
            "Assets/font/misans-regular.ttf",
            "Styles/app.css",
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

        // 4) 运行时布局 + 「不许漏回根目录」的反向断言
        AssertRuntimeRoot(output);

        // 5) 不许再出现 bin/ 嵌套或随包原生运行时：拦住旧布局 / 旧依赖的回归
        var stale = new[] { "bin", "native-interconnect" }
            .Where(name => System.IO.Directory.Exists(System.IO.Path.Combine(output, name)))
            .ToArray();
        if (stale.Length > 0)
        {
            throw new CakeException($"发布目录出现旧布局残留：{string.Join(", ", stale)}");
        }

        // 6) 说明与许可
        CopyFile("LICENSE", System.IO.Path.Combine(output, "LICENSE"));
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(output, "README-WINDOWS.txt"),
            WindowsReadmeText(displayVersion));

        // 7) 根目录不允许出现任何脚本（.cmd / .ps1 / .bat / .sh）：启动器就是 exe 本身，
        //    留一个中转脚本只会多一条失效路径（改目录名、改文件名后脚本还指向旧目标）。
        string[] scriptExtensions = [".cmd", ".bat", ".ps1", ".sh"];
        var leftoverScripts = System.IO.Directory.GetFiles(output, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => scriptExtensions.Contains(
                System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => System.IO.Path.GetFileName(f))
            .ToArray();
        if (leftoverScripts.Length > 0)
        {
            throw new CakeException($"发布目录里不允许遗留脚本：{string.Join(", ", leftoverScripts)}");
        }

        // 8) 清理产物里的空文件夹（目录里不留空目录）
        var pruned = PruneEmptyDirectories(output);
        Information($"清理空目录：{pruned} 个");

        // 9) 脚本自己不打 zip（2026-11-17 起的口径，现在只剩这一份产物）：
        //    需要压缩包的只有 GitHub Release，由 release 作业从这一份目录现打。
        //    反向断言：万一哪天又把打包逻辑加回来，构建直接失败。
        var archives = System.IO.Directory.GetFiles(output, "*.zip", SearchOption.AllDirectories);
        if (archives.Length > 0)
        {
            throw new CakeException(
                $"发布脚本不再产 zip，但目录里出现了：{string.Join(", ", archives.Select(System.IO.Path.GetFileName))}");
        }

        var rootFiles = System.IO.Directory.GetFiles(output, "*", SearchOption.TopDirectoryOnly).Length;
        var runtimeFiles = System.IO.Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length - rootFiles;
        Information($"桌面端运行包：{output}（根目录 {rootFiles} 个文件，host/ + shared/ 共 {runtimeFiles} 个文件）");
    });

// 桌面端本体的发布：框架依赖 + RID，apphost 里写上「运行时在我旁边」。
//
// 这几个属性只在发布时给、不写进 csproj：bin/ 下的普通 build / F5 调试不该被 AppRelative 影响，
// 那里仍然用机器上装的 .NET，改完代码直接跑。
void PublishDesktopApp(string output)
{
    var msbuild = new DotNetMSBuildSettings()
        // 框架依赖：exe 里只有本应用的程序集，.NET 运行时由包根的 host/ + shared/ 提供
        .WithProperty("SelfContained", "false")
        .WithProperty("RuntimeIdentifier", runtime)
        // apphost 去「exe 所在目录」找 hostfxr ⇒ 命中 <包根>/host/fxr/<ver>/hostfxr.dll，
        // 再由它按 <包根>/shared/<框架>/<ver> 解析框架（与 dotnet-install 装出来的目录同构）
        .WithProperty("AppHostDotNetSearch", "AppRelative")
        .WithProperty("AppHostRelativeDotNet", ".")
        // 为了拿 runtime pack 会先做一次自包含还原，assets 里于是留着自包含的目标；不强制还原时
        // 这次框架依赖发布会沿用那份 assets，产物又悄悄变回自包含（OpenList 踩过这个坑）
        .WithProperty("RestoreForce", "true");

    DotNetPublish(DesktopProject, new DotNetPublishSettings
    {
        Configuration = configuration,
        OutputDirectory = output,
        MSBuildSettings = msbuild,
        ArgumentCustomization = args => WithVersion(args),
    });
}

// CI 的「构建与测试」作业：跨平台，不含桌面端（它在独立的 Windows 作业里编）
Task("Ci")
    .Description("CI 构建测试作业：构建 → 测试")
    .IsDependentOn("Build")
    .IsDependentOn("Test");

Task("Default")
    .Description("默认：Clean → Build → Test")
    .IsDependentOn("Clean")
    .IsDependentOn("Test");

RunTarget(target);
