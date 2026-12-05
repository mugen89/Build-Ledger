using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BuildLedger.Core;

namespace BuildLedger.App.Services;

/// <summary>What this build is: its version (from Directory.Build.props or the release tag) and how it was published.</summary>
public static class AppInfo
{
    public const string RepoOwner = "mugen89";
    public const string RepoName = "Build-Ledger";

    public static Version Version { get; } = Updates.Normalize(typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 1, 0));
    public static string VersionText => Version.ToString(3);
    public static string UserAgent => $"BuildLedger/{VersionText}";

    /// <summary>"sc" = self-contained single exe, "fd" = framework-dependent single exe (both made by publish.ps1), "dev" = built from source.</summary>
    public static string Flavor { get; } = typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "BuildLedgerFlavor")?.Value switch
        {
            "sc" => "sc",
            "fd" => "fd",
            _ => "dev",
        };

    public static bool IsReleaseBuild => Flavor != "dev";

    /// <summary>The running exe (null when it can't be determined).</summary>
    public static string? ExePath => Environment.ProcessPath is { } p && File.Exists(p) ? p : null;

    /// <summary>Releases carry x64 builds; an x64 exe also runs on Windows on Arm.</summary>
    public static bool IsX64 => RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>The release download that replaces this build.</summary>
    public static string ReleaseAsset => Flavor == "fd" ? "BuildLedger-fd.exe" : "BuildLedger.exe";

    public static string FlavorText => Flavor switch
    {
        "sc" => "Portable, self-contained",
        "fd" => "Portable, uses the installed .NET runtime",
        _ => "Built from source",
    };
}
