namespace MavTesting
{
    partial class ThrottleControl
    {
        /// <summary> 
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary> 
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary> 
        /// Required method for Designer support - do not modify 
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.btnThrottleDown = new System.Windows.Forms.Button();
            this.btnThrottleUp = new System.Windows.Forms.Button();
            this.btnSetMode = new System.Windows.Forms.Button();
            this.groupBox1 = new System.Windows.Forms.GroupBox();
            this.rdoStabilze = new System.Windows.Forms.RadioButton();
            this.rdoRTL = new System.Windows.Forms.RadioButton();
            this.rdoLtr = new System.Windows.Forms.RadioButton();
            this.rdoAuto = new System.Windows.Forms.RadioButton();
            this.lblThrottle = new System.Windows.Forms.Label();
            this.tbThrottle = new System.Windows.Forms.TrackBar();
            this.rdoAlt = new System.Windows.Forms.RadioButton();
            this.groupBox1.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.tbThrottle)).BeginInit();
            this.SuspendLayout();
            // 
            // btnThrottleDown
            // 
            this.btnThrottleDown.Location = new System.Drawing.Point(150, 161);
            this.btnThrottleDown.Name = "btnThrottleDown";
            this.btnThrottleDown.Size = new System.Drawing.Size(45, 23);
            this.btnThrottleDown.TabIndex = 37;
            this.btnThrottleDown.Text = "-";
            this.btnThrottleDown.UseVisualStyleBackColor = true;
            this.btnThrottleDown.Click += new System.EventHandler(this.btnThrottleDown_Click);
            // 
            // btnThrottleUp
            // 
            this.btnThrottleUp.Location = new System.Drawing.Point(150, 40);
            this.btnThrottleUp.Name = "btnThrottleUp";
            this.btnThrottleUp.Size = new System.Drawing.Size(45, 23);
            this.btnThrottleUp.TabIndex = 36;
            this.btnThrottleUp.Text = "+";
            this.btnThrottleUp.UseVisualStyleBackColor = true;
            this.btnThrottleUp.Click += new System.EventHandler(this.btnThrottleUp_Click);
            // 
            // btnSetMode
            // 
            this.btnSetMode.Location = new System.Drawing.Point(6, 161);
            this.btnSetMode.Name = "btnSetMode";
            this.btnSetMode.Size = new System.Drawing.Size(75, 23);
            this.btnSetMode.TabIndex = 35;
            this.btnSetMode.Text = "SetMode";
            this.btnSetMode.UseVisualStyleBackColor = true;
            this.btnSetMode.Click += new System.EventHandler(this.btnSetMode_Click);
            // 
            // groupBox1
            // 
            this.groupBox1.Controls.Add(this.rdoAlt);
            this.groupBox1.Controls.Add(this.rdoStabilze);
            this.groupBox1.Controls.Add(this.rdoRTL);
            this.groupBox1.Controls.Add(this.rdoLtr);
            this.groupBox1.Controls.Add(this.rdoAuto);
            this.groupBox1.Location = new System.Drawing.Point(6, 14);
            this.groupBox1.Name = "groupBox1";
            this.groupBox1.Size = new System.Drawing.Size(91, 141);
            this.groupBox1.TabIndex = 34;
            this.groupBox1.TabStop = false;
            this.groupBox1.Text = "FlightMode";
            // 
            // rdoStabilze
            // 
            this.rdoStabilze.AutoSize = true;
            this.rdoStabilze.Location = new System.Drawing.Point(7, 18);
            this.rdoStabilze.Name = "rdoStabilze";
            this.rdoStabilze.Size = new System.Drawing.Size(64, 17);
            this.rdoStabilze.TabIndex = 21;
            this.rdoStabilze.TabStop = true;
            this.rdoStabilze.Text = "Stabilize";
            this.rdoStabilze.UseVisualStyleBackColor = true;
            // 
            // rdoRTL
            // 
            this.rdoRTL.AutoSize = true;
            this.rdoRTL.Location = new System.Drawing.Point(7, 110);
            this.rdoRTL.Name = "rdoRTL";
            this.rdoRTL.Size = new System.Drawing.Size(46, 17);
            this.rdoRTL.TabIndex = 24;
            this.rdoRTL.TabStop = true;
            this.rdoRTL.Text = "RTL";
            this.rdoRTL.UseVisualStyleBackColor = true;
            // 
            // rdoLtr
            // 
            this.rdoLtr.AutoSize = true;
            this.rdoLtr.Location = new System.Drawing.Point(7, 41);
            this.rdoLtr.Name = "rdoLtr";
            this.rdoLtr.Size = new System.Drawing.Size(51, 17);
            this.rdoLtr.TabIndex = 22;
            this.rdoLtr.TabStop = true;
            this.rdoLtr.Text = "Loiter";
            this.rdoLtr.UseVisualStyleBackColor = true;
            // 
            // rdoAuto
            // 
            this.rdoAuto.AutoSize = true;
            this.rdoAuto.Location = new System.Drawing.Point(7, 87);
            this.rdoAuto.Name = "rdoAuto";
            this.rdoAuto.Size = new System.Drawing.Size(47, 17);
            this.rdoAuto.TabIndex = 23;
            this.rdoAuto.TabStop = true;
            this.rdoAuto.Text = "Auto";
            this.rdoAuto.UseVisualStyleBackColor = true;
            // 
            // lblThrottle
            // 
            this.lblThrottle.AutoSize = true;
            this.lblThrottle.Location = new System.Drawing.Point(151, 110);
            this.lblThrottle.Name = "lblThrottle";
            this.lblThrottle.Size = new System.Drawing.Size(13, 13);
            this.lblThrottle.TabIndex = 33;
            this.lblThrottle.Text = "0";
            // 
            // tbThrottle
            // 
            this.tbThrottle.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) 
            | System.Windows.Forms.AnchorStyles.Left)));
            this.tbThrottle.AutoSize = false;
            this.tbThrottle.Location = new System.Drawing.Point(115, 5);
            this.tbThrottle.Name = "tbThrottle";
            this.tbThrottle.Orientation = System.Windows.Forms.Orientation.Vertical;
            this.tbThrottle.Size = new System.Drawing.Size(45, 250);
            this.tbThrottle.TabIndex = 32;
            // 
            // rdoAlt
            // 
            this.rdoAlt.AutoSize = true;
            this.rdoAlt.Location = new System.Drawing.Point(7, 64);
            this.rdoAlt.Name = "rdoAlt";
            this.rdoAlt.Size = new System.Drawing.Size(70, 17);
            this.rdoAlt.TabIndex = 25;
            this.rdoAlt.TabStop = true;
            this.rdoAlt.Text = "Hold ALT";
            this.rdoAlt.UseVisualStyleBackColor = true;
            // 
            // ThrottleControl
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.Controls.Add(this.btnThrottleDown);
            this.Controls.Add(this.btnThrottleUp);
            this.Controls.Add(this.btnSetMode);
            this.Controls.Add(this.groupBox1);
            this.Controls.Add(this.lblThrottle);
            this.Controls.Add(this.tbThrottle);
            this.Name = "ThrottleControl";
            this.Size = new System.Drawing.Size(211, 258);
            this.Load += new System.EventHandler(this.ThrottleControl_Load);
            this.groupBox1.ResumeLayout(false);
            this.groupBox1.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.tbThrottle)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Button btnThrottleDown;
        private System.Windows.Forms.Button btnThrottleUp;
        private System.Windows.Forms.Button btnSetMode;
        private System.Windows.Forms.GroupBox groupBox1;
        private System.Windows.Forms.RadioButton rdoStabilze;
        private System.Windows.Forms.RadioButton rdoRTL;
        private System.Windows.Forms.RadioButton rdoLtr;
        private System.Windows.Forms.RadioButton rdoAuto;
        private System.Windows.Forms.Label lblThrottle;
        private System.Windows.Forms.TrackBar tbThrottle;
        private System.Windows.Forms.RadioButton rdoAlt;
    }
}
