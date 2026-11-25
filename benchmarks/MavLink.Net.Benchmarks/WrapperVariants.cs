using MavLink.Net;

namespace MavLink.Net.Benchmarks;

/// <summary>
/// Variant A: the shipping shape of <see cref="MavlinkMessage{T}"/> -- a readonly struct that decodes
/// on every read.
/// </summary>
/// <remarks>
/// The three variants are replicas rather than edits to the real type, so all three can be measured in
/// one BenchmarkDotNet run. Cross-run comparison is unreliable here (see README: compare runs from the
/// same machine). Each wraps a real <see cref="MavlinkMessageFrame"/> by value so the copy costs match.
/// Only the members the benchmarks touch are present.
/// </remarks>
/// <typeparam name="T"> The generated Pack=1 payload struct. </typeparam>
public readonly struct MsgReadonly<T>
    where T : unmanaged
{
    private readonly MavlinkMessageFrame _frame;

    /// <summary>Initializes a new instance of the <see cref="MsgReadonly{T}"/> struct.</summary>
    /// <param name="frame"> The decoded frame. </param>
    public MsgReadonly(MavlinkMessageFrame frame) => _frame = frame;

    /// <summary>Gets the decoded payload, reinterpreting the bytes on each read.</summary>
    public T Payload => _frame.Payload<T>();

    /// <summary>Gets the message id.</summary>
    public uint MsgId => _frame.MsgId;
}

/// <summary>
/// Variant B: the working-tree edit -- a mutable struct memoizing the decoded payload.
/// </summary>
/// <remarks>
/// <c>readonly</c> has to come off the declaration for the cache field to be assignable (CS8340), so
/// this variant pays for defensive copies as well as for the larger struct.
/// </remarks>
/// <typeparam name="T"> The generated Pack=1 payload struct. </typeparam>
public struct MsgCached<T>
    where T : unmanaged
{
    private readonly MavlinkMessageFrame _frame;
    private T? _msg;

    /// <summary>Initializes a new instance of the <see cref="MsgCached{T}"/> struct.</summary>
    /// <param name="frame"> The decoded frame. </param>
    public MsgCached(MavlinkMessageFrame frame)
    {
        _frame = frame;
        _msg = null;
    }

    /// <summary>Gets the decoded payload, decoding once per copy of this struct.</summary>
    public T Payload => _msg ??= _frame.Payload<T>();

    /// <summary>Gets the message id.</summary>
    public readonly uint MsgId => _frame.MsgId;
}

/// <summary>
/// Variant C: a class wrapper -- reference copies, and a cache shared by every holder.
/// </summary>
/// <typeparam name="T"> The generated Pack=1 payload struct. </typeparam>
public sealed class MsgClass<T>
    where T : unmanaged
{
    private readonly MavlinkMessageFrame _frame;
    private T? _msg;

    /// <summary>Initializes a new instance of the <see cref="MsgClass{T}"/> class.</summary>
    /// <param name="frame"> The decoded frame. </param>
    public MsgClass(MavlinkMessageFrame frame) => _frame = frame;

    /// <summary>Gets the decoded payload, decoding once for the lifetime of this instance.</summary>
    public T Payload => _msg ??= _frame.Payload<T>();

    /// <summary>Gets the message id.</summary>
    public uint MsgId => _frame.MsgId;
}
