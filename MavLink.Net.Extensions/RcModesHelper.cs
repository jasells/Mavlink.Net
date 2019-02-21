using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions
{
    public static class ArduModeHelper
    {
        public static ArduModes ToArduMode(this RcModes rcMode)
        {
            switch (rcMode)
            {
                case RcModes.Auto:
                    return (ArduModes.Auto);
                case RcModes.AltHold:
                    return (ArduModes.AltHold);
                case RcModes.Stabilize:
                case RcModes.Stabilize2:
                    return (ArduModes.Stabilize);
                case RcModes.RTL:
                    return (ArduModes.RTL);
                case RcModes.Loiter:
                    return (ArduModes.Loiter);
                default:
                    return ArduModes.AltHold;
            }
        }

        public static MAV_MODE ToMavMode(this RcModes rcMode)
        {
            switch (rcMode)
            {
                case RcModes.Auto:
                    return (MAV_MODE.GUIDED_ARMED);
                case RcModes.AltHold:
                    return (MAV_MODE.STABILIZE_ARMED);//**Todo: check this!
                case RcModes.Stabilize:
                case RcModes.Stabilize2:
                    return (MAV_MODE.STABILIZE_ARMED);
                case RcModes.RTL:
                    return (MAV_MODE.AUTO_ARMED);
                case RcModes.Loiter:
                    return (MAV_MODE.MANUAL_ARMED);
                default:
                    return MAV_MODE.STABILIZE_ARMED;
            }
        }
    }
}
