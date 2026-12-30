namespace Aero.E2E.Tests.Support;

/// <summary>
/// What the throwaway stack tells the tests, through environment variables set by <c>scripts/e2e/run-e2e.ps1</c>.
/// To run the tests against a stack of your own, set the same variables (see docs/e2e-tests.md).
/// </summary>
public static class E2EEnvironment
{
    public const string FlightWebUrlVariable = "AERO_E2E_FLIGHT_WEB_URL";

    /// <summary>True when a stack is available. Without it every E2E test is skipped.</summary>
    public static bool Enabled => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FlightWebUrlVariable));

    public static string FlightWebUrl => Required(FlightWebUrlVariable);
    public static string FidsWebUrl => Required("AERO_E2E_FIDS_WEB_URL");
    public static string Tenant => Required("AERO_E2E_TENANT");

    /// <summary>Flight administrator: every permission.</summary>
    public static Credentials FlightAdmin => new(Required("AERO_E2E_ADMIN_USER"), Required("AERO_E2E_ADMIN_PASSWORD"));

    /// <summary>Flight view-only user: can look, cannot create, change or delete.</summary>
    public static Credentials FlightViewer => new(Required("AERO_E2E_VIEWER_USER"), Required("AERO_E2E_VIEWER_PASSWORD"));

    /// <summary>FIDS administrator.</summary>
    public static Credentials FidsAdmin => new(Required("AERO_E2E_FIDS_ADMIN_USER"), Required("AERO_E2E_FIDS_ADMIN_PASSWORD"));

    public static bool Headed => string.Equals(Environment.GetEnvironmentVariable("AERO_E2E_HEADED"), "True", StringComparison.OrdinalIgnoreCase);

    /// <summary>Where failure screenshots go. The script sets it; by default it is test-results/e2e at the repository root.</summary>
    public static string ResultsDirectory
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("AERO_E2E_RESULTS_DIR");
            if (!string.IsNullOrWhiteSpace(configured))
                return configured;

            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Aero.slnx")))
                directory = directory.Parent;
            return Path.Combine(directory?.FullName ?? AppContext.BaseDirectory, "test-results", "e2e");
        }
    }

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{name} is not set. Run the tests with scripts/e2e/run-e2e.ps1.");
}

public sealed record Credentials(string Username, string Password);
