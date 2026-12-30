using System.Runtime.CompilerServices;
using Xunit.v3;

namespace Aero.E2E.Tests.Support;

/// <summary>
/// A browser test. Skipped, not failed, when no stack is available, so "dotnet test Aero.slnx" does not need Docker or a browser.
/// It also carries the trait Category=E2E: filter with <c>--filter-trait "Category=E2E"</c>.
/// </summary>
public sealed class E2EFactAttribute : FactAttribute, ITraitAttribute
{
    public E2EFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!E2EEnvironment.Enabled)
            Skip = $"E2E: no stack ({E2EEnvironment.FlightWebUrlVariable} is not set). Run scripts/e2e/run-e2e.ps1.";
    }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "E2E")];
}
