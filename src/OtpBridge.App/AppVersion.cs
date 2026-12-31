using System.Reflection;
using OtpBridge.Updates;

namespace OtpBridge.App;

internal static class AppVersion
{
    public static SemanticVersion Current { get; } = Resolve();

    public static string Display => "v" + Current;

    private static SemanticVersion Resolve()
    {
        var assembly = typeof(AppVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var trimmed = informational.Split('+')[0];
            if (SemanticVersion.TryParse(trimmed, out var parsed))
            {
                return parsed;
            }
        }

        var assemblyVersion = assembly.GetName().Version;
        return assemblyVersion is null
            ? new SemanticVersion(0, 0, 0)
            : new SemanticVersion(assemblyVersion.Major, assemblyVersion.Minor, Math.Max(assemblyVersion.Build, 0));
    }
}
