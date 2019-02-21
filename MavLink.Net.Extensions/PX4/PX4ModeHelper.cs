using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions.PX4
{
    public static class PX4ModeHelper
    {
        public static PX4CustomModes ToPX4Mode(this RcModes rcModes)
        {
            switch (rcModes)
            {
                case RcModes.Auto:
                    return (PX4CustomModes.Mission);
                case RcModes.AltHold:
                    return (PX4CustomModes.Altitude);
                case RcModes.Stabilize:
                case RcModes.Stabilize2:
                    return (PX4CustomModes.Stabilized);
                case RcModes.RTL:
                    return (PX4CustomModes.RTL);
                case RcModes.Loiter:
                    return (PX4CustomModes.Position);
                default:
                    return PX4CustomModes.Position; //uses GPS to attempt to hold position, even in wind
            }
        }
    }
}
