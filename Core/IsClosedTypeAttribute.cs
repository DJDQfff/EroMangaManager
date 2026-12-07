#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>
/// <c>closed</c> 类型修饰符的运行时标记。
/// </summary>
/// <remarks>
/// <para>
/// <c>closed</c>（闭合类型）是随 .NET 11 / C# 15 引入的语法：编译器保证派生类型集合固定，
/// 因此对它做 switch 时不需要 default 分支，漏掉分支会报 CS8509。
/// </para>
/// <para>
/// 编译器只要求存在这个特性类型，并不依赖运行时的具体实现，
/// 所以目标框架是 net10.0 时用本文件补一个即可。目标是 net11.0 及以上时，
/// 该类型由 BCL 提供，本文件整体不参与编译（避免与 BCL 重名）。
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = false, Inherited = false)]
internal sealed class IsClosedTypeAttribute : Attribute;
#endif
