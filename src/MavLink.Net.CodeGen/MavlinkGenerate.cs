using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace MavLink.Net.CodeGen;

/// <summary>
/// Generates split-layout MavLink.Net C# from MAVLink dialect XML, only when its inputs changed.
/// </summary>
/// <remarks>
/// <para>
/// The generated files live in the project and are committed, next to a <c>MavlinkBuildInfo.g.cs</c>
/// manifest. Each build hashes the inputs -- every XML file in each dialect's include closure, the
/// generator's own files, and the options -- and compares that with the manifest. A match does
/// nothing, so machines that never edit the XML (CI included) never need Python. A mismatch runs the
/// bundled pymavlink generator, which does need Python 3, and fails the build with a clear message if
/// there is none.
/// </para>
/// <para>
/// mavgen resolves includes relative to the including file only, so the closure is resolved here
/// against <see cref="IncludePaths"/> and staged flat under <see cref="IntermediateDirectory"/>.
/// </para>
/// </remarks>
public sealed class MavlinkGenerate : Microsoft.Build.Utilities.Task
{
    /// <summary>
    /// Gets or sets the dialect XML files to generate. Metadata: <c>Emit</c> (<c>root</c>, the default,
    /// or <c>all</c> to also generate every included file), <c>Namespace</c> (the root file's namespace;
    /// includes keep theirs), <c>WireProtocol</c> (default <c>2.0</c>).
    /// </summary>
    [Required]
    public ITaskItem[] Dialects { get; set; } = [];

    /// <summary>Gets or sets the folder the generated <c>*.g.cs</c> and the manifest are written to.</summary>
    [Required]
    public string GeneratedDirectory { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder for staging; normally under <c>obj/</c>.</summary>
    [Required]
    public string IntermediateDirectory { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder that contains the <c>pymavlink</c> package.</summary>
    [Required]
    public string GeneratorPath { get; set; } = string.Empty;

    /// <summary>Gets or sets folders searched for included XML after the includer's own folder.</summary>
    public string[] IncludePaths { get; set; } = [];

    /// <summary>
    /// Gets or sets other dialect XML files to check for message id and MAV_CMD collisions. Collisions
    /// are warnings (MAVGEN001/002); generation still succeeds.
    /// </summary>
    public ITaskItem[] CheckAgainst { get; set; } = [];

    /// <summary>Gets or sets an explicit Python 3 interpreter; empty to search.</summary>
    public string? Python { get; set; }

    /// <summary>
    /// Gets or sets whether to regenerate even when the inputs match the manifest. For proving a
    /// machine reproduces the committed output (e.g. a Linux CI agent); needs Python like any
    /// regeneration.
    /// </summary>
    public bool Force { get; set; }

    /// <summary>Gets or sets the namespace of the generated <c>MavlinkBuildInfo</c> class.</summary>
    public string? BuildInfoNamespace { get; set; }

    /// <summary>
    /// Gets or sets whether to remind the project to register its dialect after regenerating. Core,
    /// which registers its built-ins itself, turns this off.
    /// </summary>
    public bool RegistrationHint { get; set; } = true;

    /// <summary>Gets the generated files, manifest included, for the <c>Compile</c> item group.</summary>
    [Output]
    public ITaskItem[] GeneratedFiles { get; private set; } = [];

    /// <summary>Gets whether this run regenerated anything.</summary>
    [Output]
    public bool Regenerated { get; private set; }

    /// <inheritdoc/>
    public override bool Execute()
    {
        try
        {
            Run();
        }
        catch (CodeGenException ex)
        {
            Log.LogError(null, ex.Code, null, ex.File, 0, 0, 0, 0, ex.Message);
        }

        return !Log.HasLoggedErrors;
    }

    // Everything the C# path imports, including mavparse's lazy mavcrc import. The package bundles exactly
    // these (MavLink.Net.CodeGen.csproj), and the tests run the generator from a copy of only these.
    internal static readonly string[] GeneratorFiles =
    [
        "pymavlink/__init__.py",
        "pymavlink/generator/__init__.py",
        "pymavlink/generator/mavgen.py",
        "pymavlink/generator/mavparse.py",
        "pymavlink/generator/mavgen_cs_split.py",
        "pymavlink/generator/mavcrc.py",
        "pymavlink/generator/mavschema.xsd",
        "pymavlink/tools/__init__.py",
        "pymavlink/tools/mavgen.py",
    ];

    private void Run()
    {
        string generatorRoot = Path.GetFullPath(GeneratorPath);
        var generatorHashes = GeneratorFiles.Select(f =>
        {
            string path = Path.Combine(generatorRoot, f);
            if (!File.Exists(path))
            {
                throw new CodeGenException("MAVGEN030", $"Generator file not found: {path}. Check MavlinkGeneratorPath.", null);
            }

            return f + " " + BuildInfo.HashText(path);
        }).ToList();
        string generatorHash = BuildInfo.HashString(string.Join("\n", generatorHashes));

        var jobs = Dialects.Select(item => new Job(item, IncludeClosure.Resolve(item.ItemSpec, IncludePaths))).ToList();
        if (jobs.Count == 0)
        {
            return;
        }

        // Everything that can change the output. CheckAgainst only adds warnings, so it is left out.
        var manifest = new StringBuilder("mavlink-net-codegen 1\n");
        manifest.Append("generator ").Append(generatorHash).Append('\n');
        var xmlHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var job in jobs)
        {
            manifest.Append("dialect ").Append(Path.GetFileName(job.Closure.Root))
                    .Append(" emit=").Append(job.Emit)
                    .Append(" namespace=").Append(job.Namespace)
                    .Append(" wire=").Append(job.WireProtocol).Append('\n');

            foreach (string file in job.Closure.Files)
            {
                string hash = BuildInfo.HashText(file);
                xmlHashes[Path.GetFileName(file)] = hash;
                manifest.Append("xml ").Append(Path.GetFileName(file)).Append(' ').Append(hash).Append('\n');
            }
        }

        string inputsHash = BuildInfo.HashString(manifest.ToString());
        string generatedDir = Path.GetFullPath(GeneratedDirectory);
        string buildInfoPath = Path.Combine(generatedDir, BuildInfo.FileName);
        var previous = BuildInfo.TryRead(buildInfoPath);

        if (!Force
            && previous is not null
            && previous.InputsHash == inputsHash
            && previous.Outputs.All(o => File.Exists(FromManifestPath(generatedDir, o))))
        {
            Log.LogMessage(MessageImportance.Low, "MAVLink dialect code is up to date ({0}).", inputsHash.Substring(0, 12));
            GeneratedFiles = [.. previous.Outputs.Select(o => Item(FromManifestPath(generatedDir, o))), Item(buildInfoPath)];
            return;
        }

        bool forcedOnly = Force && previous is not null && previous.InputsHash == inputsHash;
        var python = CodeGen.Python.Find(Python)
            ?? throw new CodeGenException("MAVGEN010",
                forcedOnly
                    ? "MavlinkForceRegenerate is set, so the dialect code is regenerated even though nothing changed, and that needs Python 3. "
                      + "Install Python 3 (https://www.python.org/downloads/) or set MavlinkPython to an interpreter, or build without MavlinkForceRegenerate."
                    : "The MAVLink dialect XML or the generator changed, so the dialect code must be regenerated, and that needs Python 3. "
                      + "Install Python 3 (https://www.python.org/downloads/) or set MavlinkPython to an interpreter. "
                      + "Machines that don't change the XML don't need Python: commit the regenerated files.",
                jobs[0].Closure.Root);

        string reason = previous is null ? "no manifest"
                        : previous.InputsHash != inputsHash ? "inputs changed"
                        : Force ? "forced by MavlinkForceRegenerate"
                        : "output missing";
        Log.LogMessage(MessageImportance.High, "Regenerating MAVLink dialect code with {0} ({1}).", python, reason);

        // Keyed by path relative to the generated folder, '/'-separated (e.g. common/mavlink_heartbeat_t.g.cs),
        // so the manifest reads the same whichever OS wrote it.
        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string stagingRoot = Path.Combine(Path.GetFullPath(IntermediateDirectory), "mavgen");

        for (int i = 0; i < jobs.Count; i++)
        {
            foreach (var (name, file) in Generate(python, jobs[i], Path.Combine(stagingRoot, i.ToString(System.Globalization.CultureInfo.InvariantCulture)), generatorRoot))
            {
                if (outputs.ContainsKey(name))
                {
                    throw new CodeGenException("MAVGEN024",
                        $"Two dialects generate {name}. Generate each XML file once: use Emit=\"root\" on the dialect that includes the other.", jobs[i].Closure.Root);
                }

                outputs.Add(name, file);
            }
        }

        if (Log.HasLoggedErrors)
        {
            return;
        }

        Publish(generatedDir, previous, outputs);

        var info = new BuildInfo(inputsHash, [.. outputs.Keys.OrderBy(k => k, StringComparer.Ordinal)]);
        info.Write(buildInfoPath, BuildInfoNamespace ?? string.Empty, [.. xmlHashes.Select(x => (x.Key, x.Value))], generatorHash);

        GeneratedFiles = [.. info.Outputs.Select(o => Item(FromManifestPath(generatedDir, o))), Item(buildInfoPath)];
        Regenerated = true;

        Log.LogMessage(MessageImportance.High, "Generated {0} file(s) into {1}. Commit them with {2}.", outputs.Count, generatedDir, BuildInfo.FileName);

        if (RegistrationHint)
        {
            foreach (var job in jobs)
            {
                Log.LogMessage(MessageImportance.High,
                    "Register the generated dialect at startup: MavlinkRegistry.RegisterDialect({0}Dialect.Instance);",
                    Pascal(Path.GetFileNameWithoutExtension(job.Closure.Root)));
            }
        }
    }

    // Returns each generated file as (path relative to the output folder, '/'-separated; full staged path).
    private IEnumerable<(string Name, string File)> Generate(Python python, Job job, string staging, string generatorRoot)
    {
        string xmlDir = Path.Combine(staging, "xml");
        string outDir = Path.Combine(staging, "out");
        var stagedToOriginal = job.Closure.Stage(xmlDir);

        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        Directory.CreateDirectory(outDir);

        var args = new List<string>
        {
            "-m", "pymavlink.tools.mavgen",
            "--lang=CS",
            "--wire-protocol=" + job.WireProtocol,
            "--cs-layout=split",
            "--cs-emit=" + job.Emit,
            "--output=" + outDir,
        };

        if (!string.IsNullOrEmpty(job.Namespace))
        {
            args.Add("--cs-namespace=" + job.Namespace);
        }

        foreach (var other in CheckAgainst)
        {
            args.Add("--cs-check-against");
            args.Add(Path.GetFullPath(other.ItemSpec));
        }

        args.Add(Path.Combine(xmlDir, Path.GetFileName(job.Closure.Root)));

        var stderr = new List<string>();
        int code = python.Run(
            args,
            new Dictionary<string, string> { ["PYTHONPATH"] = generatorRoot },
            line => Report(line, stagedToOriginal),
            line =>
            {
                stderr.Add(line);
                Report(line, stagedToOriginal);
            });

        if (code != 0)
        {
            // One error carrying the last meaningful line (for a Python failure, the exception). The full
            // output is already in the log at detailed verbosity.
            string last = stderr.Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "(no output)";
            throw new CodeGenException("MAVGEN032",
                $"mavgen failed (exit code {code}) for {Path.GetFileName(job.Closure.Root)}: {Unstage(last, stagedToOriginal)} Build with -v:d for the full output.",
                job.Closure.Root);
        }

        // The generator writes a folder per dialect, so search the whole tree.
        string prefix = outDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Directory.GetFiles(outDir, "*.g.cs", SearchOption.AllDirectories)
                        .Select(f => (ToManifestPath(f.Substring(prefix.Length)), f))
                        .ToList();
    }

    private static string ToManifestPath(string relative) => relative.Replace('\\', '/');

    private static string FromManifestPath(string generatedDir, string name)
        => Path.Combine(generatedDir, name.Replace('/', Path.DirectorySeparatorChar));

    private void Report(string line, IReadOnlyDictionary<string, string> stagedToOriginal)
    {
        var diagnostic = MavgenOutput.Parse(line);

        if (diagnostic is null)
        {
            Log.LogMessage(MessageImportance.Low, "mavgen: {0}", Unstage(line, stagedToOriginal));
            return;
        }

        string? file = diagnostic.File is null ? null : Unstage(diagnostic.File, stagedToOriginal);
        string text = Unstage(diagnostic.Text, stagedToOriginal);

        if (diagnostic.IsError)
        {
            Log.LogError(null, diagnostic.Code, null, file, diagnostic.Line, 0, 0, 0, text);
        }
        else
        {
            Log.LogWarning(null, diagnostic.Code, null, file, diagnostic.Line, 0, 0, 0, text);
        }
    }

    // Messages name the staged copies; point them back at the files the user edits.
    private static string Unstage(string text, IReadOnlyDictionary<string, string> stagedToOriginal)
    {
        foreach (var pair in stagedToOriginal)
        {
            text = Replace(text, pair.Key, pair.Value);
        }

        return text;
    }

    private static string Replace(string text, string oldValue, string newValue)
    {
        int index = text.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
        return index < 0 ? text : text.Substring(0, index) + newValue + text.Substring(index + oldValue.Length);
    }

    private void Publish(string generatedDir, BuildInfo? previous, IReadOnlyDictionary<string, string> outputs)
    {
        Directory.CreateDirectory(generatedDir);

        // Only files this task wrote last time; anything else in the folder is left alone.
        var emptiedCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string stale in previous?.Outputs ?? [])
        {
            string path = FromManifestPath(generatedDir, stale);
            if (File.Exists(path) && !outputs.ContainsKey(stale))
            {
                File.Delete(path);
                Log.LogMessage(MessageImportance.Normal, "Removed {0}: no longer generated.", stale);
                emptiedCandidates.Add(Path.GetDirectoryName(path)!);
            }
        }

        // A folder is removed only if a stale output was deleted from it and nothing else is left, so a
        // folder holding anything the task didn't write survives.
        string root = Path.GetFullPath(generatedDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string dir in emptiedCandidates.OrderByDescending(d => d.Length))
        {
            if (!string.Equals(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), root, StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(dir)
                && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }

        foreach (var output in outputs)
        {
            string target = FromManifestPath(generatedDir, output.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(output.Value, target, overwrite: true);
        }
    }

    private static ITaskItem Item(string path) => new TaskItem(path);

    // The generator's dialect class naming: common -> Common, ASLUAV -> Asluav, all_dialects -> AllDialects.
    internal static string Pascal(string name)
    {
        var parts = Regex.Split(name, "[^A-Za-z0-9]+").Where(p => p.Length > 0);
        string result = string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1).ToLowerInvariant()));
        return result.Length == 0 || char.IsDigit(result[0]) ? "_" + result : result;
    }

    private sealed class Job
    {
        public Job(ITaskItem item, IncludeClosure closure)
        {
            Closure = closure;
            Emit = Metadata(item, "Emit", "root").ToLowerInvariant();
            Namespace = Metadata(item, "Namespace", string.Empty);
            WireProtocol = Metadata(item, "WireProtocol", "2.0");

            if (Emit is not ("root" or "all"))
            {
                throw new CodeGenException("MAVGEN025", $"Emit must be 'root' or 'all', not '{Emit}'.", closure.Root);
            }
        }

        public IncludeClosure Closure { get; }

        public string Emit { get; }

        public string Namespace { get; }

        public string WireProtocol { get; }

        private static string Metadata(ITaskItem item, string name, string fallback)
        {
            string value = item.GetMetadata(name);
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}
