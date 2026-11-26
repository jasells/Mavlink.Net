using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MavLink.Net.CodeGen;

/// <summary>
/// Finds a Python 3 interpreter and runs it.
/// </summary>
internal sealed class Python
{
    private Python(string executable, IReadOnlyList<string> prefixArgs)
    {
        Executable = executable;
        PrefixArgs = prefixArgs;
    }

    /// <summary>Gets the interpreter (or launcher) to start.</summary>
    public string Executable { get; }

    /// <summary>Gets arguments that go before the script's, e.g. <c>-3</c> for the Windows <c>py</c> launcher.</summary>
    public IReadOnlyList<string> PrefixArgs { get; }

    /// <inheritdoc/>
    public override string ToString() => PrefixArgs.Count == 0 ? Executable : Executable + " " + string.Join(" ", PrefixArgs);

    /// <summary>
    /// Finds Python 3: <paramref name="explicitPath"/> if given, else <c>py -3</c>, <c>python3</c> and
    /// <c>python</c> on PATH, else the per-user python.org install folders on Windows.
    /// </summary>
    /// <param name="explicitPath"> The <c>MavlinkPython</c> property; empty to search. </param>
    /// <returns> The interpreter, or null when none runs as Python 3. </returns>
    public static Python? Find(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var given = new Python(explicitPath!, []);
            return given.IsPython3() ? given : null;
        }

        var candidates = new List<Python>
        {
            new("py", ["-3"]),
            new("python3", []),
            new("python", []),
        };

        string? localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        string userInstalls = string.IsNullOrEmpty(localAppData) ? string.Empty : Path.Combine(localAppData, "Programs", "Python");

        if (Directory.Exists(userInstalls))
        {
            candidates.AddRange(Directory.GetDirectories(userInstalls, "Python3*")
                                         .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                                         .Select(d => Path.Combine(d, "python.exe"))
                                         .Where(File.Exists)
                                         .Select(p => new Python(p, [])));
        }

        return candidates.FirstOrDefault(c => c.IsPython3());
    }

    /// <summary>
    /// Runs the interpreter with <paramref name="args"/>, collecting stdout and stderr line by line.
    /// </summary>
    public int Run(IEnumerable<string> args, IDictionary<string, string> environment, Action<string> onStdout, Action<string> onStderr, int timeoutMs = 300_000)
    {
        var start = new ProcessStartInfo(Executable, string.Join(" ", PrefixArgs.Concat(args).Select(Quote)))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // UTF-8 I/O regardless of the console code page; no .pyc files in the package folder.
        start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        start.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"] = "1";
        foreach (var pair in environment)
        {
            start.EnvironmentVariables[pair.Key] = pair.Value;
        }

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onStdout(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onStderr(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            throw new CodeGenException("MAVGEN031", $"Python did not finish within {timeoutMs / 1000}s.", null);
        }

        // The parameterless overload waits for the redirected streams to drain.
        process.WaitForExit();
        return process.ExitCode;
    }

    private bool IsPython3()
    {
        try
        {
            string? major = null;
            int code = Run(["-c", "import sys; print(sys.version_info[0])"], new Dictionary<string, string>(),
                           line => major ??= line.Trim(), _ => { }, timeoutMs: 15_000);
            return code == 0 && major == "3";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or CodeGenException)
        {
            // Not installed, or the Windows Store alias that only prints an install hint.
            return false;
        }
    }

    // Windows command-line quoting, sufficient for paths and plain options (no embedded quotes expected).
    private static string Quote(string arg)
        => arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0 ? arg : "\"" + arg.Replace("\"", "\\\"") + "\"";
}

/// <summary>
/// Classifies mavgen's output lines into MSBuild diagnostics.
/// </summary>
internal static class MavgenOutput
{
    // `file(line): warning CODE: text` or `file: warning CODE: text` (the --cs-check-against format).
    private static readonly Regex Canonical = new(
        @"^(?<file>.+?)(?:\((?<line>\d+)\))?:\s*(?<kind>warning|error)\s+(?<code>[A-Z]+\d+)\s*:\s*(?<text>.*)$",
        RegexOptions.CultureInvariant);

    /// <summary>A diagnostic parsed from a line, or null for ordinary output.</summary>
    public static Diagnostic? Parse(string line)
    {
        var m = Canonical.Match(line);

        if (m.Success)
        {
            int lineNumber = m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            return new Diagnostic(m.Groups["kind"].Value == "error", m.Groups["code"].Value, m.Groups["file"].Value, lineNumber, m.Groups["text"].Value);
        }

        // mavgen's own free-form warnings, e.g. a raw text name clash reported by the C# generator.
        if (line.StartsWith("WARNING:", StringComparison.Ordinal) && line.IndexOf("lxml", StringComparison.Ordinal) < 0)
        {
            return new Diagnostic(false, "MAVGEN000", null, 0, line.Substring("WARNING:".Length).Trim());
        }

        return null;
    }

    /// <summary>A warning or error from mavgen.</summary>
    public sealed class Diagnostic
    {
        public Diagnostic(bool isError, string code, string? file, int line, string text)
        {
            IsError = isError;
            Code = code;
            File = file;
            Line = line;
            Text = text;
        }

        public bool IsError { get; }

        public string Code { get; }

        public string? File { get; set; }

        public int Line { get; }

        public string Text { get; }
    }
}
