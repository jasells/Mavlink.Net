using MavLink.Net.Utilities;

namespace MavLink.Net;

/// <summary>
/// The vehicle-facing commands every autopilot shares, and the extension points autopilot-specific
/// controllers (<c>Px4Controller</c>, <c>ArduPilotController</c>) override.
/// </summary>
public partial class MavController
{
    #region discovered vehicle

    /// <summary>
    /// Gets the autopilot the discovered vehicle reported in its first HEARTBEAT, or null until
    /// <see cref="StartAsync"/> has succeeded.
    /// </summary>
    public MAV_AUTOPILOT? Autopilot => IsStarted ? _firstHeartbeat.autopilot : null;

    /// <summary>
    /// Gets the vehicle type the discovered vehicle reported in its first HEARTBEAT, or null until
    /// <see cref="StartAsync"/> has succeeded.
    /// </summary>
    public MAV_TYPE? VehicleType => IsStarted ? _firstHeartbeat.type : null;
    #endregion

    #region extension points

    /// <summary>
    /// Runs once <see cref="StartAsync"/> has found the vehicle and the controller is started. The
    /// base does nothing.
    /// </summary>
    /// <remarks>
    /// The place for per-autopilot setup: registering a dialect, requesting message intervals,
    /// checking the autopilot type. <see cref="Commander"/> and <see cref="TargetSystem"/> are set.
    /// An exception propagates out of <see cref="StartAsync"/>, but the controller stays started --
    /// the commander is already live -- so the caller decides whether to dispose it.
    /// </remarks>
    /// <param name="heartbeat"> The HEARTBEAT the vehicle was discovered by. </param>
    /// <param name="cancellationToken"> The token passed to <see cref="StartAsync"/>. </param>
    /// <returns> A task that completes when setup is done. </returns>
    protected virtual Task OnStartedAsync(mavlink_heartbeat_t heartbeat, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// Runs once at the start of teardown, from <see cref="Dispose"/> or <see cref="DisposeAsync"/>,
    /// while the commander and listener are still alive. The base does nothing.
    /// </summary>
    /// <remarks>
    /// For a derived class to release what it added (subscriptions, timers). Must not throw.
    /// </remarks>
    protected virtual void OnDisposing()
    {
    }

    /// <summary>
    /// Names the flight mode a HEARTBEAT reports.
    /// </summary>
    /// <remarks>
    /// The base knows only the generic part: the base_mode flags, plus the raw custom_mode when the
    /// custom-mode flag is set. Autopilot controllers override this to decode custom_mode, e.g.
    /// <c>AUTO.MISSION</c> for PX4 or <c>LOITER</c> for ArduPilot. Use it with the heartbeat stream:
    /// <c>mav.HeartbeatRx.Select(h =&gt; mav.DescribeMode(h.Payload))</c>.
    /// </remarks>
    /// <param name="heartbeat"> The HEARTBEAT to describe. </param>
    /// <returns> A human-readable mode name. </returns>
    public virtual string DescribeMode(in mavlink_heartbeat_t heartbeat)
        => MavModeFlags.IsCustomModeEnabled(heartbeat.base_mode)
            ? $"CUSTOM(0x{heartbeat.custom_mode:X8})"
            : MavModeFlags.Describe(heartbeat.base_mode);
    #endregion

    #region commands

    /// <summary>
    /// Arms or disarms the vehicle (MAV_CMD_COMPONENT_ARM_DISARM).
    /// </summary>
    /// <remarks>
    /// <para>
    /// An ACCEPTED ack means the autopilot took the command. Confirm the state from HEARTBEAT
    /// base_mode (<see cref="MavModeFlags.IsArmed"/>). A DENIED or TEMPORARILY_REJECTED ack usually
    /// means a pre-arm check failed; the reason arrives as STATUSTEXT (<see cref="StatusTextRx"/>).
    /// </para>
    /// <para>
    /// <paramref name="force"/> sends the magic value 21196 in param2, which both PX4 and ArduPilot
    /// treat as "skip the checks" (arming) or "even in flight" (disarming). Dangerous; for testing.
    /// </para>
    /// </remarks>
    /// <param name="arm"> True to arm, false to disarm. </param>
    /// <param name="force"> Bypass pre-arm checks, or disarm in flight. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public virtual Task<CommandOutcome> ArmAsync(bool arm,
                                                 bool force = false,
                                                 TimeSpan? timeout = null,
                                                 CancellationToken cancellationToken = default)
    {
        var commander = RequireCommander();

        var command = new mavlink_command_long_t
        {
            param1 = arm ? 1 : 0,
            param2 = force ? ForceArmMagic : 0,
        };

        return commander.SendCommandAsync(MAV_CMD.COMPONENT_ARM_DISARM, command, timeout ?? AckTimeout, cancellationToken);
    }

    /// <summary>
    /// Asks the vehicle to send a message at a fixed interval (MAV_CMD_SET_MESSAGE_INTERVAL).
    /// </summary>
    /// <remarks>
    /// The current way to set telemetry rates on both PX4 and ArduPilot; it superseded
    /// REQUEST_DATA_STREAM in 2015. An ACCEPTED ack means the vehicle took the request; the rate
    /// actually used can be capped by the link.
    /// </remarks>
    /// <param name="messageId"> The message to stream. </param>
    /// <param name="interval">
    /// How often. Null restores the vehicle's default rate; <see cref="Timeout.InfiniteTimeSpan"/>
    /// stops the message.
    /// </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="interval"/> is zero, negative (other than infinite), or longer than ~35 minutes.
    /// </exception>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    public virtual Task<CommandOutcome> SetMessageIntervalAsync(uint messageId,
                                                                TimeSpan? interval,
                                                                TimeSpan? timeout = null,
                                                                CancellationToken cancellationToken = default)
    {
        // param2 is microseconds as a float: -1 disables, 0 requests the default rate.
        float micros = interval switch
        {
            null => 0,
            { } i when i == Timeout.InfiniteTimeSpan => -1,
            { } i when i > TimeSpan.Zero && i.TotalMicroseconds <= int.MaxValue => (float)i.TotalMicroseconds,
            _ => throw new ArgumentOutOfRangeException(nameof(interval), interval,
                     "The interval must be positive and at most int.MaxValue microseconds, null for the default rate, or Timeout.InfiniteTimeSpan to stop."),
        };

        var commander = RequireCommander();

        var command = new mavlink_command_long_t
        {
            param1 = messageId,
            param2 = micros,
        };

        return commander.SendCommandAsync(MAV_CMD.SET_MESSAGE_INTERVAL, command, timeout ?? AckTimeout, cancellationToken);
    }

    /// <summary>
    /// Asks the vehicle to send <typeparamref name="T"/> at a fixed interval. See
    /// <see cref="SetMessageIntervalAsync(uint, TimeSpan?, TimeSpan?, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="T"> The generated message struct. </typeparam>
    /// <param name="interval"> How often; null for the default rate, infinite to stop. </param>
    /// <param name="timeout"> Per-attempt ack budget. Defaults to <see cref="AckTimeout"/>. </param>
    /// <param name="cancellationToken"> Abandons the wait. </param>
    /// <returns> The command outcome. </returns>
    public Task<CommandOutcome> SetMessageIntervalAsync<T>(TimeSpan? interval,
                                                           TimeSpan? timeout = null,
                                                           CancellationToken cancellationToken = default)
        where T : struct, IMavlinkMessage<T>
        => SetMessageIntervalAsync(T.MsgId, interval, timeout, cancellationToken);

    /// <summary>MAV_CMD_COMPONENT_ARM_DISARM param2 value that forces arming or disarming.</summary>
    private const float ForceArmMagic = 21196;

    /// <summary>
    /// Gets the commander for a vehicle command, throwing as the built-in commands do when the
    /// controller is disposed or not yet started. For derived controllers' own commands.
    /// </summary>
    /// <returns> The commander. </returns>
    /// <exception cref="InvalidOperationException"> <see cref="StartAsync"/> has not succeeded. </exception>
    /// <exception cref="ObjectDisposedException"> This controller has been disposed. </exception>
    protected MavCommander RequireCommander()
    {
        RequireStarted();
        return Commander!;
    }
    #endregion
}
