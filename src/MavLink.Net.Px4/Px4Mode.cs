namespace MavLink.Net.Px4;

/// <summary>
/// A PX4 flight mode: a custom main mode and, for AUTO and POSCTL, a sub mode. Baseline PX4 v1.12.
/// </summary>
/// <remarks>
/// The named values are the modes QGroundControl offers. Any other combination -- a newer or custom
/// firmware's mode -- is just <c>new Px4Mode(main, sub)</c>. Name it with
/// <see cref="Px4CustomMode.RegisterMainMode"/>/<see cref="Px4CustomMode.RegisterSubMode"/>.
/// </remarks>
/// <param name="MainMode"> The custom main mode, e.g. <see cref="Px4CustomMode.Auto"/>. </param>
/// <param name="SubMode"> The sub mode; 0 for none. </param>
public readonly record struct Px4Mode(byte MainMode, byte SubMode = 0)
{
    /// <summary>Manual.</summary>
    public static Px4Mode Manual { get; } = new(Px4CustomMode.Manual);

    /// <summary>Stabilized.</summary>
    public static Px4Mode Stabilized { get; } = new(Px4CustomMode.Stabilized);

    /// <summary>Acro.</summary>
    public static Px4Mode Acro { get; } = new(Px4CustomMode.Acro);

    /// <summary>Altitude (ALTCTL).</summary>
    public static Px4Mode Altitude { get; } = new(Px4CustomMode.Altitude);

    /// <summary>Position (POSCTL).</summary>
    public static Px4Mode Position { get; } = new(Px4CustomMode.Position);

    /// <summary>Orbit (POSCTL.ORBIT).</summary>
    public static Px4Mode Orbit { get; } = new(Px4CustomMode.Position, Px4CustomMode.PosctlOrbit);

    /// <summary>Offboard.</summary>
    public static Px4Mode Offboard { get; } = new(Px4CustomMode.Offboard);

    /// <summary>Hold (AUTO.LOITER).</summary>
    public static Px4Mode Hold { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoLoiter);

    /// <summary>Mission (AUTO.MISSION).</summary>
    public static Px4Mode Mission { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoMission);

    /// <summary>Return (AUTO.RTL).</summary>
    public static Px4Mode ReturnToLaunch { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoRtl);

    /// <summary>Land (AUTO.LAND).</summary>
    public static Px4Mode Land { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoLand);

    /// <summary>Takeoff (AUTO.TAKEOFF).</summary>
    public static Px4Mode Takeoff { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoTakeoff);

    /// <summary>Follow target (AUTO.FOLLOW_TARGET).</summary>
    public static Px4Mode FollowTarget { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoFollowTarget);

    /// <summary>Precision land (AUTO.PRECLAND).</summary>
    public static Px4Mode PrecisionLand { get; } = new(Px4CustomMode.Auto, Px4CustomMode.AutoPrecland);

    /// <summary>Gets the custom_mode word HEARTBEAT reports for this mode.</summary>
    public uint CustomMode => Px4CustomMode.CustomMode(MainMode, SubMode);

    /// <summary>Gets the mode's name, e.g. <c>AUTO.MISSION</c>.</summary>
    public string Name => Px4CustomMode.Name(CustomMode);

    /// <summary>The mode a HEARTBEAT custom_mode encodes.</summary>
    /// <param name="customMode"> HEARTBEAT.custom_mode. </param>
    /// <returns> The mode. </returns>
    public static Px4Mode FromCustomMode(uint customMode)
        => new(Px4CustomMode.MainMode(customMode), Px4CustomMode.SubMode(customMode));

    /// <inheritdoc/>
    public override string ToString() => Name;
}
