using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions.PX4
{
    /// <summary>
    /// used w/ 'MAV_X_Config' params, Type = int32
    /// </summary>
    public enum SerialConfig:int
    {
        Disabled = 0,
        Uart6 = 6,
        Telem1 = 101,
        Telem2 = 102,
        Telem3 = 103,
        Telem4 = 104,
        Gps1 = 201,
        Gps2 = 202
    }

    /// <summary>
    /// MAVLink Mode defines the set of streamed messages (for example the vehicle's attitude) and their sending rates.
    /// </summary>
    public enum MavlinkMode:int
    {
        Normal =0,
        Custom =1,
        OnBoard = 2,
        OSD = 3,
        Magic = 4,
        Config = 5,
        Minimal = 7,
    }

    public enum MavlinkVersion : int
    {
        /// <summary>
        /// start @ Mavlink1.0, negotiable to 2.0
        /// </summary>
        Default = 0,
        Mavlink10 = 1,
        Mavlink20 = 2
    }
}