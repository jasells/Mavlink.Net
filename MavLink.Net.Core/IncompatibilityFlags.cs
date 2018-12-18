using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core
{
    /// <summary>
    /// Represents the incompatibility flag byte in MAvlink2.0
    /// </summary>
    [Flags]
    public enum IncompatibilityFlags:byte
    {
        Signature = MavLinkNetGenerated.Constants.MAVLINK_IFLAG_SIGNED,
    }
}
