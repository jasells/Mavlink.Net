namespace MavLink.Net.Utilities;

/// <summary>
/// defines  constants related to Params
/// </summary>
public static class Param
{
    /// <summary>Fixed param_id length per MAVLink.</summary>
    public const int MaxIdLength = 16;
}


/// <summary>
/// Utilities for  converting ASCII &lt;--&gt; string (NULL-padded).
/// </summary>
public static class StringHelpers
{
    /// <summary>
    /// Encode a parameter name (ASCII) into a fixed 16-byte, NUL-padded buffer.
    /// </summary>
    /// <param name="name">Parameter name (ASCII).</param>
    /// <param name="destination">The buffer to output the ascii-bytes</param>
    /// 
    public static void EncodeAscii(this string name, Span<byte> destination)
    {
        int len = Math.Min(Param.MaxIdLength,  name.Length);
        ASCIIEncoding.ASCII.GetBytes(new Span<char>(name.ToCharArray()).Slice(0, len), destination);
    }

    /// <summary>
    /// Decodes a byte[] into a string. 
    /// Stops at the first NUL <em>only if one is present</em>; otherwise returns all characters.
    /// </summary>
    /// <param name="source">Incoming buffer.</param>
    /// <returns>ASCII string decoded from param_id.</returns>
    /// 
    public static string DecodeAscii(this ReadOnlySpan<byte> source) => ASCIIEncoding.ASCII.GetString(source);

    public static string? DecodeAscii(this byte[] source)
    {
        // find first null-char
        int end = Array.IndexOf(source, (byte)0x00);
        ReadOnlySpan<byte> span = source;

        // the c-style string is empty, so let's return null for .net-style null-string
        if (end == 0) { return null; }

        end = end < 0 ? source.Length : end;

        return span.Slice(0, end).DecodeAscii();
    }
}
