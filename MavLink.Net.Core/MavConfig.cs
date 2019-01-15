using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core
{
    public class MavConfig
    {
        public int SystemID { get; set; } = 1;//set defaults

        public int ComponentID { get; set; } = 1;//set defaults

        /// <summary>
        /// A default config of Sys = 1, Component = 1
        /// </summary>
        public static MavConfig Default => new MavConfig();
    }
}
