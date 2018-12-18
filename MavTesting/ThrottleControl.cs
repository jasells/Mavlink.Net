using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

using MavLinkNetGenerated.Extensions;

namespace MavTesting
{
    public partial class ThrottleControl : UserControl, IDisposable
    {
        public IrisController.RcModes Mode { get; protected set;}
        private IrisController.RcModes lastMode;

        public event EventHandler ThrottleChanged
        {
            add { tbThrottle.ValueChanged += value; }
            remove { tbThrottle.ValueChanged -= value; }
        }

        public ushort ThrottleValue { get { return (ushort)tbThrottle.Value; } }

        public delegate void FlightModeChangedHandler(ThrottleControl sender, IrisController.RcModes mode);
        public event FlightModeChangedHandler ModeChanged;
        
        virtual protected void OnModeChange()
        {
            if (ModeChanged != null)
                ModeChanged(this, Mode);
        }

        private Timer tTimer;

        #region life cycle

        public ThrottleControl()
        {
            InitializeComponent();

            tbThrottle.Maximum = 100;
            tbThrottle.Minimum = 0;

            tbThrottle.ValueChanged += tbThrottle_ValueChanged;
            tbThrottle.MouseDown += tbThrottle_MouseEnter;
            tbThrottle.MouseUp += tbThrottle_MouseLeave;

            rdoAuto.CheckedChanged += Mode_CheckedChanged;
            rdoLtr.CheckedChanged += Mode_CheckedChanged;
            rdoRTL.CheckedChanged += Mode_CheckedChanged;
            rdoStabilze.CheckedChanged += Mode_CheckedChanged;
            rdoAlt.CheckedChanged += Mode_CheckedChanged;

            //used to reset the mode to loiter after btnThrottleup/down clicked
            tTimer = new Timer();
            tTimer.Interval = 100;
            tTimer.Tick += new EventHandler(tbThrottle_MouseLeave);
        }

        //private myLinkMan;
        //public ThrottleControl(MAVLink.MavLinkManager linkMan)
        //{

        //}

        new void Dispose()
        {
            tTimer.Dispose();

            base.Dispose();
        }

        #endregion

        private void tbThrottle_ValueChanged(object sender, EventArgs e)
        {//update screen
            lblThrottle.Text = tbThrottle.Value.ToString();
        }

        private void ThrottleControl_Load(object sender, EventArgs e)
        {//no impl        
        }

        private void btnThrottleUp_Click(object sender, EventArgs e)
        {
            tTimer.Start();
            tbThrottle_MouseEnter(sender, e);

            if (tbThrottle.Value < tbThrottle.Maximum - 4)
                tbThrottle.Value += 5;
            else if (tbThrottle.Value < tbThrottle.Maximum)
                tbThrottle.Value += 1;
        }

        private void btnThrottleDown_Click(object sender, EventArgs e)
        {
            if (tbThrottle.Value > tbThrottle.Minimum + 4)
            {
                tTimer.Start();
                tbThrottle_MouseEnter(sender, e);

                tbThrottle.Value -= 5;
            }
        }

        void tbThrottle_MouseLeave(object sender, EventArgs e)
        {
            //rdoLtr.Checked = true;
            switch (lastMode)
            {
                case IrisController.RcModes.Stabilize:
                    rdoStabilze.Checked = true;
                    break;
                case IrisController.RcModes.Loiter:
                    rdoLtr.Checked = true;
                    break;
                case IrisController.RcModes.RTL:
                    rdoRTL.Checked = true;
                    break;
                case IrisController.RcModes.Auto:
                    rdoAuto.Checked = true;
                    break;
            }
            //txtMsg.AppendText("MouseLeave\r\n");
            tTimer.Stop();//stop the timer
        }

        void tbThrottle_MouseEnter(object sender, EventArgs e)
        {
            //txtMsg.AppendText("MouseEnter\r\n");
            rdoStabilze.Checked = true;
        }

        private void Mode_CheckedChanged(object sender, EventArgs e)
        {
            btnSetMode_Click(null, null);
            //SetMode();

            //OnModeChange();
        }

        private void btnSetMode_Click(object sender, EventArgs e)
        {
            lastMode = Mode;

            SetMode();

            OnModeChange();
        }

        private void SetMode()
        {
            if (rdoStabilze.Checked)
                Mode = IrisController.RcModes.Stabilize;
            else if (rdoRTL.Checked)
                Mode = IrisController.RcModes.RTL;
            else if (rdoAlt.Checked)
                Mode = IrisController.RcModes.AltHold;
            else if (rdoLtr.Checked)
                Mode = IrisController.RcModes.Loiter;
            else if (rdoAuto.Checked)
                Mode = IrisController.RcModes.Auto;
        }

        //private 
    }
}