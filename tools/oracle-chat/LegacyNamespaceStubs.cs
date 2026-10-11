// 旧 `ChatAIProvider.cs` 里有两处从未被使用的 using（`using NetTaste;` / `using Azure;`）。
// 缺失命名空间是**编译错误**而不是警告，为了让旧文件一个字不改地编译进来，
// 这里补两个同名空命名空间 —— 这是"原样编译"的入场券，不是给旧实现打补丁。
//
// 单独放一个文件而不是塞进 Program.cs：Program.cs 用了文件范围的命名空间
// （`namespace ChatOracle;`），而它必须位于文件中所有其他成员之前，装不下别的命名空间块。

namespace NetTaste
{
}

namespace Azure
{
}
