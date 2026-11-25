using MavLink.Net.Utilities;
using System.Text;
using static MAVLink;

namespace MavLink.Net;

public interface IParameter
{
    byte ComponentId { get; }
    ushort Count { get; }
    ushort Index { get; }
    string? Name { get; }
    byte SystemId { get; }
    MAV_PARAM_TYPE Type { get; }
    float Value { get; }
}

public class Parameter : IParameter
{
    public readonly mavlink_param_value_t _raw;
    private string? _name;
    /// <param name="raw"> The PARAM_VALUE payload. </param>
    /// <param name="systemId"> The system that reported it. </param>
    /// <param name="componentId"> The component that reported it. </param>
    public Parameter(mavlink_param_value_t raw, byte systemId, byte componentId)
    {
        _raw = raw;
        SystemId = systemId;
        ComponentId = componentId;
    }

    /// <summary>Gets the system that reported this value -- the vehicle it belongs to.</summary>
    /// <remarks>
    /// The payload says nothing about which vehicle a parameter came from; only the frame header
    /// does, and it is gone once the payload is lifted out. Kept here so a value read from a cache
    /// or a stream still says which vehicle it describes.
    /// </remarks>
    public byte SystemId { get; }

    /// <summary>Gets the component that reported this value, usually the autopilot.</summary>
    public byte ComponentId { get; }
    /// <summary>Gets the decoded <c>param_id</c>, or null when the wire id is empty (all NULs).</summary>
    /// <remarks>
    /// An empty id is a malformed PARAM_VALUE, not a parameter named "". Null makes every consumer
    /// that keys on the name -- the cache in <see cref="MavController"/> above all -- decide what
    /// to do with one, rather than silently filing it under an empty key.
    /// </remarks>
    public string? Name => _name ??= _raw.param_id.DecodeAscii();
    public float Value => _raw.param_value;
    public MAV_PARAM_TYPE Type => (MAV_PARAM_TYPE)_raw.param_type;
    public ushort Index => _raw.param_index;
    public ushort Count => _raw.param_count;

}
