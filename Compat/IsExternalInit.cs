using System.Runtime.CompilerServices;

// record struct / init 访问器在 .NET Framework 4.8 上需要这个标记类型。
// 核心库（net48 目标）自带一份，这里是 Windows 应用工程自己的那一份 ——
// 两者位于不同程序集，不会冲突。
//
// 注意：核心库已排除在 net8.0 目标下编译此标记（现代 .NET 内置支持），
// 所以 macOS 版不需要它。
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
