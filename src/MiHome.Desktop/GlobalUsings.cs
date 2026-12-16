// 由 WinUI 3 迁到 WPF（2026-11-18）后的类型映射：
// 服务层与 ViewModel 沿用原调用点，只需要换掉命名空间里的类型。
//
// 注意：这里不导入 System.Windows.* 命名空间 —— System.IO.Path 与 System.Windows.Shapes.Path
// 同名，全局导入会让所有 Path.Combine 失效；WPF 命名空间由各文件自己按需 using。
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Net.Http;
global using System.Threading;
global using System.Threading.Tasks;

global using DispatcherQueue = MiHome.Desktop.Services.UiDispatcher;
global using DispatcherQueueTimer = MiHome.Desktop.Services.UiTimer;
global using Visibility = System.Windows.Visibility;
