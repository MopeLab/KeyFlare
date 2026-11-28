using System.Reflection;

namespace KeyFlare;

internal static class BuildInfo
{
    private static readonly Assembly AppAssembly = typeof(BuildInfo).Assembly;

    public static string Version { get; } = AppAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public static string ShortCommitHash { get; } = AppAssembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "CommitHash")?.Value is { Length: >= 7 } commitHash
            ? commitHash[..7]
            : "unknown";
}
