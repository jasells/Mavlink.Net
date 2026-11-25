namespace MavLink.Net;

public interface IMavlinkMessageInfo
{
    byte CrcExtra { get; init; }
    uint MsgId { get; init; }
    string Name { get; init; }
    int PayloadLength { get; init; }
    Type PayloadType { get; init; }
    void Deconstruct(out uint MsgId, out string Name, out byte CrcExtra, out int PayloadLength, out Type PayloadType);
    bool Equals(MavlinkMessageInfo other);
    bool Equals(object obj);
    int GetHashCode();
    string ToString();
}

/// <summary>
/// Wire metadata for a single MAVLink message id.
/// </summary>
/// <param name="MsgId"> The message id. </param>
/// <param name="Name"> The message name, e.g. ATTITUDE. </param>
/// <param name="CrcExtra"> The CRC_EXTRA seed the checksum is finished with. </param>
/// <param name="PayloadLength"> The full, untruncated payload length in bytes. </param>
/// <param name="PayloadType"> The generated Pack=1 struct describing the payload. </param>
public readonly record struct MavlinkMessageInfo(uint MsgId,
                                                 string Name,
                                                 byte CrcExtra,
                                                 int PayloadLength,
                                                 Type PayloadType) : IMavlinkMessageInfo;

/// <summary>
/// Message id lookup, projected once from the generated MAVLink2 dialect tables.
/// </summary>
/// <remarks>
/// The generated <c>MAVLINK_MESSAGE_INFOS</c> table already carries every CRC_EXTRA and payload
/// length, so we build on it rather than restating 348 constants.
/// </remarks>
public static class MavlinkRegistry
{
    private static readonly FrozenDictionary<uint, MavlinkMessageInfo> _byId = BuildIndex();

    // Declared after _byId on purpose: BuildTypeIndex projects from it, and static field
    // initializers run in declaration order.
    private static readonly FrozenDictionary<Type, uint> _idByType = BuildTypeIndex();

    /// <summary>
    /// Looks up the wire metadata for a message id.
    /// </summary>
    /// <param name="msgId"> The message id from the frame header. </param>
    /// <param name="info"> The matching metadata, when known. </param>
    /// <returns> True when the id belongs to the compiled dialect. </returns>
    public static bool TryGet(uint msgId, out MavlinkMessageInfo info) => _byId.TryGetValue(msgId, out info);

    /// <summary>
    /// Looks up the message id that carries a given payload struct.
    /// </summary>
    /// <remarks>
    /// The reverse of <see cref="TryGet"/>. Exists so a filter keyed on a payload type can compare
    /// message ids -- an integer compare per message -- instead of doing a dictionary lookup and a
    /// <see cref="Type"/> comparison for every message it inspects.
    /// </remarks>
    /// <param name="payloadType"> The generated Pack=1 struct, e.g. <c>MAVLink.mavlink_attitude_t</c>. </param>
    /// <param name="msgId"> The matching message id, when the type belongs to the dialect. </param>
    /// <returns> True when the type describes a message in the compiled dialect. </returns>
    public static bool TryGetId(Type payloadType, out uint msgId) => _idByType.TryGetValue(payloadType, out msgId);

    /// <summary>The number of message ids in the compiled dialect.</summary>
    public static int Count => _byId.Count;

    private static FrozenDictionary<uint, MavlinkMessageInfo> BuildIndex()
    {
        var index = new Dictionary<uint, MavlinkMessageInfo>(global::MAVLink.MAVLINK_MESSAGE_INFOS.Length);

        foreach (var info in global::MAVLink.MAVLINK_MESSAGE_INFOS)
        {
            if (info.type is null)
            {
                continue;
            }

            // The table contains a few duplicate ids across dialects; first definition wins.
            index.TryAdd(info.msgid, new MavlinkMessageInfo(
                info.msgid,
                info.name,
                info.crc,
                (int)info.length,
                info.type));
        }

        return index.ToFrozenDictionary();
    }

    private static FrozenDictionary<Type, uint> BuildTypeIndex()
    {
        var index = new Dictionary<Type, uint>(_byId.Count);

        foreach (var info in _byId.Values)
        {
            // Same first-definition-wins rule as the id index, so the two always agree about which
            // of a duplicated pair is canonical.
            index.TryAdd(info.PayloadType, info.MsgId);
        }

        return index.ToFrozenDictionary();
    }
}
