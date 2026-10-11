// 旧 `BarCodeModel.cs` 顶部有 `using Yuandl.Extensions.Models;`（旧工程 `Yuandl.Extensions` 程序集
// 下的一个模型命名空间，页面本身并未真正用到其中任何类型）。
//
// 为了让该文件**原样**编译通过，这里给一个空命名空间占位。
// 只声明命名空间、不引入任何类型，因此不会给名字解析带来任何影响。
namespace Yuandl.Extensions.Models { }
