namespace MavLink.Net
{
    public interface IParameterOutcome
    {
        int Attempts { get; init; }
        int Count { get; init; }
        TimeSpan Elapsed { get; init; }
        int Index { get; init; }
        bool IsCacheHit { get; }
        bool IsTimeout { get; }
        string Name { get; init; }
        bool Received { get; init; }
        MAVLink.MAV_PARAM_TYPE Type { get; init; }
        float Value { get; init; }
        static abstract ParameterOutcome FromCache(string name, Parameter cached, TimeSpan elapsed);
        static abstract ParameterOutcome FromReceived(string name, Parameter received, int attempts, TimeSpan elapsed);
        static abstract ParameterOutcome Timeout(string name, int attempts, TimeSpan elapsed);
        void Deconstruct(out string Name, out float Value, out MAVLink.MAV_PARAM_TYPE Type, out int Index, out int Count, out bool Received, out int Attempts, out TimeSpan Elapsed);
        bool Equals(object obj);
        bool Equals(ParameterOutcome other);
        int GetHashCode();
        string ToString();
    }

    /// <summary>
    /// Describes the result of a parameter operation (read, set, bulk load).
    /// Immutable and value-type for low overhead in hot paths.
    /// </summary>
    [DebuggerDisplay("{DebuggerDisplay,nq}")]
    public readonly record struct ParameterOutcome(
        string Name,
        float Value,
        MAVLink.MAV_PARAM_TYPE Type,
        int Index,
        int Count,
        bool Received,
        int Attempts,
        TimeSpan Elapsed) : IParameterOutcome
    {
        /// <summary>True if satisfied from cache (no link message received in this call).</summary>
        public bool IsCacheHit => !Received && Attempts == 0;

        /// <summary>True if this operation timed out after one or more attempts.</summary>
        public bool IsTimeout => !Received && Attempts > 0;

        private string DebuggerDisplay =>
            Received
                ? $"PARAM_VALUE[{Name}]={Value} ({Type}) idx={Index}/{Count}, attempts={Attempts}, elapsed={Elapsed.TotalMilliseconds:F0}ms"
                : IsCacheHit
                    ? $"CACHE[{Name}]={Value} ({Type}) idx={Index}/{Count}, elapsed={Elapsed.TotalMilliseconds:F0}ms"
                    : $"TIMEOUT[{Name}] attempts={Attempts}, elapsed={Elapsed.TotalMilliseconds:F0}ms";

        /// <summary>String representation for logs/diagnostics.</summary>
        public override string ToString() =>
            Received
                ? $"PARAM_VALUE[{Name}]={Value} ({Type}) idx={Index}/{Count} in {Elapsed.TotalMilliseconds:F0} ms after {Attempts} attempt(s)"
                : IsCacheHit
                    ? $"CACHE[{Name}]={Value} ({Type}) idx={Index}/{Count} in {Elapsed.TotalMilliseconds:F0} ms"
                    : $"PARAM_VALUE[{Name}] not received (timeout) after {Attempts} attempt(s) in {Elapsed.TotalMilliseconds:F0} ms";

        // ---- Factory helpers ----

        /// <summary>Create an outcome for a cache hit (no network traffic).</summary>
        public static ParameterOutcome FromCache(
            string name,
            Parameter cached,
            TimeSpan elapsed) =>
            new(
                Name: name,
                Value: cached.Value,
                Type: cached.Type,
                Index: cached.Index,
                Count: cached.Count,
                Received: false,
                Attempts: 0,
                Elapsed: elapsed);

        /// <summary>Create an outcome from a freshly received PARAM_VALUE.</summary>
        public static ParameterOutcome FromReceived(
            string name,
            Parameter received,
            int attempts,
            TimeSpan elapsed) =>
            new(
                Name: name,
                Value: received.Value,
                Type: received.Type,
                Index: received.Index,
                Count: received.Count,
                Received: true,
                Attempts: attempts,
                Elapsed: elapsed);

        /// <summary>Create an outcome that represents a timeout (no PARAM_VALUE received).</summary>
        public static ParameterOutcome Timeout(
            string name,
            int attempts,
            TimeSpan elapsed) =>
            new(
                Name: name,
                Value: default,
                Type: default,
                Index: -1,
                Count: 0,
                Received: false,
                Attempts: attempts,
                Elapsed: elapsed);
    }
}
