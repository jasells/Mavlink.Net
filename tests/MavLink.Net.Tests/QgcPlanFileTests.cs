using MavLink.Net;
using MavLink.Net.Utilities;
using static MAVLink;

namespace UnitTests;

/// <summary>
/// Checks for <see cref="QgcPlanFile"/>: QGroundControl <c>.plan</c> JSON to wire-level mission items.
/// </summary>
public class QgcPlanFileTests
{
    private const string Name = "test.plan";
    private const string DefaultParams = "[1, 2, 3, 4, 47.4, 8.5, 100]";

    // ---- fixture builders

    private static string PlanWithMissionExtra(string missionExtra, params string[] items)
        => "{\"fileType\": \"Plan\", \"mission\": {"
           + $"\"items\": [{string.Join(",", items)}]"
           + (missionExtra.Length > 0 ? "," + missionExtra : string.Empty)
           + "}}";

    private static string Plan(params string[] items) => PlanWithMissionExtra(string.Empty, items);

    private static string Item(int command = 16,
                               int frame = 3,
                               string parameters = DefaultParams,
                               int? jumpId = null,
                               string? autoContinue = null,
                               string type = "SimpleItem")
        => "{"
           + $"\"type\": \"{type}\", \"command\": {command}, \"frame\": {frame}, \"params\": {parameters}"
           + (jumpId is { } id ? $", \"doJumpId\": {id}" : string.Empty)
           + (autoContinue is null ? string.Empty : $", \"autoContinue\": {autoContinue}")
           + "}";

    private static MissionItem ParseOne(string item)
        => QgcPlanFile.Parse(Plan(item), Name).Items.ShouldHaveSingleItem();


    // ---- document validation

    [Fact]
    public void Parse_InvalidJson_ThrowsFormatException()
    {
        var ex = Should.Throw<FormatException>(() => QgcPlanFile.Parse("{ not json", Name));

        ex.Message.ShouldContain(Name);
        ex.Message.ShouldContain("not valid JSON");
    }

    [Theory]
    [InlineData("{\"mission\": {}}")]
    [InlineData("{\"fileType\": \"GeoFence\", \"mission\": {}}")]
    public void Parse_NotAPlan_ThrowsFormatException(string json)
    {
        var ex = Should.Throw<FormatException>(() => QgcPlanFile.Parse(json, Name));

        ex.Message.ShouldContain("not a QGroundControl plan");
    }

    [Theory]
    [InlineData("{\"fileType\": \"Plan\"}")]
    [InlineData("{\"fileType\": \"Plan\", \"mission\": []}")]
    public void Parse_NoMissionObject_ThrowsFormatException(string json)
    {
        var ex = Should.Throw<FormatException>(() => QgcPlanFile.Parse(json, Name));

        ex.Message.ShouldContain("\"mission\"");
    }

    [Fact]
    public void Parse_MissionWithoutItems_ReturnsEmptyPlan()
    {
        var plan = QgcPlanFile.Parse("{\"fileType\": \"Plan\", \"mission\": {}}", Name);

        plan.Name.ShouldBe(Name);
        plan.Items.ShouldBeEmpty();
        plan.PlannedHome.ShouldBeNull();
        plan.Paths.ShouldBeEmpty();
        plan.Notes.ShouldBeEmpty();
    }

    // ---- item parsing

    [Fact]
    public void Parse_GlobalItem_ScalesLatLonAndCopiesParams()
    {
        var item = ParseOne(Item(command: 16, frame: 3, parameters: "[1, 2, 3, 4, 47.3986215, 8.55056401, 304.8]"));

        item.Seq.ShouldBe((ushort)0);
        item.Command.ShouldBe(MAV_CMD.WAYPOINT);
        item.Frame.ShouldBe(MAV_FRAME.GLOBAL_RELATIVE_ALT);
        item.AutoContinue.ShouldBeTrue();
        item.Param1.ShouldBe(1f);
        item.Param2.ShouldBe(2f);
        item.Param3.ShouldBe(3f);
        item.Param4.ShouldBe(4f);
        item.X.ShouldBe(473986215);
        item.Y.ShouldBe(85505640);
        item.Z.ShouldBe(304.8f);
    }

    [Theory]
    [InlineData(0)]  // GLOBAL
    [InlineData(3)]  // GLOBAL_RELATIVE_ALT
    [InlineData(5)]  // GLOBAL_INT
    [InlineData(10)] // GLOBAL_TERRAIN_ALT
    public void Parse_AnyGlobalFrame_IsScaled(int frame)
    {
        var item = ParseOne(Item(frame: frame, parameters: "[0, 0, 0, 0, 1.5, 2.5, 0]"));

        item.Frame.ShouldBe((MAV_FRAME)frame);
        item.X.ShouldBe(15000000);
        item.Y.ShouldBe(25000000);
    }

    [Fact]
    public void Parse_NonGlobalFrame_CarriesParam5And6Unscaled()
    {
        var item = ParseOne(Item(command: 178, frame: 2, parameters: "[1, 15, -1, 0, 7.6, -3.4, 9]"));

        item.Frame.ShouldBe(MAV_FRAME.MISSION);
        item.X.ShouldBe(8);
        item.Y.ShouldBe(-3);
        item.Z.ShouldBe(9f);
    }

    [Fact]
    public void Parse_NullParams_BecomeNaN_AndZeroPosition()
    {
        var item = ParseOne(Item(parameters: "[null, null, null, null, null, null, null]"));

        float.IsNaN(item.Param1).ShouldBeTrue();
        float.IsNaN(item.Param2).ShouldBeTrue();
        float.IsNaN(item.Param3).ShouldBeTrue();
        float.IsNaN(item.Param4).ShouldBeTrue();
        float.IsNaN(item.Z).ShouldBeTrue();
        item.X.ShouldBe(0);
        item.Y.ShouldBe(0);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Parse_AutoContinue_DefaultsToTrue(string? autoContinue, bool expected)
    {
        ParseOne(Item(autoContinue: autoContinue)).AutoContinue.ShouldBe(expected);
    }

    [Fact]
    public void Parse_ItemsAreNumberedInFileOrder()
    {
        var plan = QgcPlanFile.Parse(Plan(Item(command: 22), Item(command: 16), Item(command: 21)), Name);

        plan.Items.Select(i => (int)i.Seq).ShouldBe([0, 1, 2]);
        plan.Items.Select(i => i.Command).ShouldBe([MAV_CMD.TAKEOFF, MAV_CMD.WAYPOINT, MAV_CMD.LAND]);
    }

    [Fact]
    public void Parse_ComplexItem_ThrowsNotSupported()
    {
        const string survey = "{\"type\": \"ComplexItem\", \"complexItemType\": \"survey\"}";

        var ex = Should.Throw<NotSupportedException>(() => QgcPlanFile.Parse(Plan(Item(), survey), Name));

        ex.Message.ShouldContain("mission item 1");
        ex.Message.ShouldContain("ComplexItem (survey)");
    }

    [Fact]
    public void Parse_ItemWithoutType_ThrowsNotSupported()
    {
        var ex = Should.Throw<NotSupportedException>(
            () => QgcPlanFile.Parse(Plan($"{{\"command\": 16, \"frame\": 3, \"params\": {DefaultParams}}}"), Name));

        ex.Message.ShouldContain("(missing)");
    }

    [Theory]
    [InlineData("{\"type\": \"SimpleItem\", \"frame\": 3, \"params\": [0,0,0,0,0,0,0]}", "command")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": -1, \"frame\": 3, \"params\": [0,0,0,0,0,0,0]}", "command")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": 16, \"params\": [0,0,0,0,0,0,0]}", "frame")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": 16, \"frame\": 300, \"params\": [0,0,0,0,0,0,0]}", "frame")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": 16, \"frame\": 3}", "params")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": 16, \"frame\": 3, \"params\": [0,0,0,0,0,0]}", "params")]
    [InlineData("{\"type\": \"SimpleItem\", \"command\": 16, \"frame\": 3, \"params\": {}}", "params")]
    public void Parse_MalformedItem_ThrowsFormatException(string item, string field)
    {
        var ex = Should.Throw<FormatException>(() => QgcPlanFile.Parse(Plan(item), Name));

        ex.Message.ShouldContain("mission item 0");
        ex.Message.ShouldContain(field);
    }

    [Theory]
    [InlineData("[0, 0, 0, 0, 0, 180.5, 0]")]
    [InlineData("[0, 0, 0, 0, -181, 0, 0]")]
    public void Parse_GlobalCoordinateOutOfRange_ThrowsFormatException(string parameters)
    {
        var ex = Should.Throw<FormatException>(() => ParseOne(Item(frame: 0, parameters: parameters)));

        ex.Message.ShouldContain("out of range");
    }

    // ---- DO_JUMP translation

    [Fact]
    public void Parse_DoJump_TranslatesDoJumpIdToSeq()
    {
        var plan = QgcPlanFile.Parse(Plan(
            Item(jumpId: 10),
            Item(jumpId: 20),
            Item(jumpId: 30),
            Item(command: 177, frame: 2, parameters: "[20, 65535, 0, 0, 0, 0, 0]", jumpId: 40)), Name);

        var jump = plan.Items[3];
        jump.Command.ShouldBe(MAV_CMD.DO_JUMP);
        jump.Param1.ShouldBe(1f);
        jump.Param2.ShouldBe(65535f);
    }

    [Fact]
    public void Parse_DoJumpToUnknownId_ThrowsFormatException()
    {
        string json = Plan(
            Item(jumpId: 1),
            Item(command: 177, frame: 2, parameters: "[99, 1, 0, 0, 0, 0, 0]", jumpId: 2));

        var ex = Should.Throw<FormatException>(() => QgcPlanFile.Parse(json, Name));

        ex.Message.ShouldContain("doJumpId 99");
    }

    [Fact]
    public void Parse_NonJumpItems_KeepParam1()
    {
        var plan = QgcPlanFile.Parse(Plan(Item(parameters: "[5, 0, 0, 0, 0, 0, 0]", jumpId: 1)), Name);

        plan.Items[0].Param1.ShouldBe(5f);
    }

    // ---- planned home

    [Fact]
    public void Parse_PlannedHomePosition_IsRead()
    {
        var plan = QgcPlanFile.Parse(PlanWithMissionExtra("\"plannedHomePosition\": [47.3944808, 8.5439281, 171.34]"), Name);

        plan.PlannedHome.ShouldBe((47.3944808, 8.5439281, 171.34));
    }

    [Theory]
    [InlineData("\"plannedHomePosition\": [47.3, 8.5]")]
    [InlineData("\"plannedHomePosition\": {}")]
    public void Parse_IncompletePlannedHome_IsNull(string extra)
    {
        QgcPlanFile.Parse(PlanWithMissionExtra(extra), Name).PlannedHome.ShouldBeNull();
    }

    // ---- sample files in MissionPlans/, found at run time

    public static TheoryData<string> PlanSamples => new(SamplePlans.QgcPlanFiles);

    [Theory]
    [MemberData(nameof(PlanSamples))]
    public void Load_EverySample_ParsesWithJumpsOnRealItems(string file)
    {
        var plan = QgcPlanFile.Load(SamplePlans.PathOf(file));

        plan.Name.ShouldBe(file);
        plan.Items.ShouldNotBeEmpty();
        plan.Items.Select(i => (int)i.Seq).ShouldBe(Enumerable.Range(0, plan.Items.Count));

        // After translation every DO_JUMP must point at another item that exists.
        foreach (var jump in plan.Items.Where(i => i.Command == MAV_CMD.DO_JUMP))
        {
            jump.Param1.ShouldBeInRange(0, plan.Items.Count - 1, $"DO_JUMP #{jump.Seq} targets a seq outside the mission");
            jump.Param1.ShouldNotBe(jump.Seq, $"DO_JUMP #{jump.Seq} targets itself");
        }
    }
}
