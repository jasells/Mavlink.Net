using MavLink.Net.Utilities;

namespace MavLink.Net;

/// <summary>
/// A mission read from a planning file, ready for <see cref="MavController.UploadMissionAsync"/>.
/// </summary>
/// <remarks>
/// One shape for every file format, so the upload and its test do not care where a mission came from.
/// Use <see cref="Load"/> to pick the reader by extension.
/// </remarks>
/// <param name="Name"> The file name, for logs and test names. </param>
/// <param name="Items"> The mission items, in upload order, numbered from zero. </param>
/// <param name="PlannedHome"> The home position the plan was drawn against, if the file records one. </param>
/// <param name="Paths">
/// The flight paths the items came from and the seq range each occupies, when the format has named
/// paths. Empty for formats that do not (<c>.plan</c>).
/// </param>
/// <param name="Notes">
/// Things in the file that were read but not carried into the mission, such as a non-zero speed. Not
/// errors -- anything that would change what is flown is refused instead -- but worth logging.
/// </param>
public sealed record MissionPlan(string Name,
                                 IReadOnlyList<MissionItem> Items,
                                 (double Lat, double Lon, double Alt)? PlannedHome,
                                 IReadOnlyList<MissionPath> Paths,
                                 IReadOnlyList<string> Notes)
{
    private static readonly object _readersGate = new();

    // Copy-on-write: Load reads the current snapshot without locking, RegisterReader swaps it.
    private static volatile Dictionary<string, Func<string, MissionPlan>> _readers =
        new(StringComparer.OrdinalIgnoreCase) { [".plan"] = QgcPlanFile.Load };

    /// <summary>The file extensions <see cref="Load"/> understands, including registered ones.</summary>
    public static IReadOnlyList<string> Extensions => [.. _readers.Keys];

    /// <summary>
    /// Adds a reader for another mission file format, or replaces the reader for an extension.
    /// </summary>
    /// <remarks>
    /// QGroundControl <c>.plan</c> is built in. Libraries that understand other formats register them
    /// here, typically once at startup, so <see cref="Load"/> stays the single entry point.
    /// </remarks>
    /// <param name="extension"> The file extension, with or without the leading dot. Case-insensitive. </param>
    /// <param name="reader"> Reads a file of that format into a <see cref="MissionPlan"/>. </param>
    public static void RegisterReader(string extension, Func<string, MissionPlan> reader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        ArgumentNullException.ThrowIfNull(reader);

        string key = extension.StartsWith('.') ? extension : "." + extension;

        lock (_readersGate)
        {
            _readers = new Dictionary<string, Func<string, MissionPlan>>(_readers, StringComparer.OrdinalIgnoreCase)
            {
                [key] = reader,
            };
        }
    }

    /// <summary>Reads a mission file, choosing the reader by its extension.</summary>
    /// <param name="path"> A QGroundControl <c>.plan</c>, or a file of any registered format. </param>
    /// <returns> The mission. </returns>
    /// <exception cref="NotSupportedException"> The extension, or something in the file, is not supported. </exception>
    /// <exception cref="FormatException"> The file is malformed. </exception>
    public static MissionPlan Load(string path)
    {
        string ext = Path.GetExtension(path);

        return _readers.TryGetValue(ext, out var reader)
            ? reader(path)
            : throw new NotSupportedException(
                $"{Path.GetFileName(path)}: '{ext.ToLowerInvariant()}' files are not supported. Use one of: {string.Join(", ", Extensions)}.");
    }
}
/// <summary>One flight path within a <see cref="MissionPlan"/>.</summary>
/// <param name="Label"> The path's label, e.g. "Emergency". </param>
/// <param name="Kind"> The path's kind, e.g. Emergency or Operational. </param>
/// <param name="FirstSeq"> The seq of the path's first item. </param>
/// <param name="LastSeq"> The seq of the path's last waypoint item (not the DO_JUMP that may follow it). </param>
public sealed record MissionPath(string Label, string Kind, int FirstSeq, int LastSeq)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Kind} \"{Label}\": items {FirstSeq}-{LastSeq}";
}
