using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MavTesting
{
    public partial class DDScontrolTest : DdsSubTestForm
    {
        DDS.Adapters.UplinkControlPublisher myUplink;
        DDS.Adapters.Subscribers.BatteryStatusSub myBatt;
        //EventHandler<DDS.SUAS.BatteryStatusFrameStatus> myBattHandler;

        public DDScontrolTest()
        {
            InitializeComponent();

            throttleControl1.ThrottleChanged += tbThrottle_ValueChanged;
        }

        protected override void OnLoad(EventArgs e)
        {
            myUplink = new DDS.Adapters.UplinkControlPublisher();

            myUplink.StartPublishing();

            base.OnLoad(e);
        }

        void tbThrottle_ValueChanged(object sender, EventArgs e)
        {
            //send control signals

            switch (throttleControl1.Mode)
            {
                case MAVLink.Extensions.IrisController.RcModes.Stabilize:
                    myUplink.Mode = DDS.SUAS.CommonTypes.FlightModeEnum.MAN;
                    break;
                case MAVLink.Extensions.IrisController.RcModes.Loiter:
                    myUplink.Mode = DDS.SUAS.CommonTypes.FlightModeEnum.LOITER;
                    break;
                case MAVLink.Extensions.IrisController.RcModes.RTL:
                    myUplink.Mode = DDS.SUAS.CommonTypes.FlightModeEnum.HOME;
                    break;
                case MAVLink.Extensions.IrisController.RcModes.Auto:
                    myUplink.Mode = DDS.SUAS.CommonTypes.FlightModeEnum.NAV;
                    break;
            }

            myUplink.Throttle = throttleControl1.ThrottleValue;

            //System.Diagnostics.Debug.WriteLine("calling Uplink AtomicUpdate, throttle val= " + myUplink.Throttle);
            myUplink.AtomicUpdate();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);

            myUplink.Dispose();
        }
    }
}