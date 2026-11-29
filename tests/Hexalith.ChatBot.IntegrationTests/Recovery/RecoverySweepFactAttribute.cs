using System.Runtime.CompilerServices;

using Xunit.v3;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Marks a compatibility entry point for the shared live recovery sweep.</summary>
[XunitTestCaseDiscoverer(typeof(RecoverySweepFactDiscoverer))]
internal sealed class RecoverySweepFactAttribute : FactAttribute
{
    /// <summary>Initializes the fact with compiler-supplied source information.</summary>
    /// <param name="sourceFilePath">The source file of the test method.</param>
    /// <param name="sourceLineNumber">The source line of the test method.</param>
    public RecoverySweepFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
    }
}
