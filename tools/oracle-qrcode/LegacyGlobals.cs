// 复刻旧 `Yuandl.ToolsApp/Usings.cs` 中「QRCode 相关文件实际用到」的那几条全局 using。
//
// 只取需要的一部分（旧清单共 17 条，其余与 QRCode 页无关）。
// ⚠️ WPF 那两个名字用**别名**而不是命名空间导入 —— 原因见 Oracle.csproj 头部注释。
global using System;
global using System.IO;
global using System.Linq;
global using CommunityToolkit.Mvvm.ComponentModel;
global using Yuandl.Common.Helper;
global using Yuandl.Entity.Models;

global using Color = System.Windows.Media.Color;
global using Colors = System.Windows.Media.Colors;
global using ColorConverter = System.Windows.Media.ColorConverter;
global using ValidationRule = System.Windows.Controls.ValidationRule;
global using ValidationResult = System.Windows.Controls.ValidationResult;
