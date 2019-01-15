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
        None = 0x0,
        Signature = MavLink.Net.Generated.Constants.MAVLINK_IFLAG_SIGNED,
    }
}
