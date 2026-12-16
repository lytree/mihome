using System.Runtime.Versioning;

// 桌面端只发 win-x64（TFM 保持 net10.0 以避开 Windows SDK 投影，平台约束在程序集级别声明）
[assembly: SupportedOSPlatform("windows")]
