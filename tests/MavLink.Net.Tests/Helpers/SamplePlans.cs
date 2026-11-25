using MavLink.Net;

namespace UnitTests;

/// <summary>
/// The mission files in this project's <c>MissionPlans/</c> folder, copied beside the test assembly.
/// Tests read the folder rather than naming files, so dropping a new plan in is enough to have it
/// checked.
/// </summary>
internal static class SamplePlans
{
    /// <summary>Gets the folder in the build output.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "MissionPlans");

    /// <summary>Gets the full path of a file in <see cref="Folder"/>.</summary>
    public static string PathOf(string file) => Path.Combine(Folder, file);

    /// <summary>Gets the names of every <c>.plan</c> file.</summary>
    public static IEnumerable<string> QgcPlanFiles => Files(".plan");

    /// <summary>A QGroundControl plan with a planned home, safe to copy and rename in tests.</summary>
    public const string StandardPattern = "standard-pattern.plan";

    private static IEnumerable<string> Files(params string[] extensions)
        => Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder)
                .Where(p => extensions.Contains(Path.GetExtension(p).ToLowerInvariant()))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order(StringComparer.OrdinalIgnoreCase)
            : [];

    /// <summary>Gets every sample file <see cref="MissionPlan.Load"/> understands.</summary>
    public static IEnumerable<string> AllFiles => Files([.. MissionPlan.Extensions]);
}
