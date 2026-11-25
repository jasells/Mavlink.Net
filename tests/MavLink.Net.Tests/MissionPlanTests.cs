using MavLink.Net;

namespace UnitTests;

/// <summary>
/// Checks that <see cref="MissionPlan.Load"/> picks the right reader by extension, and that other
/// formats can be registered.
/// </summary>
public sealed class MissionPlanTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("MissionPlanTests").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string CopySample(string sample, string newName)
    {
        string target = Path.Combine(_dir, newName);
        File.Copy(SamplePlans.PathOf(sample), target);
        return target;
    }

    [Theory]
    [InlineData("mission.plan")]
    [InlineData("MISSION.PLAN")]
    public void Load_PlanExtension_UsesQgcReader(string fileName)
    {
        var plan = MissionPlan.Load(CopySample(SamplePlans.StandardPattern, fileName));

        plan.Name.ShouldBe(fileName);
        plan.PlannedHome.ShouldNotBeNull();
        plan.Paths.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("mission.testfmt", ".testfmt")]
    [InlineData("Mission.TestFmt", "testfmt")]
    public void Load_RegisteredExtension_UsesRegisteredReader(string fileName, string registeredAs)
    {
        MissionPlan.RegisterReader(registeredAs, path => new MissionPlan(Path.GetFileName(path), [], null, [], ["custom reader"]));

        var plan = MissionPlan.Load(Path.Combine(_dir, fileName));

        plan.Name.ShouldBe(fileName);
        plan.Notes.ShouldBe(["custom reader"]);
        MissionPlan.Extensions.ShouldContain(".testfmt");
    }

    [Theory]
    [InlineData("mission.txt")]
    [InlineData("mission.waypoints")]
    [InlineData("mission")]
    public void Load_UnknownExtension_ThrowsNotSupported(string fileName)
    {
        var ex = Should.Throw<NotSupportedException>(() => MissionPlan.Load(Path.Combine(_dir, fileName)));

        ex.Message.ShouldContain(".plan");
    }
}
