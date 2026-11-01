using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 电脑管家 <c>smartshare.*</c> 的类型化门面。参数形状逐条对齐反编译的
/// <c>XiaomiPCManager2.Services.SmartShare/SmartShareService.cs</c>（A 级）；返回值解析统一走
/// <see cref="SmartShareJson"/>，因此数字/字符串、<c>result</c>/<c>{code,data}</c> 两种信封都能吃。
/// <para>
/// 只覆盖「设备互联」相关能力：设备/连接、平板协同（扩展屏）、投屏接收（Miracast）、耳机、
/// 通话协作、NFC、分布式相机、剪贴板同步、应用接续、远程文件管理。系统工具类
/// （清理/加速/驱动/商店）不在本门面内。
/// </para>
/// </summary>
public sealed partial class SmartShareGateway
{
    private readonly SmartShareBackend _backend;

    public SmartShareGateway(SmartShareBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public SmartShareBackend Backend => _backend;

    public SmartShareBackendState State => _backend.State;

    public string PipeName => _backend.Client.PipeName;

    // ---------------------------------------------------------------- 设备与连接

    /// <summary>
    /// 设备列表：优先 <c>deviceCenter.getDeviceList</c>，失败（未实现/旧宿主）时回落
    /// <c>connection.getDeviceList</c>，两者形状一致（<c>{devices:[…]}</c>）。
    /// </summary>
    public async Task<IReadOnlyList<SmartShareDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _backend.InvokeAsync(SmartShareMethods.GetDeviceList, null, cancellationToken).ConfigureAwait(false);
            return SmartShareJson.ParseDevices(result);
        }
        catch (InterconnectException)
        {
            var fallback = await _backend.InvokeAsync(SmartShareMethods.ConnectionGetDeviceList, null, cancellationToken).ConfigureAwait(false);
            return SmartShareJson.ParseDevices(fallback);
        }
    }

    public Task<bool> ConnectDeviceAsync(string idHash, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idHash);
        return InvokeOkAsync(SmartShareMethods.ConnectDevice, new JsonObject { ["idhash"] = idHash }, cancellationToken);
    }

    public Task<bool> DisconnectDeviceAsync(string idHash, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idHash);
        return InvokeOkAsync(SmartShareMethods.DisconnectDevice, new JsonObject { ["idhash"] = idHash }, cancellationToken);
    }

    public Task<bool> CancelConnectAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.CancelConnect, null, cancellationToken);

    /// <summary>切换列表里的当前设备（<c>connection.switchDeviceList</c>）。</summary>
    public Task<bool> SwitchDeviceAsync(string idHash, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idHash);
        return InvokeOkAsync(SmartShareMethods.SwitchDeviceList, new JsonObject { ["idhash"] = idHash }, cancellationToken);
    }

    public Task<bool> SetPinnedAsync(string deviceId, bool pinned, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.SetDevicePinned,
            new JsonObject { ["deviceId"] = deviceId, ["pinned"] = pinned },
            cancellationToken);
    }

    public Task<bool> RingAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(SmartShareMethods.StartRingingDevice, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    public Task<bool> StopRingAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(SmartShareMethods.StopRingingDevice, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    /// <summary>设备电量（返回体字段 <c>batteryLevel</c> 或裸数字）。</summary>
    public async Task<int?> GetBatteryLevelAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.GetDeviceBatteryLevel,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false);

        var level = SmartShareJson.ReadInt(result, -1, "batteryLevel", "battery_level");
        return level >= 0 ? level : null;
    }

    // ---------------------------------------------------------------- 文件互传（midrop）

    /// <summary>互传可发现设备（<c>midrop.getCachedDeviceList</c>）。</summary>
    public async Task<IReadOnlyList<MiDropDevice>> GetMiDropDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.GetCachedDeviceList, null, cancellationToken).ConfigureAwait(false);
        return MiDropProtocol.ParseDevices(result);
    }

    /// <summary>
    /// 发送文件（<c>midrop.createSendTask</c>）。参数形状逐条对齐
    /// <c>SmartShareService.CreateMiDropSendTask</c>（A 级）：<c>deviceId/selectedParentDir/type/files[]</c>，
    /// <c>selectedParentDir</c> 即使为空也带字段（原生就是这样构造的）。
    /// </summary>
    public Task<bool> CreateSendTaskAsync(
        string deviceId,
        IEnumerable<string> files,
        string? selectedParentDir = null,
        int type = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(files);

        var array = new JsonArray();
        foreach (var file in files)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(file);
            array.Add(file);
        }

        if (array.Count == 0)
        {
            throw new ArgumentException("至少需要一个文件路径。", nameof(files));
        }

        var parameters = new JsonObject
        {
            ["deviceId"] = deviceId,
            ["selectedParentDir"] = selectedParentDir ?? string.Empty,
            ["type"] = type,
            ["files"] = array,
        };

        return InvokeOkAsync(SmartShareMethods.CreateSendTask, parameters, cancellationToken);
    }

    /// <summary>右键菜单发送（<c>midrop.createSendTaskFromMenu</c>，只带 <c>deviceId</c>）。</summary>
    public Task<bool> CreateSendTaskFromMenuAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.CreateSendTaskFromMenu,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>
    /// 接收任务（<c>midrop.receiveTask</c>）。五元组来自 <c>taskArrived</c> 事件里的 task：
    /// <c>taskId/deviceId/fileCount/nounce/channel</c>（<c>nounce</c> 是原生拼写）。
    /// </summary>
    public Task<bool> ReceiveTaskAsync(
        int taskId,
        string deviceId,
        int fileCount,
        int nounce,
        int channel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        if (taskId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(taskId));
        }

        var parameters = new JsonObject
        {
            ["taskId"] = taskId,
            ["deviceId"] = deviceId,
            ["fileCount"] = fileCount,
            ["nounce"] = nounce,
            ["channel"] = channel,
        };

        return InvokeOkAsync(SmartShareMethods.ReceiveTask, parameters, cancellationToken);
    }

    /// <summary>拒绝任务（<c>midrop.rejectTask</c>，参数 <c>taskId/deviceId</c>）。</summary>
    public Task<bool> RejectTaskAsync(int taskId, string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        if (taskId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(taskId));
        }

        return InvokeOkAsync(
            SmartShareMethods.RejectTask,
            new JsonObject { ["taskId"] = taskId, ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>取消任务（<c>midrop.cancelTask</c>，参数 <c>deviceId/taskId/allTask</c>）。</summary>
    public Task<bool> CancelTaskAsync(
        string deviceId,
        int taskId,
        bool allTask = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        return InvokeOkAsync(
            SmartShareMethods.CancelTask,
            new JsonObject { ["deviceId"] = deviceId, ["taskId"] = taskId, ["allTask"] = allTask },
            cancellationToken);
    }

    /// <summary>取消所有设备的所有任务（<c>midrop.cancelAllTaskOfAllDevice</c>，无参数）。</summary>
    public Task<bool> CancelAllTasksAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.CancelAllTasks, null, cancellationToken);

    /// <summary>
    /// 任务状态快照（<c>midrop.task.status.get</c>）。原生该 RPC **不传参数**、返回整张 <c>statuses[]</c>；
    /// 这里按 <c>deviceId</c>/<c>taskId</c> 做客户端过滤（与 <c>xpmcli</c> 的过滤语义一致）。
    /// </summary>
    public async Task<IReadOnlyList<MiDropTaskStatus>> GetTaskStatusesAsync(
        string? deviceId = null,
        int? taskId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.TaskStatusGet, null, cancellationToken).ConfigureAwait(false);
        var list = MiDropProtocol.ParseStatuses(result);
        return Filter(list, deviceId, taskId, static item => item.DeviceId, static item => item.TaskId);
    }

    /// <summary>任务进度快照（<c>midrop.task.progress.get</c>，同样无参数、返回 <c>progresses[]</c>）。</summary>
    public async Task<IReadOnlyList<MiDropTaskProgress>> GetTaskProgressesAsync(
        string? deviceId = null,
        int? taskId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.TaskProgressGet, null, cancellationToken).ConfigureAwait(false);
        var list = MiDropProtocol.ParseProgresses(result);
        return Filter(list, deviceId, taskId, static item => item.DeviceId, static item => item.TaskId);
    }

    /// <summary>发现开关状态（<c>midrop.getDeviceDiscoveryStatus</c>，宿主返回裸整数；B 级，参数形状未实测）。</summary>
    public async Task<int?> GetDiscoveryStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.GetDeviceDiscoveryStatus, null, cancellationToken).ConfigureAwait(false);
        var node = SmartShareJson.Unwrap(result);
        return SmartShareJson.TryReadInt32(node, out var status) ? status : null;
    }

    /// <summary>是否同账号设备（<c>midrop.isDeviceSameAccount</c>，参数 <c>deviceId</c>）。</summary>
    public async Task<bool?> IsDeviceSameAccountAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.IsDeviceSameAccount,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false);

        return ReadOptionalToggle(result, "sameAccount", "isSameAccount", "sameAccountDevice");
    }

    /// <summary>本机在互传里的设备名（<c>midrop.getDeviceName</c>，无参数）。</summary>
    public async Task<string?> GetDeviceNameAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.GetDeviceName, null, cancellationToken).ConfigureAwait(false);
        return ReadTextOrField(result, "deviceName");
    }

    /// <summary>设置本机设备名（<c>midrop.setDeviceName</c>，参数 <c>deviceName</c>）。</summary>
    public Task<bool> SetDeviceNameAsync(string deviceName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);
        return InvokeOkAsync(
            SmartShareMethods.SetDeviceName,
            new JsonObject { ["deviceName"] = deviceName },
            cancellationToken);
    }

    /// <summary>接收目录（<c>midrop.getDownloadFolder</c>，无参数）。</summary>
    public async Task<string?> GetDownloadFolderAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.GetDownloadFolder, null, cancellationToken).ConfigureAwait(false);
        return ReadTextOrField(result, "downloadFolder");
    }

    /// <summary>设置接收目录（<c>midrop.setDownloadFolder</c>，参数 <c>downloadFolder</c>）。</summary>
    public Task<bool> SetDownloadFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return InvokeOkAsync(
            SmartShareMethods.SetDownloadFolder,
            new JsonObject { ["downloadFolder"] = folder },
            cancellationToken);
    }

    /// <summary>打开接收目录（<c>midrop.downloadFileExplorer</c>，无参数）。</summary>
    public Task<bool> OpenDownloadFolderAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.OpenDownloadFolder, null, cancellationToken);

    /// <summary>打开投屏设置（<c>midrop.openMiracastExplorer</c>，无参数）。</summary>
    public Task<bool> OpenMiracastSettingsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.OpenMiracastSettings, null, cancellationToken);

    /// <summary>用默认程序打开最近收到的文件（<c>midrop.executeFile</c>，无参数）。</summary>
    public Task<bool> ExecuteLastReceivedFileAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ExecuteLastReceivedFile, null, cancellationToken);

    // ---------------------------------------------------------------- 平板协同（扩展屏）

    public Task<bool> StartPadShareAsync(string deviceId, bool canPreemptOther = true, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.PadShareStart,
            new JsonObject { ["deviceId"] = deviceId, ["canPreemptOther"] = canPreemptOther },
            cancellationToken);
    }

    public Task<bool> ExitPadShareAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(SmartShareMethods.PadShareExit, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    public async Task<bool> IsPadShareRunningAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.PadShareIsRunning, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, "running", "isRunning", "state");
    }

    public Task<bool> SetPadShareMonitorPositionAsync(int position, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PadShareSetMonitorPosition,
            new JsonObject { ["position"] = position },
            cancellationToken);

    public async Task<int> GetPadShareMonitorPositionAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.PadShareGetMonitorPosition, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadInt(result, 0, "position", "index");
    }

    /// <summary>确认键鼠共享（平板触控接管前的确认弹窗）。</summary>
    public Task<bool> ConfirmPadShareMouseAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.PadShareConfirmMouse,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken);
    }

    /// <summary>投屏到平板（<c>padshare.coop.dropToPad</c>）：<c>projectStatus</c> 用 <see cref="PadCooperationMode"/>。</summary>
    public Task<bool> StartPadCooperationAsync(string deviceId, PadCooperationMode mode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.PadCoopDropToPad,
            new JsonObject { ["deviceId"] = deviceId, ["projectStatus"] = (int)mode },
            cancellationToken);
    }

    public Task<bool> StopPadCooperationAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(SmartShareMethods.PadCoopCastExit, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    public async Task<PadCooperationMode> GetPadCooperationModeAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.PadCoopGetCurMode,
            new JsonObject { ["deviceId"] = deviceId },
            cancellationToken).ConfigureAwait(false);

        var mode = SmartShareJson.ReadInt(result, (int)PadCooperationMode.OneMonitor, "mode");
        return Enum.IsDefined(typeof(PadCooperationMode), mode)
            ? (PadCooperationMode)mode
            : PadCooperationMode.OneMonitor;
    }

    // ---------------------------------------------------------------- 投屏接收（Miracast）

    public async Task<IReadOnlyList<MiracastWindowInfo>> GetMiracastWindowsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.MiracastGetWindowList, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ParseMiracastWindows(result);
    }

    public Task<bool> StartMiracastAsync(
        string idHash,
        MiracastProjectionMode mode,
        ulong? selectWindow = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idHash);
        var parameters = new JsonObject
        {
            ["idhash"] = idHash,
            ["mode"] = (int)mode,
        };

        if (selectWindow is > 0)
        {
            parameters["selectWindow"] = (long)selectWindow.Value;
        }

        return InvokeOkAsync(SmartShareMethods.MiracastStart, parameters, cancellationToken);
    }

    public Task<bool> SwitchMiracastModeAsync(
        MiracastProjectionMode mode,
        ulong? selectWindow = null,
        CancellationToken cancellationToken = default)
    {
        var parameters = new JsonObject { ["mode"] = (int)mode };
        if (selectWindow is > 0)
        {
            parameters["selectWindow"] = (long)selectWindow.Value;
        }

        return InvokeOkAsync(SmartShareMethods.MiracastSwitchMode, parameters, cancellationToken);
    }

    public Task<bool> StopMiracastAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.MiracastStop, null, cancellationToken);

    public Task<bool> CancelMiracastAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.MiracastCancel, null, cancellationToken);

    public Task<bool> InputMiracastVerifyCodeAsync(string verifyCode, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.MiracastInputVerifyCode,
            new JsonObject { ["verifyCode"] = verifyCode ?? string.Empty },
            cancellationToken);

    public Task<bool> NotifyMiracastVerifyCodeTimeoutAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.MiracastVerifyCodeTimeout, null, cancellationToken);

    public Task<bool> UpdateMiracastDriverAsync(string idHash, bool cancel, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idHash);
        return InvokeOkAsync(
            SmartShareMethods.MiracastUpdateDriver,
            new JsonObject { ["idhash"] = idHash, ["cancel"] = cancel },
            cancellationToken);
    }

    // ---------------------------------------------------------------- 剪贴板 / 接续 / 远程文件

    public async Task<bool> GetClipboardSyncSwitchAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.ClipboardGetSwitch, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, "enabled");
    }

    public Task<bool> SetClipboardSyncSwitchAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardSetSwitch,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);

    public Task<bool> OpenSmartClipboardAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.OpenSmartClipboard, null, cancellationToken);

    // ---------------------------------------------------- 剪贴板粘贴链（A 级，SmartShareRpcClient.cs:89–179）
    // 参数形状对齐 XiaomiClipboard 的 RPC 客户端：seq/device 同时下发 snake_case 与 camelCase 两套键。

    /// <summary>把本机剪贴板条目发到设备（<c>clipboardSync.startCopy</code>）。</summary>
    public Task<bool> StartClipboardCopyAsync(int seqId, string deviceId, CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardStartCopy, BuildSeqDeviceParameters(seqId, deviceId), cancellationToken);

    /// <summary>把设备上的剪贴板条目拉到本机剪贴板（<c>clipboardSync.startPaste</code>）。</summary>
    public Task<bool> StartClipboardPasteAsync(int seqId, string deviceId, CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardStartPaste, BuildSeqDeviceParameters(seqId, deviceId), cancellationToken);

    /// <summary>取消进行中的粘贴（<c>clipboardSync.cancelPaste</code>，无参数）。</summary>
    public Task<bool> CancelClipboardPasteAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardCancelPaste, null, cancellationToken);

    /// <summary>显示/收起原生剪贴板列表（<c>clipboardSync.showClipboardList</code>，参数 <c>open</code>）。</summary>
    public Task<bool> ShowClipboardListAsync(bool open = true, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardShowList,
            new JsonObject { ["open"] = open },
            cancellationToken);

    /// <summary>删除列表项（<c>clipboardSync.deleteListItem</code>）。</summary>
    public Task<bool> DeleteClipboardItemAsync(int seqId, string deviceId, CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardDeleteItem, BuildSeqDeviceParameters(seqId, deviceId), cancellationToken);

    /// <summary>在远端打开条目里的链接（<c>clipboardSync.openRemoteUrl</code>）。</summary>
    public Task<bool> OpenClipboardRemoteUrlAsync(int seqId, string deviceId, CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardOpenRemoteUrl, BuildSeqDeviceParameters(seqId, deviceId), cancellationToken);

    /// <summary>
    /// 上报本机剪贴板数据（<c>clipboardSync.setClipboardData</code>）。参数形状 A 级：
    /// <c>{eventId, deviceId, deviceName, fileName, source, cutoff, p2p}</c>。
    /// </summary>
    public Task<bool> SetClipboardDataAsync(
        int eventId,
        string deviceId,
        string deviceName,
        string fileName,
        ClipboardItemSource source = ClipboardItemSource.Local,
        bool cutoff = false,
        bool p2p = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        return InvokeOkAsync(
            SmartShareMethods.ClipboardSetData,
            new JsonObject
            {
                ["eventId"] = eventId,
                ["deviceId"] = deviceId,
                ["deviceName"] = deviceName ?? string.Empty,
                ["fileName"] = fileName ?? string.Empty,
                ["source"] = (int)source,
                ["cutoff"] = cutoff,
                ["p2p"] = p2p,
            },
            cancellationToken);
    }

    /// <summary>停止接收剪贴板文件（<c>clipboardSync.stopReceiveFile</code>，无参数）。</summary>
    public Task<bool> StopReceiveClipboardFileAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardStopReceiveFile, null, cancellationToken);

    /// <summary>关闭提示（<c>clipboardSync.disableTip</code>，无参数）。</summary>
    public Task<bool> DisableClipboardTipAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.ClipboardDisableTip, null, cancellationToken);

    /// <summary>上报通道错误（<c>clipboardSync.channelError</code>，参数 <c>errorCode</c>）。</summary>
    public Task<bool> ReportClipboardChannelErrorAsync(int errorCode, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardChannelError,
            new JsonObject { ["errorCode"] = errorCode },
            cancellationToken);

    /// <summary>
    /// 上报同步结果（<c>clipboardSync.dataSyncNotify</code>）。参数 A 级：
    /// <c>{actionResult, errorType, seq_id/seqId, device_id/deviceId}</c>。
    /// </summary>
    public Task<bool> NotifyClipboardDataSyncAsync(
        int actionResult,
        int errorType,
        int seqId,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var parameters = new JsonObject
        {
            ["actionResult"] = actionResult,
            ["errorType"] = errorType,
        };
        AddSeqDeviceParameters(parameters, seqId, deviceId);

        return InvokeOkAsync(SmartShareMethods.ClipboardDataSyncNotify, parameters, cancellationToken);
    }

    /// <summary>冲突提示（<c>clipboardSync.conflictToastTip</code>，参数 <c>eventId/deviceId</c>）。</summary>
    public Task<bool> ShowClipboardConflictTipAsync(int eventId, string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        return InvokeOkAsync(
            SmartShareMethods.ClipboardConflictToastTip,
            new JsonObject { ["eventId"] = eventId, ["deviceId"] = deviceId },
            cancellationToken);
    }

    // ---------------------------------------------------- 剪贴板快捷键 / 托盘 / 进度（B 级：仅有宿主方法名）
    // 这 7 个方法在反编译里没有客户端调用点，参数形状按同类事件字段与命名推断，未实测。

    /// <summary>打开剪贴板的快捷键（B 级）。</summary>
    public async Task<string?> GetClipboardShortcutAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.ClipboardGetShortcutKey, null, cancellationToken).ConfigureAwait(false);
        return ReadTextOrField(result, "shortcutKey") ?? ReadTextOrField(result, "shortcut");
    }

    /// <summary>修改打开剪贴板的快捷键（B 级，参数按 <c>shortcutKey</c> 推断）。</summary>
    public Task<bool> UpdateClipboardShortcutAsync(string shortcutKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutKey);

        return InvokeOkAsync(
            SmartShareMethods.ClipboardUpdateShortcutKey,
            new JsonObject { ["shortcutKey"] = shortcutKey },
            cancellationToken);
    }

    /// <summary>校验快捷键是否可用（B 级）。</summary>
    public async Task<bool?> CheckClipboardShortcutAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.ClipboardCheckShortcut, null, cancellationToken).ConfigureAwait(false);
        return ReadOptionalToggle(result, "available", "enabled", "valid", "ok");
    }

    /// <summary>托盘图标是否显示（B 级）。</summary>
    public async Task<bool?> GetClipboardTrayIconVisibleAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.ClipboardGetTrayIconVisible, null, cancellationToken).ConfigureAwait(false);
        return ReadOptionalToggle(result, "visible", "trayIconVisible", "enabled");
    }

    /// <summary>设置托盘图标显示（B 级，参数按 <c>visible</c> 推断）。</summary>
    public Task<bool> SetClipboardTrayIconVisibleAsync(bool visible, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardSetTrayIconVisible,
            new JsonObject { ["visible"] = visible },
            cancellationToken);

    /// <summary>
    /// 上报同步进度（B 级）。字段名与 <c>clipboardSync.transferProgress</c> 事件一致
    /// （<c>eventId/currentSize/totalSize</c>，事件侧为 A 级）。
    /// </summary>
    public Task<bool> SyncClipboardProgressAsync(
        int eventId,
        long currentSize,
        long totalSize,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardSyncProgress,
            BuildProgressParameters(eventId, currentSize, totalSize),
            cancellationToken);

    /// <summary>更新传输进度（B 级，字段同 <see cref="SyncClipboardProgressAsync"/>）。</summary>
    public Task<bool> UpdateClipboardTransferProgressAsync(
        int eventId,
        long currentSize,
        long totalSize,
        CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.ClipboardUpdateTransferProgress,
            BuildProgressParameters(eventId, currentSize, totalSize),
            cancellationToken);

    /// <summary>关闭剪贴板提示横幅（<c>relayBox.disableClipBoardMsg</code>，A 级，无参数）。</summary>
    public Task<bool> DisableClipboardMessageAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.DisableClipboardMessage, null, cancellationToken);

    /// <summary>让宿主打开指定链接（<c>relayBox.openUrl</code>，B 级，参数按 <c>url</c> 推断）。</summary>
    public Task<bool> OpenUrlAsync(string url, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        return InvokeOkAsync(SmartShareMethods.OpenUrl, new JsonObject { ["url"] = url }, cancellationToken);
    }

    // ---------------------------------------------------- 本机显示 / 省电（扩展屏支撑，B 级为主）

    /// <summary>
    /// 本机显示设置（<c>system.display.getSettings</c>）。宿主的 <c>resolutions[]</c>/<c>current</c>/
    /// <c>scalePercent</c>/<c>scaleOptions</c> 决定了扩展屏可用规格；字段名来自宿主字符串表（B 级）。
    /// </summary>
    public async Task<DisplaySettings> GetDisplaySettingsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.SystemDisplayGetSettings, null, cancellationToken).ConfigureAwait(false);
        return DisplayProtocol.ParseSettings(result);
    }

    /// <summary>切换本机分辨率（<c>system.display.setResolution</c>，参数 <c>width</c>/<c>height</c>[/<c>frequency</c>]，B 级）。</summary>
    public Task<bool> SetDisplayResolutionAsync(
        int width,
        int height,
        int? frequency = null,
        CancellationToken cancellationToken = default)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        var parameters = new JsonObject { ["width"] = width, ["height"] = height };
        if (frequency is > 0)
        {
            parameters["frequency"] = frequency.Value;
        }

        return InvokeOkAsync(SmartShareMethods.SystemDisplaySetResolution, parameters, cancellationToken);
    }

    /// <summary>切换本机缩放百分比（<c>system.display.setScale</c>，参数 <c>scalePercent</c>，B 级）。</summary>
    public Task<bool> SetDisplayScaleAsync(int scalePercent, CancellationToken cancellationToken = default)
    {
        if (scalePercent <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scalePercent));
        }

        return InvokeOkAsync(
            SmartShareMethods.SystemDisplaySetScale,
            new JsonObject { ["scalePercent"] = scalePercent },
            cancellationToken);
    }

    /// <summary>让宿主打开 Windows 显示设置（<c>system.openDisplaySettings</code>，A 级，无参数）。</summary>
    public Task<bool> OpenDisplaySettingsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.SystemOpenDisplaySettings, null, cancellationToken);

    /// <summary>
    /// 同步本机省电模式到宿主（<c>power.setBatteryPowerSaveMode</code>，参数 <c>powerSaveMode</c>，A 级）。
    /// 手机端据此显示 PC 的省电状态（跨设备低电量提醒的同族状态）。
    /// </summary>
    public Task<bool> SetBatteryPowerSaveModeAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PowerSetBatteryPowerSaveMode,
            new JsonObject { ["powerSaveMode"] = enabled },
            cancellationToken);

    /// <summary>设置省电模式（<c>power.setPowerSaveMode</code>，B 级，参数按同族 <c>powerSaveMode</c> 推断）。</summary>
    public Task<bool> SetPowerSaveModeAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.PowerSetPowerSaveMode,
            new JsonObject { ["powerSaveMode"] = enabled },
            cancellationToken);

    public async Task<bool> GetHandoffSwitchAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.HandoffGetSwitch, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, "on");
    }

    public Task<bool> SetHandoffSwitchAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.HandoffSetSwitch,
            new JsonObject { ["on"] = enabled },
            cancellationToken);

    public Task<bool> GetRemoteFileManagementAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.GetRemoteFileManagement, ["enabled"], cancellationToken);

    public Task<bool> SetRemoteFileManagementAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.SetRemoteFileManagement,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);

    public Task<bool> GetShowNotificationAsync(CancellationToken cancellationToken = default)
        => ReadToggleAsync(SmartShareMethods.GetShowNotification, ["enabled", "show", "on"], cancellationToken);

    public Task<bool> SetShowNotificationAsync(bool enabled, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.SetShowNotification,
            new JsonObject { ["enabled"] = enabled },
            cancellationToken);

    // ---------------------------------------------------------------- 耳机

    public Task<bool> ConnectEarphoneAsync(int localId, CancellationToken cancellationToken = default)
        => InvokeEarphoneAsync(SmartShareMethods.EarphoneConnect, localId, new JsonObject { ["localId"] = localId }, cancellationToken);

    public Task<bool> DisconnectEarphoneAsync(int localId, CancellationToken cancellationToken = default)
        => InvokeEarphoneAsync(SmartShareMethods.EarphoneDisconnect, localId, new JsonObject { ["localId"] = localId }, cancellationToken);

    public Task<bool> UnpairEarphoneAsync(int localId, CancellationToken cancellationToken = default)
        => InvokeEarphoneAsync(SmartShareMethods.EarphoneUnpair, localId, new JsonObject { ["localId"] = localId }, cancellationToken);

    public Task<bool> RetryEarphoneAsync(int localId, CancellationToken cancellationToken = default)
        => InvokeEarphoneAsync(SmartShareMethods.EarphoneRetry, localId, new JsonObject { ["localId"] = localId }, cancellationToken);

    public Task<bool> ReloadAllPodsAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.EarphoneReloadAllPods, null, cancellationToken);

    /// <summary>
    /// 降噪 / 通透 / 关闭：三个方法各自独立，参数是 <c>{id: localId}</c>；
    /// 返回操作码 100 表示成功（<c>SmartShareProtocol.IsEarphoneOperationSuccessful</c>）。
    /// </summary>
    public async Task<bool> SetEarphoneNoiseModeAsync(
        int localId,
        EarphoneNoiseMode mode,
        CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);

        var method = mode switch
        {
            EarphoneNoiseMode.Transparency => SmartShareMethods.EarphoneSetTransparencyMode,
            EarphoneNoiseMode.NoiseCancellation => SmartShareMethods.EarphoneSetNoiseCancellationMode,
            EarphoneNoiseMode.Close => SmartShareMethods.EarphoneSetCloseMode,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported earphone noise mode."),
        };

        var result = await _backend.InvokeAsync(
            method,
            new JsonObject { ["id"] = localId },
            cancellationToken).ConfigureAwait(false);

        var code = SmartShareJson.ParseEarphoneOperationCode(result);
        return SmartShareJson.IsEarphoneOperationSuccess(code);
    }

    public async Task<bool> GetEarphoneAutoConnectSupportedAsync(int localId, CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.EarphoneIsAutoFlowSupported,
            new JsonObject { ["localId"] = localId },
            cancellationToken).ConfigureAwait(false);

        return SmartShareJson.ReadToggle(result, "support");
    }

    public async Task<bool> GetEarphoneAutoConnectEnabledAsync(int localId, CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        var result = await _backend.InvokeAsync(
            SmartShareMethods.EarphoneIsAutoFlowEnabled,
            new JsonObject { ["localId"] = localId },
            cancellationToken).ConfigureAwait(false);

        return SmartShareJson.ReadToggle(result, "enable");
    }

    /// <summary>设置后回读确认（与原生 <c>SetEarphoneAutoConnectEnabledAsync</c> 一致）。</summary>
    public async Task<bool> SetEarphoneAutoConnectEnabledAsync(
        int localId,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        EnsurePositiveLocalId(localId);
        var accepted = await InvokeOkAsync(
            SmartShareMethods.EarphoneEnableAutoFlow,
            new JsonObject { ["localId"] = localId, ["enable"] = enabled },
            cancellationToken).ConfigureAwait(false);

        if (!accepted)
        {
            return false;
        }

        return await GetEarphoneAutoConnectEnabledAsync(localId, cancellationToken).ConfigureAwait(false) == enabled;
    }

    // ---------------------------------------------------------------- 通话协作

    public Task<bool> InitTelephoneAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.TelephoneInit, null, cancellationToken);

    public Task<bool> UninitTelephoneAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.TelephoneUninit, null, cancellationToken);

    public Task<bool> AnswerTelephoneAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokeTelephoneOperationAsync(SmartShareMethods.TelephoneAnswer, deviceId, cancellationToken);

    public Task<bool> RejectTelephoneAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokeTelephoneOperationAsync(SmartShareMethods.TelephoneReject, deviceId, cancellationToken);

    public Task<bool> HangupTelephoneAsync(string deviceId, CancellationToken cancellationToken = default)
        => InvokeTelephoneOperationAsync(SmartShareMethods.TelephoneHangup, deviceId, cancellationToken);

    public Task<bool> SetTelephoneSilenceAsync(string deviceId, bool silence, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.TelephoneSilence,
            new JsonObject { ["deviceId"] = deviceId, ["silence"] = silence },
            cancellationToken);
    }

    public Task<bool> ReleaseTelephoneReplyAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.TelephoneReleaseReply, null, cancellationToken);

    public Task<bool> SendTelephoneCallStateAsync(
        string deviceId,
        string address,
        TelephoneCallState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.TelephoneCallState,
            new JsonObject { ["deviceId"] = deviceId, ["address"] = address ?? string.Empty, ["callState"] = (int)state },
            cancellationToken);
    }

    public Task<bool> SendTelephoneCallInfoAsync(
        string deviceId,
        string address,
        string contactName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(
            SmartShareMethods.TelephoneCallInfo,
            new JsonObject
            {
                ["deviceId"] = deviceId,
                ["address"] = address ?? string.Empty,
                ["contactName"] = contactName ?? string.Empty,
            },
            cancellationToken);
    }

    // ---------------------------------------------------------------- NFC / 分布式相机 / 网络协同

    public Task<bool> ReceiveNfcTouchFilesAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.NfcReceiveTouchFiles, null, cancellationToken);

    public Task<bool> RejectNfcTouchFilesAsync(CancellationToken cancellationToken = default)
        => InvokeOkAsync(SmartShareMethods.NfcRejectTouchFiles, null, cancellationToken);

    public async Task<IReadOnlyList<CameraCooperationCamera>> GetCamerasAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.CameraGetList, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ParseCameras(result);
    }

    public Task<bool> SelectCombinedCameraAsync(
        string cameraId,
        string facing,
        bool selected,
        bool reset,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        return InvokeOkAsync(
            SmartShareMethods.CameraSelectCombined,
            new JsonObject
            {
                ["cameraId"] = cameraId,
                ["facing"] = facing ?? string.Empty,
                ["isSelected"] = selected,
                ["isReset"] = reset,
            },
            cancellationToken);
    }

    public Task<bool> ConnectNetCollabAsync(string deviceId, int phoneAutoConn = 0, int? mode = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        var parameters = new JsonObject
        {
            ["devId"] = deviceId,
            ["phoneAutoConn"] = phoneAutoConn,
        };

        if (mode is not null)
        {
            parameters["mode"] = mode.Value;
        }

        return InvokeOkAsync(
            mode is null ? SmartShareMethods.NetCollabConnect : SmartShareMethods.NetCollabConnectWithMode,
            parameters,
            cancellationToken);
    }

    public Task<bool> DisconnectNetCollabAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(SmartShareMethods.NetCollabDisconnect, new JsonObject { ["devId"] = deviceId }, cancellationToken);
    }

    public async Task<bool> GetAutoConnectCarAsync(CancellationToken cancellationToken = default)
    {
        var result = await _backend.InvokeAsync(SmartShareMethods.NetCollabGetAutoConnectCar, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, "state");
    }

    public Task<bool> SetAutoConnectCarAsync(bool autoConnected, CancellationToken cancellationToken = default)
        => InvokeOkAsync(
            SmartShareMethods.NetCollabSetAutoConnectCar,
            new JsonObject { ["autoConnected"] = autoConnected },
            cancellationToken);

    // ---------------------------------------------------------------- 特性开关（透传）

    public Task<JsonNode?> GetAllFeatureSettingsAsync(CancellationToken cancellationToken = default)
        => _backend.InvokeAsync(SmartShareMethods.GetAllFeatureSettings, null, cancellationToken);

    public Task<JsonNode?> GetFeatureSettingAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _backend.InvokeAsync(SmartShareMethods.GetFeatureSetting, new JsonObject { ["key"] = key }, cancellationToken);
    }

    public Task<JsonNode?> SetFeatureSettingAsync(string key, bool enabled, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _backend.InvokeAsync(
            SmartShareMethods.SetFeatureSetting,
            new JsonObject { ["key"] = key, ["enabled"] = enabled },
            cancellationToken);
    }

    // ---------------------------------------------------------------- 内部

    private async Task<bool> ReadToggleAsync(string method, string[] names, CancellationToken cancellationToken)
    {
        var result = await _backend.InvokeAsync(method, null, cancellationToken).ConfigureAwait(false);
        return SmartShareJson.ReadToggle(result, names);
    }

    private Task<bool> InvokeTelephoneOperationAsync(string method, string deviceId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return InvokeOkAsync(method, new JsonObject { ["deviceId"] = deviceId }, cancellationToken);
    }

    private Task<bool> InvokeEarphoneAsync(string method, int localId, JsonObject parameters, CancellationToken cancellationToken)
    {
        EnsurePositiveLocalId(localId);
        return InvokeOkAsync(method, parameters, cancellationToken);
    }

    private static void EnsurePositiveLocalId(int localId)
    {
        if (localId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(localId));
        }
    }

    /// <summary>调用并视为成功（<see cref="SmartShareBackend.InvokeAsync"/> 失败即抛异常）。</summary>
    private async Task<bool> InvokeOkAsync(string method, JsonNode? parameters, CancellationToken cancellationToken)
    {
        await _backend.InvokeAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// seq/device 参数同时带 snake_case 与 camelCase 两套键（A 级，逐字对齐
    /// <c>XiaomiClipboard.SmartShareRpcClient.BuildSeqDeviceParams</c>）。
    /// </summary>
    private static JsonObject BuildSeqDeviceParameters(int seqId, string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        var parameters = new JsonObject();
        AddSeqDeviceParameters(parameters, seqId, deviceId);
        return parameters;
    }

    private static void AddSeqDeviceParameters(JsonObject parameters, int seqId, string deviceId)
    {
        parameters["seq_id"] = seqId;
        parameters["seqId"] = seqId;
        parameters["device_id"] = deviceId;
        parameters["deviceId"] = deviceId;
    }

    private static JsonObject BuildProgressParameters(int eventId, long currentSize, long totalSize)
        => new()
        {
            ["eventId"] = eventId,
            ["currentSize"] = currentSize,
            ["totalSize"] = totalSize,
        };

    /// <summary>任务快照的客户端过滤（<c>deviceId</c> 支持十进制/十六进制，与 <c>TryParseRpcDeviceId</c> 一致）。</summary>
    private static IReadOnlyList<T> Filter<T>(
        IReadOnlyList<T> items,
        string? deviceId,
        int? taskId,
        Func<T, uint> deviceSelector,
        Func<T, int> taskSelector)
    {
        if (string.IsNullOrWhiteSpace(deviceId) && taskId is null)
        {
            return items;
        }

        var filtered = new List<T>(items.Count);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(deviceId) && !MatchesDevice(deviceSelector(item), deviceId))
            {
                continue;
            }

            if (taskId is { } wanted && taskSelector(item) != wanted)
            {
                continue;
            }

            filtered.Add(item);
        }

        return filtered;
    }

    private static bool MatchesDevice(uint id, string deviceId)
        => MiDropProtocol.TryParseRpcDeviceId(deviceId, out var parsed)
            ? parsed == id
            : string.Equals(
                id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                deviceId.Trim(),
                StringComparison.Ordinal);

    /// <summary>三态布尔（字段缺失时返回 null，而不是 false）。</summary>
    private static bool? ReadOptionalToggle(JsonNode? payload, params string[] names)
    {
        var node = SmartShareJson.Unwrap(payload);
        if (node is JsonValue && SmartShareJson.TryReadBooleanNode(node, out var direct))
        {
            return direct;
        }

        if (node is JsonObject obj)
        {
            foreach (var name in names)
            {
                if (obj[name] is { } value && SmartShareJson.TryReadBooleanNode(value, out var result))
                {
                    return result;
                }
            }
        }

        return null;
    }

    /// <summary>字符串结果：裸字符串或 <c>{字段: "…"}</c> 两种形状。</summary>
    private static string? ReadTextOrField(JsonNode? payload, string field)
    {
        var node = SmartShareJson.Unwrap(payload);
        var text = node is JsonObject obj
            ? SmartShareJson.ReadString(obj[field])
            : SmartShareJson.ReadString(node);

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
