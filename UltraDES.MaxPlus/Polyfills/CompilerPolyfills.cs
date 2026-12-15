// Internal compiler polyfills that let the netstandard2.1 build use modern C# features
// (records with init accessors and collection expressions). They are compiled only on
// target frameworks where the runtime library does not already provide the types.

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Reserved for use by the compiler to track metadata for <c>init</c> accessors.
    /// </summary>
    /// <remarks>
    /// Polyfill of the type introduced in .NET 5; only compiled for targets older than .NET 5
    /// (netstandard2.1). It is internal and is never exposed by the public API.
    /// </remarks>
    internal static class IsExternalInit
    {
    }
}
#endif

#if !NET8_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Identifies the static factory method the compiler uses to build an instance of a
    /// collection type from a C# 12 collection expression.
    /// </summary>
    /// <remarks>
    /// Polyfill of the attribute introduced in .NET 8; only compiled for targets older than
    /// .NET 8 (netstandard2.1). It is internal and is never exposed by the public API.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface, Inherited = false)]
    internal sealed class CollectionBuilderAttribute : Attribute
    {
        /// <summary>Initializes the attribute.</summary>
        /// <param name="builderType">The type that declares the builder method.</param>
        /// <param name="methodName">The name of the builder method.</param>
        public CollectionBuilderAttribute(Type builderType, string methodName)
        {
            BuilderType = builderType;
            MethodName = methodName;
        }

        /// <summary>Gets the type that declares the builder method.</summary>
        public Type BuilderType { get; }

        /// <summary>Gets the name of the builder method.</summary>
        public string MethodName { get; }
    }
}
#endif
