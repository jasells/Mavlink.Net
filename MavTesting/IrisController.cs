using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

using MAVLink;

namespace MavTesting
{
    /// <summary>
    /// specifc impl for Iris quad copter controll
    /// </summary>
    public class IrisController: MavController
    {
        /// <summary>
        /// Flightmodes for RC override of Chan5
        /// </summary>
        public enum FlightMode : ushort
        {
            Stabilize = 1147,
            /// <summary>
            /// Maintains altitude
            /// </summary>
            Loiter = 1325,
            /// <summary>
            /// follows mission waypoints
            /// </summary>
            Auto = 1428,
            /// <summary>
            ///return to launch
            /// </summary>
            RTL = 1862
        }

        public bool Armed { get; private set; }

        public delegate void ArmedStatusChangedHandler(bool armed);
        public event ArmedStatusChangedHandler ArmedStatusChanged;

        public IrisController(MavLinkManager myLinkMan, byte SystemID, byte ComponentID)
            : base(myLinkMan, SystemID, ComponentID)
        {        }

        /// <summary>
        /// 0-100%  Maos to Chan3 in MavController
        /// </summary>
        public ushort Throttle
        {
            get
            {
                ushort val = 0;

                if (Chan3 >= min)
                    val = (ushort)((Chan3 - min) / 10f);

                return val;
            }
            set {Chan3 = (ushort)((1f + value / 100f) * min); } 
        }

        /// <summary>
        /// Move left/right while maintaining current heading
        /// 0-1000 0 = left, 1000 = right, 500 = centered
        /// </summary>
        public ushort Strafe
        {
            get
            {
                ushort val = 0;

                if (Chan4 >= min)
                    val = (ushort)((Chan4 - min));

                return val;
            }
            set
            {
                if (value < 1001)
                    Chan4 = (ushort)(value + min);
                else
                    Chan4 = max;
            }
        }

        public FlightMode Mode
        {
            get { return (FlightMode)Chan5; }
            set { Chan5 = (ushort)value; }
        }

        /// <summary>
        /// Arms the motors for flight.
        /// </summary>
        public void ArmIris()
        {
            if (!Armed || Throttle == 0)
            {
                //handle some events so we know when to reset the control values?            
                myLinkMan.StatusTextRx += myLinkMan_StatusTextRx;

                if (!HasCtl)
                    TakeControl();

                //set the controls to "activate" the iris
                Strafe = max;
                Throttle = 0;
            }
        }

        /// <summary>
        /// gives control back to RC unit/disarms.
        /// </summary>
        public void ReleaseAndDisarm()
        {
            base.ReleaseControl();

            //**TODO: need better state management here.... once armed, can't disarm...
            Armed = false;
        }

        void myLinkMan_StatusTextRx(MavLinkManager.MavlinkMsgEventArgs<mavlink_statustext_t> msg)
        {
            //when we see the barometer or xxx initialize msg we know the Iris motors are armed...
            //wish there was a better way.
            StatusTextEventArgs args = (StatusTextEventArgs)msg;

            System.Diagnostics.Debug.WriteLine("statustext: "+args.StatusTxt);

            if (args.StatusTxt.Contains("barometer"))
                Armed = true;
            else if (args.StatusTxt.ToLower().Contains("safety"))
                Armed = false;
            else if (args.StatusTxt.Contains("PreArm: Bad GPS Pos"))
            {
                Armed = false;
                Mode = FlightMode.Stabilize;//reset to a "safe" mode.
            }

            Strafe = 500;//reset the control 

            if(ArmedStatusChanged != null)
                ArmedStatusChanged(Armed);

            myLinkMan.StatusTextRx -= myLinkMan_StatusTextRx;//remove the handler
        }
    }
}