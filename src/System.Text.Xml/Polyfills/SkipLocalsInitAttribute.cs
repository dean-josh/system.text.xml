#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices;

/// <summary>Polyfill: lets <c>[SkipLocalsInit]</c> compile on netstandard2.0 (the compiler recognises it by name).</summary>
[AttributeUsage(AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface |
                AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event, Inherited = false)]
internal sealed class SkipLocalsInitAttribute : Attribute
{
}
#endif
