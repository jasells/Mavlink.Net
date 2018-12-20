
using MavLink.Net.Generated;

namespace MavLink.Net.Core
{
    public enum MavlinkWireVersion
    {
        /// <summary>
        /// Mavlink 1.0
        /// </summary>
        Mavlink10 = Constants.MAVLINK_STX_MAVLINK1,

        /// <summary>
        /// Mavlink 2.0
        /// </summary>
        Mavlink20 = Constants.MAVLINK_STX,
    }
}