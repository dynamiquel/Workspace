using System.Runtime.CompilerServices;
using Xunit;

namespace Workspace.TestServer;

/// <summary>A fact that needs real p4d and p4 binaries; skipped (not failed) when either is missing.</summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = TestTools.MissingBinariesReason;
    }
}
