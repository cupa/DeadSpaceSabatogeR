// Enables C# 9 'init' accessors; Unity's .NET Standard 2.1 profile doesn't ship this marker type.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
