namespace MavLink.Net.TestKit;

/// <summary>
/// Theory data with one row per message, so each message is its own named result in test reports.
/// </summary>
/// <remarks>
/// Rows hold names rather than the <see cref="MavlinkMessageInfo"/>: strings are serializable, which lets
/// Test Explorer list, filter and rerun each message. Turn them back into the message with <see cref="Find"/>.
/// </remarks>
public static class DialectMessages
{
    /// <summary>Gets one row (dialect name, message name) per message of <paramref name="dialects"/>.</summary>
    /// <param name="dialects"> The dialects. </param>
    /// <returns> The rows, labelled <c>dialect: MESSAGE (id)</c>, with a <c>Dialect</c> trait. </returns>
    public static IEnumerable<TheoryDataRow<string, string>> Rows(params IEnumerable<IMavlinkDialect> dialects)
        => from dialect in dialects
           from message in dialect.Messages
           select new TheoryDataRow<string, string>(dialect.Name, message.Name)
           {
               Label = $"{dialect.Name}: {message.Name} ({message.MsgId})",
           }.WithTrait("Dialect", dialect.Name);

    /// <summary>Finds a dialect's message by name.</summary>
    /// <param name="dialect"> The dialect. </param>
    /// <param name="message"> The message name, e.g. <c>ATTITUDE</c>. </param>
    /// <returns> The message. </returns>
    public static MavlinkMessageInfo Find(IMavlinkDialect dialect, string message)
        => dialect.Messages.Single(m => m.Name == message);
}
