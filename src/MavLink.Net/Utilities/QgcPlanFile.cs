using static MAVLink;

namespace MavLink.Net.Utilities;

/// <summary>
/// Reads the mission in a QGroundControl <c>.plan</c> file as wire-level <see cref="MissionItem"/>s.
/// </summary>
/// <remarks>
/// <para>
/// Only <c>SimpleItem</c>s are supported. A <c>ComplexItem</c> (survey, corridor scan, structure
/// scan) is a recipe QGroundControl expands into many items at upload time, and reproducing that
/// expansion here would be guessing. Such a file is refused with <see cref="NotSupportedException"/>
/// so it fails visibly instead of uploading something other than what the planner saw.
/// </para>
/// <para>
/// Geofence and rally points are ignored; this reads the mission only.
/// </para>
/// <para>
/// Items are numbered from zero in file order, which is how QGroundControl uploads to PX4. PX4 does not
/// put home at seq 0, unlike ArduPilot.
/// </para>
/// <para>
/// DO_JUMP is the one item rewritten on the way through. In the file its param1 is the target's
/// <c>doJumpId</c>, an id QGroundControl assigns; on the wire it has to be the target's seq. QGroundControl
/// translates when it uploads, so this does too. Sent untranslated, a jump at the end of a path lands one
/// item late -- on itself, in some QGroundControl plans.
/// </para>
/// </remarks>
public static class QgcPlanFile
{
    /// <summary>Reads and converts a <c>.plan</c> file.</summary>
    /// <param name="path"> The file. </param>
    /// <returns> The plan. </returns>
    /// <exception cref="FormatException"> The file is not a QGroundControl plan, or an item is malformed. </exception>
    /// <exception cref="NotSupportedException"> The plan contains an item type other than SimpleItem. </exception>
    public static MissionPlan Load(string path)
        => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <summary>Converts the text of a <c>.plan</c> file.</summary>
    /// <param name="json"> The file's contents. </param>
    /// <param name="name"> A name for messages, usually the file name. </param>
    /// <returns> The plan. </returns>
    /// <exception cref="FormatException"> The text is not a QGroundControl plan, or an item is malformed. </exception>
    /// <exception cref="NotSupportedException"> The plan contains an item type other than SimpleItem. </exception>
    public static MissionPlan Parse(string json, string name)
    {
        JsonDocument doc;

        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{name}: not valid JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;

            if (!root.TryGetProperty("fileType", out var fileType) || fileType.GetString() != "Plan")
            {
                throw new FormatException($"{name}: not a QGroundControl plan (fileType is not \"Plan\").");
            }

            if (!root.TryGetProperty("mission", out var mission) || mission.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{name}: has no \"mission\" section.");
            }

            var items = new List<MissionItem>();
            var seqByJumpId = new Dictionary<int, int>();

            if (mission.TryGetProperty("items", out var jsonItems))
            {
                foreach (var item in jsonItems.EnumerateArray())
                {
                    int seq = items.Count;
                    items.Add(ParseItem(item, (ushort)seq, name));

                    if (item.TryGetProperty("doJumpId", out var id) && id.TryGetInt32(out int jumpId))
                    {
                        seqByJumpId[jumpId] = seq;
                    }
                }
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Command != MAV_CMD.DO_JUMP)
                {
                    continue;
                }

                int target = (int)items[i].Param1;

                if (!seqByJumpId.TryGetValue(target, out int targetSeq))
                {
                    throw new FormatException($"{name}: mission item {i} is a DO_JUMP to doJumpId {target}, which no item has.");
                }

                items[i] = items[i] with { Param1 = targetSeq };
            }

            (double, double, double)? home = null;

            if (mission.TryGetProperty("plannedHomePosition", out var h)
                && h.ValueKind == JsonValueKind.Array
                && h.GetArrayLength() >= 3)
            {
                home = (h[0].GetDouble(), h[1].GetDouble(), h[2].GetDouble());
            }

            return new MissionPlan(name, items, home, [], []);
        }
    }

    private static MissionItem ParseItem(JsonElement item, ushort seq, string name)
    {
        string where = $"{name}: mission item {seq}";
        string type = item.TryGetProperty("type", out var t) ? t.GetString() ?? "(null)" : "(missing)";

        if (type != "SimpleItem")
        {
            string complex = item.TryGetProperty("complexItemType", out var c) ? $" ({c.GetString()})" : string.Empty;

            throw new NotSupportedException(
                $"{where} is a {type}{complex}. Only SimpleItems can be uploaded; QGroundControl expands "
                + "complex items into many simple ones at upload time. Convert it in QGroundControl, or "
                + "remove it from the plan.");
        }

        if (!item.TryGetProperty("command", out var command) || !command.TryGetUInt16(out ushort cmd))
        {
            throw new FormatException($"{where} has no valid \"command\".");
        }

        if (!item.TryGetProperty("frame", out var frameJson) || !frameJson.TryGetByte(out byte frameByte))
        {
            throw new FormatException($"{where} has no valid \"frame\".");
        }

        if (!item.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 7)
        {
            throw new FormatException($"{where} must have exactly 7 \"params\".");
        }

        bool autoContinue = !item.TryGetProperty("autoContinue", out var ac) || ac.ValueKind != JsonValueKind.False;

        var frame = (MAV_FRAME)frameByte;
        double p5 = ParamOrNaN(p[4]);
        double p6 = ParamOrNaN(p[5]);

        // Global frames carry lat/lon scaled to integers; anything else carries param5/6 as they are.
        // A NaN position has no integer encoding, so it goes out as zero.
        int x = MissionItem.IsGlobal(frame) ? ToScaled(p5) : ToUnscaled(p5);
        int y = MissionItem.IsGlobal(frame) ? ToScaled(p6) : ToUnscaled(p6);

        return new MissionItem(
            seq,
            frame,
            (MAV_CMD)cmd,
            autoContinue,
            (float)ParamOrNaN(p[0]),
            (float)ParamOrNaN(p[1]),
            (float)ParamOrNaN(p[2]),
            (float)ParamOrNaN(p[3]),
            x,
            y,
            (float)ParamOrNaN(p[6]));

        int ToScaled(double degrees)
        {
            if (double.IsNaN(degrees))
            {
                return 0;
            }

            if (Math.Abs(degrees) > 180)
            {
                throw new FormatException($"{where}: coordinate {degrees} is out of range.");
            }

            return (int)Math.Round(degrees * MissionItem.DegreesScale);
        }

        static int ToUnscaled(double value) => double.IsNaN(value) ? 0 : (int)Math.Round(value);
    }

    /// <summary>QGroundControl writes NaN as JSON null, since JSON has no NaN.</summary>
    private static double ParamOrNaN(JsonElement e)
        => e.ValueKind == JsonValueKind.Null ? double.NaN : e.GetDouble();
}
