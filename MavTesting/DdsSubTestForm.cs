using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MavTesting
{
    public partial class DdsSubTestForm : Form
    {
        public class DisplayAdapter
        {
            public DisplayAdapter(DDS.SUAS.BatteryStatusFrameStatus src)
            {
                BatteryStatus  = src;
                GpsStatus = new DDS.SUAS.GPSFrameStatus();
                HighRateDLStatus = new DDS.SUAS.DownlinkDataHighRateFrameStatus();
            }

            public DisplayAdapter(DDS.SUAS.GPSFrameStatus src)
            {
                HighRateDLStatus = new DDS.SUAS.DownlinkDataHighRateFrameStatus();
                BatteryStatus  = new DDS.SUAS.BatteryStatusFrameStatus();
                GpsStatus = src;
            }

            public DisplayAdapter(DDS.SUAS.DownlinkDataHighRateFrameStatus src)
            {
                HighRateDLStatus = src;
                BatteryStatus  = new DDS.SUAS.BatteryStatusFrameStatus();
                GpsStatus = new DDS.SUAS.GPSFrameStatus();

            }

            public DDS.SUAS.DownlinkDataHighRateFrameStatus HighRateDLStatus { get; set; }
            public DDS.SUAS.BatteryStatusFrameStatus BatteryStatus { get; set; }
            public DDS.SUAS.GPSFrameStatus GpsStatus { get; set; }

            //public uint BatteryCapability { get { return BatteryStatus.batteryCapability; } }
            //public BatteryCommand batteryCommand;
            public double BatteryOutputCurrent { get { return BatteryStatus.batteryOutputCurrent; } }
            //public double BatteryPCBATemp { get { return BatteryStatus.batteryPCBATemp; } }
            //public uint BatteryRemaining { get { return BatteryStatus.batteryRemaining; } }
            public short BatteryRemainingPercent { get { return BatteryStatus.batteryRemainingPercent; } }
            //public double BatteryTemp { get { } }
            public float BatteryVoltage { get { return BatteryStatus.batteryVoltage / 1000f; } }
            //public MsgMetaData msgMetaData;

            public double Throttle { get { return HighRateDLStatus.throttle; } }

            public double Lat { get { return GpsStatus.latitude; } }

            public double Lon { get { return GpsStatus.longitude; } }

            public float Alt { get { return (float)GpsStatus.altitude; } }

            public DDS.SUAS.NAVSolutionEnum Fix { get { return GpsStatus.GPSStatus.NAVSolution; } }

            public bool FixIsValid { get { return GpsStatus.GPSStatus.fixValid; } }

            public DDS.SUAS.CommonTypes.FlightModeEnum FilghtMode { get { return HighRateDLStatus.AVXStatus.flightMode; } }
        }

        protected DDS.Adapters.DdsProxy myProx;
        protected EventHandler<DDS.SUAS.BatteryStatusFrameStatus> battHandler;
        protected EventHandler<DDS.SUAS.GPSFrameStatus> gpsHandler;
        protected EventHandler<DDS.SUAS.DownlinkDataHighRateFrameStatus> HiResHandler;

        public DdsSubTestForm()
        {
            InitializeComponent();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            myProx = new DDS.Adapters.DdsProxy();
            battHandler = new EventHandler<DDS.SUAS.BatteryStatusFrameStatus>(BattDataRx);
            myProx.BatteryStatusRx += battHandler;

            gpsHandler = new EventHandler<DDS.SUAS.GPSFrameStatus>(myProx_GpsStatusRx);
            myProx.GpsStatusRx += myProx_GpsStatusRx;

            HiResHandler = new EventHandler<DDS.SUAS.DownlinkDataHighRateFrameStatus>(myProx_HighRateDLRx);
            myProx.HighRateDLStatusRx += HiResHandler;

            myProx.StartSubs();
        }

        protected void myProx_HighRateDLRx(object sender, DDS.SUAS.DownlinkDataHighRateFrameStatus e)
        {
            if (this.InvokeRequired)
                BeginInvoke(HiResHandler, new object[] { sender, e });
            else
            {
                System.Diagnostics.Debug.WriteLine("got HiReS update.");

                if (bd == null)
                {
                    bd = new DisplayAdapter(e);
                    pgBatt.SelectedObject = bd;
                }
                else
                    bd.HighRateDLStatus = e;

                pgBatt.Refresh();
            }
        }

        protected void myProx_GpsStatusRx(object sender, DDS.SUAS.GPSFrameStatus e)
        {
            if (this.InvokeRequired)
                BeginInvoke(gpsHandler, new object[] { sender, e });
            else
            {
                System.Diagnostics.Debug.WriteLine("got GPS update.");

                if (bd == null)
                {
                    bd = new DisplayAdapter(e);
                    pgBatt.SelectedObject = bd;
                }
                else
                    bd.GpsStatus = (e);

                pgBatt.Refresh();
            }
        }

        DisplayAdapter bd;
        protected void BattDataRx(object sender, DDS.SUAS.BatteryStatusFrameStatus e)
        {
            if (this.InvokeRequired)
                BeginInvoke(battHandler, new object[] {sender, e});
            else
            {
                System.Diagnostics.Debug.WriteLine("got batt update.");

                if (bd == null)
                {
                    bd = new DisplayAdapter(e);
                    pgBatt.SelectedObject = bd;
                }
                else
                    bd.BatteryStatus = (e);

                pgBatt.Refresh();
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);

            myProx.Dispose();
        }
    }
}
