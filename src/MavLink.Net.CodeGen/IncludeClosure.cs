using System.Xml;

namespace MavLink.Net.CodeGen;

/// <summary>
/// Resolves a dialect XML file and everything it includes, transitively.
/// </summary>
/// <remarks>
/// mavgen resolves <c>&lt;include&gt;</c> relative to the including file's folder only. A consumer's
/// <c>acme.xml</c> includes <c>common.xml</c> from the package's bundled copy, so the closure is
/// resolved here instead -- the including file's folder first, then each include path in order -- and
/// staged flat for mavgen (see <see cref="Stage"/>). Flat staging means two files in one closure may not
/// share a base name.
/// </remarks>
internal sealed class IncludeClosure
{
    private IncludeClosure(IReadOnlyList<string> files) => Files = files;

    /// <summary>Gets the closure, root first, then includes in first-seen order. Full paths.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>Gets the root XML file.</summary>
    public string Root => Files[0];

    /// <summary>
    /// Resolves the closure of <paramref name="root"/>.
    /// </summary>
    /// <param name="root"> The dialect XML file. </param>
    /// <param name="includePaths"> Folders searched, in order, after the including file's own folder. </param>
    /// <returns> The closure. </returns>
    /// <exception cref="CodeGenException"> A file is missing, or two files share a base name. </exception>
    public static IncludeClosure Resolve(string root, IEnumerable<string> includePaths)
    {
        var searchPaths = includePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Path.GetFullPath).ToList();
        string rootPath = Path.GetFullPath(root);

        if (!File.Exists(rootPath))
        {
            throw new CodeGenException("MAVGEN020", $"Dialect XML not found: {rootPath}", null);
        }

        var ordered = new List<string>();
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        pending.Enqueue(rootPath);

        while (pending.Count > 0)
        {
            string file = pending.Dequeue();
            string name = Path.GetFileName(file);

            if (byName.TryGetValue(name, out string? seen))
            {
                if (!SamePath(seen, file))
                {
                    throw new CodeGenException("MAVGEN021",
                        $"Two dialect files named {name} in one include closure: {seen} and {file}. Rename one.", file);
                }

                continue;
            }

            byName.Add(name, file);
            ordered.Add(file);

            foreach (string include in ReadIncludes(file))
            {
                pending.Enqueue(Find(include, file, searchPaths));
            }
        }

        return new IncludeClosure(ordered);
    }

    /// <summary>
    /// Copies the closure into <paramref name="directory"/>, flat, with every include rewritten to the
    /// bare file name so mavgen finds it next to the includer.
    /// </summary>
    /// <param name="directory"> The staging folder; created if needed, and cleared of XML first. </param>
    /// <returns> Staged path to original path, for mapping mavgen's messages back. </returns>
    public IReadOnlyDictionary<string, string> Stage(string directory)
    {
        Directory.CreateDirectory(directory);

        foreach (string stale in Directory.GetFiles(directory, "*.xml"))
        {
            File.Delete(stale);
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in Files)
        {
            string staged = Path.Combine(directory, Path.GetFileName(file));
            string text = File.ReadAllText(file);
            text = IncludeElement.Replace(text, m => "<include>" + Path.GetFileName(m.Groups[1].Value.Trim()) + "</include>");
            File.WriteAllText(staged, text);
            map[staged] = file;
        }

        return map;
    }

    private static readonly System.Text.RegularExpressions.Regex IncludeElement =
        new(@"<include>\s*([^<]+?)\s*</include>", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static IEnumerable<string> ReadIncludes(string file)
    {
        var includes = new List<string>();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

        try
        {
            using var reader = XmlReader.Create(file, settings);

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "include" && reader.Depth == 1)
                {
                    includes.Add(reader.ReadElementContentAsString().Trim());
                }
            }
        }
        catch (XmlException ex)
        {
            throw new CodeGenException("MAVGEN022", $"Not valid XML: {ex.Message}", file);
        }

        return includes;
    }

    private static string Find(string include, string includer, IReadOnlyList<string> searchPaths)
    {
        var candidates = new List<string> { Path.Combine(Path.GetDirectoryName(includer)!, include) };
        candidates.AddRange(searchPaths.Select(p => Path.Combine(p, include)));

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new CodeGenException("MAVGEN023",
            $"Included file {include} not found next to {Path.GetFileName(includer)} or in MavlinkIncludePath ({string.Join("; ", searchPaths)}).",
            includer);
    }

    private static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A failure with an MSBuild error code and, when known, the file it concerns.</summary>
internal sealed class CodeGenException : Exception
{
    public CodeGenException(string code, string message, string? file)
        : base(message)
    {
        Code = code;
        File = file;
    }

    public string Code { get; }

    public string? File { get; }
}
