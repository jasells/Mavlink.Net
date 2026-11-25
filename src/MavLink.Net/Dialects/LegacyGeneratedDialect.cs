using System.Reflection;

namespace MavLink.Net;

/// <summary>
/// Phase 0 bridge: presents the legacy single-file generated tables as an <see cref="IMavlinkDialect"/>.
/// </summary>
/// <remarks>
/// <para>
/// The legacy C# generator emits one global <c>MAVLink</c> class with a flattened
/// <c>MAVLINK_MESSAGE_INFOS</c> table and one <c>MAV_CMD</c> enum covering the dialect and all its
/// includes. This wraps them so the registry is populated through the same public API a split-layout
/// dialect will use.
/// </para>
/// <para>
/// Temporary. Removed once the split-layout generator (Phase 2) emits <c>Minimal</c>/<c>Common</c>
/// dialects with their own <c>Instance</c>.
/// </para>
/// </remarks>
internal sealed class LegacyGeneratedDialect : IMavlinkDialect
{
    /// <summary>Gets the compiled-in legacy generation (upstream common.xml and its includes).</summary>
    public static LegacyGeneratedDialect Common { get; } = new("common");

    private LegacyGeneratedDialect(string name)
    {
        Name = name;
        Namespace = typeof(global::MAVLink).Namespace ?? string.Empty;

        Messages = [.. global::MAVLink.MAVLINK_MESSAGE_INFOS
            .Where(m => m.type is not null)
            // The legacy table can carry duplicate ids across flattened includes; first definition wins,
            // as the frozen registry always did.
            .DistinctBy(m => m.msgid)
            .Select(m => new MavlinkMessageInfo(m.msgid, m.name, m.crc, (int)m.length, m.type)
            {
                MinPayloadLength = (int)m.minlength,
                Dialect = name,
            })];

        Commands = [.. typeof(global::MAVLink.MAV_CMD)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => new MavlinkCommandInfo(
                (ushort)(global::MAVLink.MAV_CMD)f.GetValue(null)!,
                f.Name,
                name,
                // The legacy generator emits its own nested attribute, not System.ComponentModel's.
                f.GetCustomAttribute<global::MAVLink.Description>()?.Text))
            .DistinctBy(c => c.Id)];
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public string Namespace { get; }

    /// <inheritdoc/>
    public IReadOnlyList<MavlinkMessageInfo> Messages { get; }

    /// <inheritdoc/>
    public IReadOnlyList<MavlinkCommandInfo> Commands { get; }
}
