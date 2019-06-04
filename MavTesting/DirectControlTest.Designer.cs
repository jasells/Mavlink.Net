namespace MavTesting
{
    partial class DirectControlTest
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.pgdHeartBeat = new System.Windows.Forms.PropertyGrid();
            this.pgdStatus = new System.Windows.Forms.PropertyGrid();
            this.button1 = new System.Windows.Forms.Button();
            this.pgdAttitude = new System.Windows.Forms.PropertyGrid();
            this.btnPortToggle = new System.Windows.Forms.Button();
            this.txtMsg = new System.Windows.Forms.TextBox();
            this.pgdGps = new System.Windows.Forms.PropertyGrid();
            this.btnReboot = new System.Windows.Forms.Button();
            this.pgdHud = new System.Windows.Forms.PropertyGrid();
            this.btnThrottleCtl = new System.Windows.Forms.Button();
            this.pgdRcChans = new System.Windows.Forms.PropertyGrid();
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.label3 = new System.Windows.Forms.Label();
            this.label4 = new System.Windows.Forms.Label();
            this.label5 = new System.Windows.Forms.Label();
            this.label6 = new System.Windows.Forms.Label();
            this.lblLinkStatus = new System.Windows.Forms.LinkLabel();
            this.btnArm = new System.Windows.Forms.Button();
            this.btnForceRelease = new System.Windows.Forms.Button();
            this.btnSaveLog = new System.Windows.Forms.Button();
            this.btnLaunch = new System.Windows.Forms.Button();
            this.tb_server_address = new System.Windows.Forms.TextBox();
            this.btn_connect = new System.Windows.Forms.Button();
            this.label7 = new System.Windows.Forms.Label();
            this.label8 = new System.Windows.Forms.Label();
            this.tb_port = new System.Windows.Forms.TextBox();
            this.throttleControl1 = new MavTesting.ThrottleControl();
            this.button2 = new System.Windows.Forms.Button();
            this.btnLand = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // pgdHeartBeat
            // 
            this.pgdHeartBeat.Location = new System.Drawing.Point(3, 45);
            this.pgdHeartBeat.Name = "pgdHeartBeat";
            this.pgdHeartBeat.Size = new System.Drawing.Size(212, 308);
            this.pgdHeartBeat.TabIndex = 4;
            // 
            // pgdStatus
            // 
            this.pgdStatus.Location = new System.Drawing.Point(254, 61);
            this.pgdStatus.Name = "pgdStatus";
            this.pgdStatus.Size = new System.Drawing.Size(212, 264);
            this.pgdStatus.TabIndex = 5;
            // 
            // button1
            // 
            this.button1.Location = new System.Drawing.Point(356, 336);
            this.button1.Name = "button1";
            this.button1.Size = new System.Drawing.Size(118, 23);
            this.button1.TabIndex = 10;
            this.button1.Text = "Request TM stream";
            this.button1.UseVisualStyleBackColor = true;
            this.button1.Click += new System.EventHandler(this.button1_Click);
            // 
            // pgdAttitude
            // 
            this.pgdAttitude.Location = new System.Drawing.Point(508, 55);
            this.pgdAttitude.Name = "pgdAttitude";
            this.pgdAttitude.Size = new System.Drawing.Size(212, 239);
            this.pgdAttitude.TabIndex = 6;
            // 
            // btnPortToggle
            // 
            this.btnPortToggle.Location = new System.Drawing.Point(249, 336);
            this.btnPortToggle.Name = "btnPortToggle";
            this.btnPortToggle.Size = new System.Drawing.Size(101, 23);
            this.btnPortToggle.TabIndex = 9;
            this.btnPortToggle.Text = "Close Port";
            this.btnPortToggle.UseVisualStyleBackColor = true;
            this.btnPortToggle.Click += new System.EventHandler(this.btnPortToggle_Click);
            // 
            // txtMsg
            // 
            this.txtMsg.Location = new System.Drawing.Point(221, 423);
            this.txtMsg.Multiline = true;
            this.txtMsg.Name = "txtMsg";
            this.txtMsg.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtMsg.Size = new System.Drawing.Size(284, 237);
            this.txtMsg.TabIndex = 28;
            // 
            // pgdGps
            // 
            this.pgdGps.Location = new System.Drawing.Point(511, 322);
            this.pgdGps.Name = "pgdGps";
            this.pgdGps.Size = new System.Drawing.Size(212, 364);
            this.pgdGps.TabIndex = 16;
            // 
            // btnReboot
            // 
            this.btnReboot.Location = new System.Drawing.Point(249, 365);
            this.btnReboot.Name = "btnReboot";
            this.btnReboot.Size = new System.Drawing.Size(101, 23);
            this.btnReboot.TabIndex = 11;
            this.btnReboot.Text = "Reboot Iris";
            this.btnReboot.UseVisualStyleBackColor = true;
            this.btnReboot.Click += new System.EventHandler(this.btnReboot_Click);
            // 
            // pgdHud
            // 
            this.pgdHud.Location = new System.Drawing.Point(3, 391);
            this.pgdHud.Name = "pgdHud";
            this.pgdHud.Size = new System.Drawing.Size(212, 295);
            this.pgdHud.TabIndex = 8;
            // 
            // btnThrottleCtl
            // 
            this.btnThrottleCtl.Location = new System.Drawing.Point(356, 365);
            this.btnThrottleCtl.Name = "btnThrottleCtl";
            this.btnThrottleCtl.Size = new System.Drawing.Size(101, 23);
            this.btnThrottleCtl.TabIndex = 12;
            this.btnThrottleCtl.Text = "Take Ctl";
            this.btnThrottleCtl.UseVisualStyleBackColor = true;
            this.btnThrottleCtl.Click += new System.EventHandler(this.button2_Click);
            // 
            // pgdRcChans
            // 
            this.pgdRcChans.Location = new System.Drawing.Point(734, 55);
            this.pgdRcChans.Name = "pgdRcChans";
            this.pgdRcChans.PropertySort = System.Windows.Forms.PropertySort.Alphabetical;
            this.pgdRcChans.Size = new System.Drawing.Size(212, 362);
            this.pgdRcChans.TabIndex = 7;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(508, 302);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(29, 13);
            this.label1.TabIndex = 29;
            this.label1.Text = "GPS";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(508, 39);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(43, 13);
            this.label2.TabIndex = 25;
            this.label2.Text = "Attitude";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Location = new System.Drawing.Point(0, 29);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(54, 13);
            this.label3.TabIndex = 23;
            this.label3.Text = "Heartbeat";
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Location = new System.Drawing.Point(0, 375);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(27, 13);
            this.label4.TabIndex = 27;
            this.label4.Text = "Hud";
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.Location = new System.Drawing.Point(251, 39);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(37, 13);
            this.label5.TabIndex = 24;
            this.label5.Text = "Status";
            // 
            // label6
            // 
            this.label6.AutoSize = true;
            this.label6.Location = new System.Drawing.Point(731, 39);
            this.label6.Name = "label6";
            this.label6.Size = new System.Drawing.Size(44, 13);
            this.label6.TabIndex = 26;
            this.label6.Text = "Rc Vals";
            // 
            // lblLinkStatus
            // 
            this.lblLinkStatus.AutoSize = true;
            this.lblLinkStatus.Location = new System.Drawing.Point(86, 29);
            this.lblLinkStatus.Name = "lblLinkStatus";
            this.lblLinkStatus.Size = new System.Drawing.Size(67, 13);
            this.lblLinkStatus.TabIndex = 3;
            this.lblLinkStatus.TabStop = true;
            this.lblLinkStatus.Text = "lblLinkStatus";
            // 
            // btnArm
            // 
            this.btnArm.Location = new System.Drawing.Point(356, 394);
            this.btnArm.Name = "btnArm";
            this.btnArm.Size = new System.Drawing.Size(101, 23);
            this.btnArm.TabIndex = 14;
            this.btnArm.Text = "Arm Motors";
            this.btnArm.UseVisualStyleBackColor = true;
            this.btnArm.Click += new System.EventHandler(this.btnArm_Click);
            // 
            // btnForceRelease
            // 
            this.btnForceRelease.Location = new System.Drawing.Point(249, 394);
            this.btnForceRelease.Name = "btnForceRelease";
            this.btnForceRelease.Size = new System.Drawing.Size(101, 23);
            this.btnForceRelease.TabIndex = 13;
            this.btnForceRelease.Text = "Force Release";
            this.btnForceRelease.UseVisualStyleBackColor = true;
            this.btnForceRelease.Click += new System.EventHandler(this.btnForceRelease_Click);
            // 
            // btnSaveLog
            // 
            this.btnSaveLog.Location = new System.Drawing.Point(221, 666);
            this.btnSaveLog.Name = "btnSaveLog";
            this.btnSaveLog.Size = new System.Drawing.Size(75, 20);
            this.btnSaveLog.TabIndex = 15;
            this.btnSaveLog.Text = "Save Log";
            this.btnSaveLog.UseVisualStyleBackColor = true;
            // 
            // btnLaunch
            // 
            this.btnLaunch.Location = new System.Drawing.Point(734, 614);
            this.btnLaunch.Name = "btnLaunch";
            this.btnLaunch.Size = new System.Drawing.Size(75, 23);
            this.btnLaunch.TabIndex = 19;
            this.btnLaunch.Text = "Launch";
            this.btnLaunch.UseVisualStyleBackColor = true;
            this.btnLaunch.Click += new System.EventHandler(this.btnLaunch_Click);
            // 
            // tb_server_address
            // 
            this.tb_server_address.Location = new System.Drawing.Point(284, 6);
            this.tb_server_address.MaxLength = 15;
            this.tb_server_address.Name = "tb_server_address";
            this.tb_server_address.Size = new System.Drawing.Size(88, 20);
            this.tb_server_address.TabIndex = 0;
            // 
            // btn_connect
            // 
            this.btn_connect.Location = new System.Drawing.Point(456, 6);
            this.btn_connect.Name = "btn_connect";
            this.btn_connect.Size = new System.Drawing.Size(57, 21);
            this.btn_connect.TabIndex = 2;
            this.btn_connect.Text = "connect";
            this.btn_connect.UseVisualStyleBackColor = true;
            this.btn_connect.Click += new System.EventHandler(this.btn_connect_Click);
            // 
            // label7
            // 
            this.label7.AutoSize = true;
            this.label7.Location = new System.Drawing.Point(205, 9);
            this.label7.Name = "label7";
            this.label7.Size = new System.Drawing.Size(79, 13);
            this.label7.TabIndex = 21;
            this.label7.Text = "server address:";
            // 
            // label8
            // 
            this.label8.AutoSize = true;
            this.label8.Location = new System.Drawing.Point(379, 10);
            this.label8.Name = "label8";
            this.label8.Size = new System.Drawing.Size(28, 13);
            this.label8.TabIndex = 22;
            this.label8.Text = "port:";
            // 
            // tb_port
            // 
            this.tb_port.Location = new System.Drawing.Point(406, 6);
            this.tb_port.MaxLength = 5;
            this.tb_port.Name = "tb_port";
            this.tb_port.Size = new System.Drawing.Size(43, 20);
            this.tb_port.TabIndex = 1;
            // 
            // throttleControl1
            // 
            this.throttleControl1.Location = new System.Drawing.Point(729, 423);
            this.throttleControl1.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            this.throttleControl1.Name = "throttleControl1";
            this.throttleControl1.Size = new System.Drawing.Size(211, 258);
            this.throttleControl1.TabIndex = 17;
            // 
            // button2
            // 
            this.button2.Location = new System.Drawing.Point(734, 643);
            this.button2.Name = "button2";
            this.button2.Size = new System.Drawing.Size(75, 23);
            this.button2.TabIndex = 30;
            this.button2.Text = "Set Mission";
            this.button2.UseVisualStyleBackColor = true;
            this.button2.Click += new System.EventHandler(this.button2_Click_1);
            // 
            // btnLand
            // 
            this.btnLand.Location = new System.Drawing.Point(734, 672);
            this.btnLand.Name = "btnLand";
            this.btnLand.Size = new System.Drawing.Size(75, 23);
            this.btnLand.TabIndex = 31;
            this.btnLand.Text = "Land";
            this.btnLand.UseVisualStyleBackColor = true;
            this.btnLand.Click += new System.EventHandler(this.btnLand_Click);
            // 
            // DirectControlTest
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(978, 706);
            this.Controls.Add(this.btnLand);
            this.Controls.Add(this.button2);
            this.Controls.Add(this.tb_port);
            this.Controls.Add(this.label8);
            this.Controls.Add(this.label7);
            this.Controls.Add(this.btn_connect);
            this.Controls.Add(this.tb_server_address);
            this.Controls.Add(this.btnLaunch);
            this.Controls.Add(this.throttleControl1);
            this.Controls.Add(this.btnSaveLog);
            this.Controls.Add(this.btnForceRelease);
            this.Controls.Add(this.btnArm);
            this.Controls.Add(this.lblLinkStatus);
            this.Controls.Add(this.label6);
            this.Controls.Add(this.label5);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.label1);
            this.Controls.Add(this.pgdRcChans);
            this.Controls.Add(this.btnThrottleCtl);
            this.Controls.Add(this.pgdHud);
            this.Controls.Add(this.btnReboot);
            this.Controls.Add(this.pgdGps);
            this.Controls.Add(this.txtMsg);
            this.Controls.Add(this.btnPortToggle);
            this.Controls.Add(this.pgdAttitude);
            this.Controls.Add(this.button1);
            this.Controls.Add(this.pgdStatus);
            this.Controls.Add(this.pgdHeartBeat);
            this.Name = "DirectControlTest";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Iris Status";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.PropertyGrid pgdHeartBeat;
        private System.Windows.Forms.PropertyGrid pgdStatus;
        private System.Windows.Forms.Button button1;
        private System.Windows.Forms.PropertyGrid pgdAttitude;
        private System.Windows.Forms.Button btnPortToggle;
        private System.Windows.Forms.TextBox txtMsg;
        private System.Windows.Forms.PropertyGrid pgdGps;
        private System.Windows.Forms.Button btnReboot;
        private System.Windows.Forms.PropertyGrid pgdHud;
        private System.Windows.Forms.Button btnThrottleCtl;
        private System.Windows.Forms.PropertyGrid pgdRcChans;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.Label label5;
        private System.Windows.Forms.Label label6;
        private System.Windows.Forms.LinkLabel lblLinkStatus;
        private System.Windows.Forms.Button btnArm;
        private System.Windows.Forms.Button btnForceRelease;
        private System.Windows.Forms.Button btnSaveLog;
        private ThrottleControl throttleControl1;
        private System.Windows.Forms.Button btnLaunch;
        private System.Windows.Forms.TextBox tb_server_address;
        private System.Windows.Forms.Button btn_connect;
        private System.Windows.Forms.Label label7;
        private System.Windows.Forms.Label label8;
        private System.Windows.Forms.TextBox tb_port;
        private System.Windows.Forms.Button button2;
        private System.Windows.Forms.Button btnLand;
    }
}