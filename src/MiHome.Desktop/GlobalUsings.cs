// 由 WinUI 3 → WPF（2026-11-18）→ AwAUI（2026-12-16）后的类型映射：
// 服务层与 ViewModel 沿用原调用点，只需要换掉命名空间里的类型。
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Net.Http;
global using System.Threading;
global using System.Threading.Tasks;

global using DispatcherQueue = MiHome.Desktop.Services.UiDispatcher;
global using DispatcherQueueTimer = MiHome.Desktop.Services.UiTimer;
