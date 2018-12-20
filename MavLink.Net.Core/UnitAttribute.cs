using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Generated
{
    public class Units : Attribute
    {
        public Units(string unit)
        {
            Unit = unit;
        }

        public string Unit { get; set; }
    }
}
