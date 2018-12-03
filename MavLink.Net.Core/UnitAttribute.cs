using System;
using System.Collections.Generic;
using System.Text;

namespace MAVLink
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
