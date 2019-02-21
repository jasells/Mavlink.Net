using System;
using System.Collections.Generic;
using System.Text;
using MavLink.Net.Generated;

namespace MavLink.Net.Extensions.PX4
{
    /// <summary>
    /// encapsulates the settable modes for a PX4 AP.  Each mode is a combination of <see cref="PX4MainMode"/> and <see cref="PX4SubModeAuto"/> or <see cref="PX4SubModePosCtl"/> <para/>
    /// This is really only so that PX4's main/sub mode paradigm can fit into Mavlink's single <see cref="mavlink_set_mode_t.custom_mode"/> field. <para/>
    /// should be the same as qGroundControl's list of modes.
    /// </summary>
    public enum PX4CustomModes
    {
        #region man modes

        /// <summary>
        /// least assistance, stick inputs are passed as roll, pitch yaw, *rate* commands
        /// </summary>
        Acro = PX4MainMode.ACRO << 16,

        /// <summary>
        /// combines Acro and Stabilized modes, based on RC stick location : near center = <see cref="Stabilized"/>
        /// </summary>
        Ratitude = PX4MainMode.RATTITUDE << 16,

        /// <summary>
        /// more assistance than <see cref="Acro"/>
        /// </summary>
        Manual = PX4MainMode.AUTO << 16,

        /// <summary>
        /// more assistance than <see cref="Manual"/>
        /// </summary>
        Stabilized = PX4MainMode.STABILIZED << 16,

        #endregion

        #region assisted manual modes

        Altitude = PX4MainMode.ALTCTL << 16,

        /// <summary>
        /// holds current position when sticks are centered. 
        /// roll/pitch input rx from pilot controls speed pver ground, yaw same as <see cref="Manual"/>,
        /// throttle controls climb rate as in <see cref="Altitude"/>
        /// </summary>
        Position = PX4MainMode.POSCTL << 16,

        #endregion

        #region auto modes

        Mission =  PX4MainMode.AUTO << 16 | (PX4SubModeAuto.MISSION << 24),

        /// <summary>
        /// holds current position, manual input
        /// </summary>
        Loiter = PX4MainMode.AUTO << 16 | (PX4SubModeAuto.LOITER << 24),

        /// <summary>
        /// returns to launch point, or lands immediately, depending on altitude. if altitude is lower than return alt, will auto-land @ current location
        /// </summary>
        RTL = PX4SubModeAuto.LAND << 24 | (PX4MainMode.AUTO << 16),
        #endregion

        /// <summary>
        /// companion computer is providing nav/guidance to the autopilot via a direct serial connection.
        /// </summary>
        OffBoard = PX4MainMode.OFFBOARD << 16,
    }

    public enum PX4MainMode
    {
        MANUAL = 1,

        ALTCTL,

        POSCTL,

        AUTO,

        ACRO,

        OFFBOARD,

        STABILIZED,

        RATTITUDE,

        /// <summary>
        /// unused, but reserved for future use
        /// </summary>
        SIMPLE /*  */
    }

    public enum PX4SubModeAuto
    {
        READY = 1,

        TAKEOFF,

        LOITER,

        MISSION,

        RTL,

        LAND,

        RTGS,

        TARGET,

        PRECLAND
    }


    public enum PX4SubModePosCtl
    {
        POSCTL = 0,

        ORBIT
    }
}
