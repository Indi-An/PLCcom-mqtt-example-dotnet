// Polyfill for C# records / init-only setters on .NET Framework (net48/net472), where
// System.Runtime.CompilerServices.IsExternalInit is not part of the BCL. Empty on modern .NET,
// which already defines this type.
#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
#endif
