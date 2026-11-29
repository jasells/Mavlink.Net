using System.Collections;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace MavLink.Net.CodeGen.Tests;

/// <summary>
/// The MavlinkGenerate task, run directly with a recording build engine against scratch dialects that
/// include the upstream common.xml from the mavlink submodule. Cases that run the generator need
/// Python 3 and are skipped without it; the hash gate itself needs none.
/// </summary>
public sealed class MavlinkGenerateTests : IDisposable
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string UpstreamXml = Path.Combine(RepoRoot, "external", "mavlink", "message_definitions", "v1.0");
    private static readonly bool HasPython = Python.Find(null) is not null;

    // The generator as the package ships it: only MavlinkGenerate.GeneratorFiles, copied out of the
    // submodule. A file the C# path imports but the list misses fails here, not in a consumer's build.
    private static readonly string GeneratorPath = BundleGenerator();

    private static string BundleGenerator()
    {
        string bundle = Path.Combine(Path.GetTempPath(), "mavlink-codegen-tests", "bundle-" + Guid.NewGuid().ToString("N"));

        foreach (string file in MavlinkGenerate.GeneratorFiles)
        {
            string target = Path.Combine(bundle, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(RepoRoot, "external", file), target);
        }

        return bundle;
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mavlink-codegen-tests", Guid.NewGuid().ToString("N"));

    public MavlinkGenerateTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private const string AcmeXml = """
        <?xml version="1.0"?>
        <mavlink>
          <include>common.xml</include>
          <enums>
            <enum name="MAV_CMD">
              <entry value="42777" name="MAV_CMD_ACME_PING"><description>Ping.</description></entry>
            </enum>
          </enums>
          <messages>
            <message id="42778" name="ACME_STATUS">
              <description>Status.</description>
              <field type="uint8_t" name="frame" enum="MAV_FRAME">Frame.</field>
              <field type="char[8]" name="label">Label.</field>
            </message>
          </messages>
        </mavlink>
        """;

    private string WriteDialect(string name = "acme.xml", string xml = AcmeXml)
    {
        string dir = Path.Combine(_root, "defs");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, xml);
        return path;
    }

    private (MavlinkGenerate Task, RecordingEngine Engine) CreateTask(string dialect, string? @namespace = "Acme.Mavlink", string? python = null)
    {
        var item = new TaskItem(dialect);
        if (@namespace is not null)
        {
            item.SetMetadata("Namespace", @namespace);
        }

        var engine = new RecordingEngine();
        var task = new MavlinkGenerate
        {
            BuildEngine = engine,
            Dialects = [item],
            GeneratedDirectory = Path.Combine(_root, "Generated"),
            IntermediateDirectory = Path.Combine(_root, "obj"),
            GeneratorPath = GeneratorPath,
            IncludePaths = [UpstreamXml],
            Python = python,
            BuildInfoNamespace = "Acme.Mavlink",
        };

        return (task, engine);
    }

    private string GeneratedDir => Path.Combine(_root, "Generated");

    // Paths use '/', as the manifest does; converted for the OS here.
    private string Generated(string file) => Path.Combine(GeneratedDir, file.Replace('/', Path.DirectorySeparatorChar));

    // The files acme.xml generates: one per message, its enum entries, and the dialect class.
    private const string AcmeMessage = "acme/mavlink_acme_status_t.g.cs";
    private const string AcmeEnums = "acme/Enums.g.cs";
    private const string AcmeDialect = "acme/AcmeDialect.g.cs";

    private string Relative(ITaskItem item)
        => Path.GetRelativePath(GeneratedDir, item.ItemSpec).Replace(Path.DirectorySeparatorChar, '/');

    // ---- generation ------------------------------------------------------------------------------

    [Fact]
    public void Generates_TheRootOnly_InItsNamespace_ReferringToCoresTypes()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        var (task, engine) = CreateTask(WriteDialect());

        task.Execute().ShouldBeTrue(engine.Summary);

        task.Regenerated.ShouldBeTrue();
        task.GeneratedFiles.Select(Relative)
            .ShouldBe([AcmeDialect, AcmeEnums, AcmeMessage, "MavlinkBuildInfo.g.cs"], ignoreOrder: true);
        Directory.Exists(Generated("common")).ShouldBeFalse("Emit=root does not regenerate includes");

        string message = File.ReadAllText(Generated(AcmeMessage));
        message.ShouldStartWith("// <auto-generated>");
        message.ShouldContain("namespace Acme.Mavlink;");
        message.ShouldContain("public unsafe partial struct mavlink_acme_status_t");
        message.ShouldContain("public global::MavLink.Net.Dialects.Common.MAV_FRAME frame;");
        message.ShouldContain("public string label");

        string enums = File.ReadAllText(Generated(AcmeEnums));
        enums.ShouldContain("namespace Acme.Mavlink;");
        enums.ShouldContain("ACME_PING = 42777,", customMessage: "only this file's MAV_CMD entries");
        enums.ShouldNotContain("struct mavlink_");

        string dialect = File.ReadAllText(Generated(AcmeDialect));
        dialect.ShouldContain("namespace Acme.Mavlink;");
        dialect.ShouldContain("public enum MessageId : uint");
        dialect.ShouldContain("public sealed class AcmeDialect");
        dialect.ShouldNotContain("struct mavlink_");

        File.ReadAllText(Generated("MavlinkBuildInfo.g.cs")).ShouldContain("// output: " + AcmeMessage);
        engine.Messages.ShouldContain(m => m.Contains("RegisterDialect(AcmeDialect.Instance)"));
    }

    [Fact]
    public void SecondRun_WithUnchangedInputs_DoesNothing_AndNeedsNoPython()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();
        var written = File.GetLastWriteTimeUtc(Generated(AcmeMessage));

        var (again, engine) = CreateTask(dialect, python: Path.Combine(_root, "no-such-python.exe"));
        again.Execute().ShouldBeTrue(engine.Summary);

        again.Regenerated.ShouldBeFalse();
        again.GeneratedFiles.Length.ShouldBe(4);
        File.GetLastWriteTimeUtc(Generated(AcmeMessage)).ShouldBe(written);
    }

    /// <summary>
    /// Force regenerates over an up-to-date manifest, and reproduces the same bytes -- the property a
    /// CI check of "this machine generates the committed code" relies on.
    /// </summary>
    [Fact]
    public void Force_RegeneratesEvenWhenUpToDate_ToTheSameBytes()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();
        var before = Directory.GetFiles(GeneratedDir, "*.g.cs", SearchOption.AllDirectories)
                              .ToDictionary(f => f, File.ReadAllBytes);

        var (forced, engine) = CreateTask(dialect);
        forced.Force = true;
        forced.Execute().ShouldBeTrue(engine.Summary);

        forced.Regenerated.ShouldBeTrue("the inputs are unchanged, so only Force can have regenerated");
        engine.Messages.ShouldContain(m => m.Contains("forced by MavlinkForceRegenerate"));

        var after = Directory.GetFiles(GeneratedDir, "*.g.cs", SearchOption.AllDirectories);
        after.ShouldBe(before.Keys, ignoreOrder: true);
        foreach (string file in after)
        {
            File.ReadAllBytes(file).ShouldBe(before[file], $"{Path.GetFileName(file)} changed on regeneration");
        }
    }

    [Fact]
    public void Force_WithoutPython_FailsWithAClearError()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        var (forced, engine) = CreateTask(dialect, python: Path.Combine(_root, "no-such-python.exe"));
        forced.Force = true;

        forced.Execute().ShouldBeFalse();
        var error = engine.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("MAVGEN010");
        error.Message.ShouldNotBeNull().ShouldContain("MavlinkForceRegenerate", customMessage: "nothing changed, so the error names the real reason");
    }

    [Fact]
    public void LineEndingsAlone_DoNotTriggerRegeneration()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect(xml: AcmeXml.Replace("\r\n", "\n"));
        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        File.WriteAllText(dialect, AcmeXml.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        var (again, engine) = CreateTask(dialect, python: Path.Combine(_root, "no-such-python.exe"));

        again.Execute().ShouldBeTrue(engine.Summary);
        again.Regenerated.ShouldBeFalse();
    }

    [Fact]
    public void ChangedXml_Regenerates()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        File.WriteAllText(dialect, AcmeXml.Replace("Status.", "Status, edited."));
        var (again, engine) = CreateTask(dialect);

        again.Execute().ShouldBeTrue(engine.Summary);
        again.Regenerated.ShouldBeTrue();
        File.ReadAllText(Generated(AcmeMessage)).ShouldContain("Status, edited.");
    }

    [Fact]
    public void ChangedNamespace_Regenerates()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        var (again, engine) = CreateTask(dialect, @namespace: "Other.Mavlink");

        again.Execute().ShouldBeTrue(engine.Summary);
        again.Regenerated.ShouldBeTrue();
        File.ReadAllText(Generated(AcmeMessage)).ShouldContain("namespace Other.Mavlink;");
    }

    [Fact]
    public void ChangedXml_WithoutPython_FailsWithAClearError()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        CreateTask(dialect).Task.Execute().ShouldBeTrue();
        File.WriteAllText(dialect, AcmeXml.Replace("Status.", "Status, edited."));

        var (again, engine) = CreateTask(dialect, python: Path.Combine(_root, "no-such-python.exe"));

        again.Execute().ShouldBeFalse();
        engine.Errors.ShouldHaveSingleItem().Code.ShouldBe("MAVGEN010");
    }

    [Fact]
    public void NoManifest_WithoutPython_FailsWithAClearError()
    {
        var (task, engine) = CreateTask(WriteDialect(), python: Path.Combine(_root, "no-such-python.exe"));

        task.Execute().ShouldBeFalse();
        engine.Errors.ShouldHaveSingleItem().Code.ShouldBe("MAVGEN010");
    }

    [Fact]
    public void CollisionWithAnotherDialect_IsAWarningOnTheUsersFile()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        // 42001 is MAV_CMD_SOLO_BTN_FLY_CLICK in ardupilotmega.xml.
        string dialect = WriteDialect(xml: AcmeXml.Replace("42777", "42001"));
        var (task, engine) = CreateTask(dialect);
        task.CheckAgainst = [new TaskItem(Path.Combine(UpstreamXml, "ardupilotmega.xml"))];

        task.Execute().ShouldBeTrue(engine.Summary);

        var warning = engine.Warnings.ShouldHaveSingleItem();
        warning.Code.ShouldBe("MAVGEN002");
        warning.File.ShouldBe(dialect, "reported against the user's file, not the staged copy");
    }

    [Fact]
    public void FilesNoLongerGenerated_AreRemoved_OthersAreLeftAlone()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        var (all, _) = CreateTask(dialect);
        all.Dialects[0].SetMetadata("Emit", "all");
        all.Execute().ShouldBeTrue();
        File.Exists(Generated("common/mavlink_battery_status_t.g.cs")).ShouldBeTrue();
        File.Exists(Generated("minimal/mavlink_heartbeat_t.g.cs")).ShouldBeTrue();
        File.WriteAllText(Generated("HandWritten.cs"), "// mine");

        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        Directory.Exists(Generated("common")).ShouldBeFalse("a folder emptied of stale output goes too");
        Directory.Exists(Generated("minimal")).ShouldBeFalse();
        File.Exists(Generated(AcmeMessage)).ShouldBeTrue();
        File.Exists(Generated("HandWritten.cs")).ShouldBeTrue();
    }

    /// <summary>
    /// Two dialects that both generate the same include would write the same files twice, and the
    /// second would silently replace the first. That is refused, and nothing is published.
    /// </summary>
    [Fact]
    public void TwoDialectsGeneratingTheSameFile_IsAnError_AndPublishesNothing()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string acme = WriteDialect();
        string beta = WriteDialect("beta.xml", AcmeXml.Replace("42777", "42787").Replace("42778", "42788")
                                                      .Replace("ACME_", "BETA_"));
        var (task, engine) = CreateTask(acme);

        var acmeItem = new TaskItem(acme);
        acmeItem.SetMetadata("Emit", "all");
        var betaItem = new TaskItem(beta);
        betaItem.SetMetadata("Emit", "all");
        task.Dialects = [acmeItem, betaItem];

        task.Execute().ShouldBeFalse();

        var error = engine.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("MAVGEN024");
        // Whichever shared file is met first; all three of common's closure are shared.
        error.Message.ShouldNotBeNull().ShouldMatch(@"^Two dialects generate (common|standard|minimal)/\S+\.g\.cs\.");
        error.File.ShouldBe(beta, "reported against the second dialect to generate it");
        Directory.Exists(GeneratedDir).ShouldBeFalse("nothing is published when generation fails");
    }

    [Fact]
    public void AHandWrittenFile_InAGeneratedFolder_KeepsTheFolder()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();
        var (all, _) = CreateTask(dialect);
        all.Dialects[0].SetMetadata("Emit", "all");
        all.Execute().ShouldBeTrue();
        File.WriteAllText(Generated("common/Extensions.cs"), "// mine");

        CreateTask(dialect).Task.Execute().ShouldBeTrue();

        File.Exists(Generated("common/Extensions.cs")).ShouldBeTrue();
        Directory.EnumerateFiles(Generated("common")).ShouldHaveSingleItem("only the generated files were removed");
    }

    [Fact]
    public void UpgradingFromTheSingleFileLayout_RemovesTheOldFile()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        string dialect = WriteDialect();

        // What an earlier generator left behind: one file per dialect, listed in a manifest whose
        // inputs hash can no longer match (the generator changed).
        Directory.CreateDirectory(GeneratedDir);
        File.WriteAllText(Generated("acme.g.cs"), "// old layout");
        File.WriteAllText(Generated("MavlinkBuildInfo.g.cs"),
            "// inputs-hash: " + new string('0', 64) + "\n// output: acme.g.cs\n");

        var (task, engine) = CreateTask(dialect);
        task.Execute().ShouldBeTrue(engine.Summary);

        task.Regenerated.ShouldBeTrue();
        File.Exists(Generated("acme.g.cs")).ShouldBeFalse();
        File.Exists(Generated(AcmeMessage)).ShouldBeTrue();
        File.ReadAllText(Generated("MavlinkBuildInfo.g.cs")).ShouldNotContain("// output: acme.g.cs");
    }

    // ---- validation ------------------------------------------------------------------------------

    [Fact]
    public void MissingInclude_IsAnErrorNamingTheIncluder()
    {
        var (task, engine) = CreateTask(WriteDialect());
        task.IncludePaths = [];

        task.Execute().ShouldBeFalse();
        var error = engine.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("MAVGEN023");
        error.File.ShouldEndWith("acme.xml");
    }

    [Fact]
    public void BadEmit_IsAnError()
    {
        var (task, engine) = CreateTask(WriteDialect());
        task.Dialects[0].SetMetadata("Emit", "everything");

        task.Execute().ShouldBeFalse();
        engine.Errors.ShouldHaveSingleItem().Code.ShouldBe("MAVGEN025");
    }

    [Fact]
    public void WrongGeneratorPath_IsAnError()
    {
        var (task, engine) = CreateTask(WriteDialect());
        task.GeneratorPath = _root;

        task.Execute().ShouldBeFalse();
        engine.Errors.ShouldHaveSingleItem().Code.ShouldBe("MAVGEN030");
    }

    [Fact]
    public void Package_BundlesEveryGeneratorFile()
    {
        string csproj = File.ReadAllText(Path.Combine(RepoRoot, "src", "MavLink.Net.CodeGen", "MavLink.Net.CodeGen.csproj"));

        foreach (string file in MavlinkGenerate.GeneratorFiles)
        {
            // pymavlink/generator/mavcrc.py is packed from $(_PymavlinkSource)generator\mavcrc.py.
            string source = "$(_PymavlinkSource)" + file.Substring("pymavlink/".Length).Replace('/', '\\');
            csproj.ShouldContain(source, customMessage: $"{file} is hashed and imported but not packed");
        }
    }

    [Fact]
    public void FailingGenerator_IsOneErrorNamingTheCause()
    {
        Assert.SkipUnless(HasPython, "Python 3 not found.");
        // A field type mavparse rejects.
        var (task, engine) = CreateTask(WriteDialect(xml: AcmeXml.Replace("type=\"uint8_t\"", "type=\"uint9_t\"")));

        task.Execute().ShouldBeFalse();

        var error = engine.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("MAVGEN032");
        error.Message!.ShouldNotContain("\n");
        error.Message!.ShouldContain("uint9_t");
    }

    [Fact]
    public void IncludeClosure_FollowsIncludesTransitively_RootFirst()
    {
        var closure = IncludeClosure.Resolve(WriteDialect(), [UpstreamXml]);

        closure.Files.Select(Path.GetFileName).ShouldBe(["acme.xml", "common.xml", "standard.xml", "minimal.xml"]);
    }

    [Theory]
    [InlineData("common", "Common")]
    [InlineData("ASLUAV", "Asluav")]
    [InlineData("all_dialects", "AllDialects")]
    [InlineData("3dr", "_3dr")]
    public void Pascal_MatchesTheGeneratorsDialectClassNames(string basename, string expected)
        => MavlinkGenerate.Pascal(basename).ShouldBe(expected);

    [Theory]
    [InlineData(@"C:\d\acme.xml: warning MAVGEN001: message id 150 ...", false, "MAVGEN001", @"C:\d\acme.xml", 0)]
    [InlineData(@"C:\d\acme.xml(12): warning MAVGEN002: MAV_CMD 42001 ...", false, "MAVGEN002", @"C:\d\acme.xml", 12)]
    public void MavgenOutput_ParsesCanonicalDiagnostics(string line, bool isError, string code, string file, int lineNumber)
    {
        var d = MavgenOutput.Parse(line).ShouldNotBeNull();
        d.IsError.ShouldBe(isError);
        d.Code.ShouldBe(code);
        d.File.ShouldBe(file);
        d.Line.ShouldBe(lineNumber);
    }

    [Fact]
    public void MavgenOutput_IgnoresOrdinaryLines_AndTheLxmlNotice()
    {
        MavgenOutput.Parse("Parsing common.xml").ShouldBeNull();
        MavgenOutput.Parse("WARNING: Failed to import lxml module etree.").ShouldBeNull();
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MavLink.Net.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repo root not found.");
    }

    /// <summary>A build engine that records what the task logs.</summary>
    private sealed class RecordingEngine : IBuildEngine
    {
        public List<BuildErrorEventArgs> Errors { get; } = [];

        public List<BuildWarningEventArgs> Warnings { get; } = [];

        public List<string> Messages { get; } = [];

        public string Summary => string.Join("\n", Errors.Select(e => $"{e.Code}: {e.Message}").Concat(Warnings.Select(w => $"{w.Code}: {w.Message}")));

        public bool ContinueOnError => false;

        public int LineNumberOfTaskNode => 0;

        public int ColumnNumberOfTaskNode => 0;

        public string ProjectFileOfTaskNode => "test.csproj";

        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) => true;

        public void LogCustomEvent(CustomBuildEventArgs e) { }

        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);

        public void LogMessageEvent(BuildMessageEventArgs e) => Messages.Add(e.Message ?? string.Empty);

        public void LogWarningEvent(BuildWarningEventArgs e) => Warnings.Add(e);
    }
}
