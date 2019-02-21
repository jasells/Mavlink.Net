using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions
{
    /// <summary>
    /// Flightmodes for RC override of Chan5
    /// </summary>
    public enum RcModes : ushort
    {
        Unknown = 0,

        Stabilize = 1147,

        /// <summary>
        /// Maintains altitude + GPS position
        /// </summary>
        Loiter = 1325,

        /// <summary>
        /// follows mission waypoints
        /// </summary>
        Auto = 1428,

        Stabilize2 = 1581,

        /// <summary>
        /// hold current alt
        /// </summary>
        AltHold = 1683,

        /// <summary>
        ///return to launch
        /// </summary>
        RTL = 1862

    }
}
