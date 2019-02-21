using MavLink.Net.Core;
using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Extensions
{
    public class IrisController: ArduPilotController
    {
        public IrisController(System.IO.Stream writeStream, MavLinkManager myLinkMan, byte SystemID, byte ComponentID)
            : base(writeStream, myLinkMan, SystemID, ComponentID) { }
    }
}
