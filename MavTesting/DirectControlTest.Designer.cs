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
            this.pgdHeartBeat.Location = new System.Drawing.Point(6, 87);
            this.pgdHeartBeat.Margin = new System.Windows.Forms.Padding(6);
            this.pgdHeartBeat.Name = "pgdHeartBeat";
            this.pgdHeartBeat.Size = new System.Drawing.Size(424, 592);
            this.pgdHeartBeat.TabIndex = 4;
            // 
            // pgdStatus
            // 
            this.pgdStatus.Location = new System.Drawing.Point(508, 117);
            this.pgdStatus.Margin = new System.Windows.Forms.Padding(6);
            this.pgdStatus.Name = "pgdStatus";
            this.pgdStatus.Size = new System.Drawing.Size(424, 508);
            this.pgdStatus.TabIndex = 5;
            // 
            // button1
            // 
            this.button1.Location = new System.Drawing.Point(712, 646);
            this.button1.Margin = new System.Windows.Forms.Padding(6);
            this.button1.Name = "button1";
            this.button1.Size = new System.Drawing.Size(236, 44);
            this.button1.TabIndex = 10;
            this.button1.Text = "Request TM stream";
            this.button1.UseVisualStyleBackColor = true;
            this.button1.Click += new System.EventHandler(this.button1_Click);
            // 
            // pgdAttitude
            // 
            this.pgdAttitude.Location = new System.Drawing.Point(1016, 106);
            this.pgdAttitude.Margin = new System.Windows.Forms.Padding(6);
            this.pgdAttitude.Name = "pgdAttitude";
            this.pgdAttitude.Size = new System.Drawing.Size(424, 460);
            this.pgdAttitude.TabIndex = 6;
            // 
            // btnPortToggle
            // 
            this.btnPortToggle.Location = new System.Drawing.Point(498, 646);
            this.btnPortToggle.Margin = new System.Windows.Forms.Padding(6);
            this.btnPortToggle.Name = "btnPortToggle";
            this.btnPortToggle.Size = new System.Drawing.Size(202, 44);
            this.btnPortToggle.TabIndex = 9;
            this.btnPortToggle.Text = "Close Port";
            this.btnPortToggle.UseVisualStyleBackColor = true;
            this.btnPortToggle.Click += new System.EventHandler(this.btnPortToggle_Click);
            // 
            // txtMsg
            // 
            this.txtMsg.Location = new System.Drawing.Point(442, 813);
            this.txtMsg.Margin = new System.Windows.Forms.Padding(6);
            this.txtMsg.Multiline = true;
            this.txtMsg.Name = "txtMsg";
            this.txtMsg.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtMsg.Size = new System.Drawing.Size(564, 452);
            this.txtMsg.TabIndex = 28;
            // 
            // pgdGps
            // 
            this.pgdGps.Location = new System.Drawing.Point(1022, 619);
            this.pgdGps.Margin = new System.Windows.Forms.Padding(6);
            this.pgdGps.Name = "pgdGps";
            this.pgdGps.Size = new System.Drawing.Size(424, 700);
            this.pgdGps.TabIndex = 16;
            // 
            // btnReboot
            // 
            this.btnReboot.Location = new System.Drawing.Point(498, 702);
            this.btnReboot.Margin = new System.Windows.Forms.Padding(6);
            this.btnReboot.Name = "btnReboot";
            this.btnReboot.Size = new System.Drawing.Size(202, 44);
            this.btnReboot.TabIndex = 11;
            this.btnReboot.Text = "Reboot Iris";
            this.btnReboot.UseVisualStyleBackColor = true;
            this.btnReboot.Click += new System.EventHandler(this.btnReboot_Click);
            // 
            // pgdHud
            // 
            this.pgdHud.Location = new System.Drawing.Point(6, 752);
            this.pgdHud.Margin = new System.Windows.Forms.Padding(6);
            this.pgdHud.Name = "pgdHud";
            this.pgdHud.Size = new System.Drawing.Size(424, 567);
            this.pgdHud.TabIndex = 8;
            // 
            // btnThrottleCtl
            // 
            this.btnThrottleCtl.Location = new System.Drawing.Point(712, 702);
            this.btnThrottleCtl.Margin = new System.Windows.Forms.Padding(6);
            this.btnThrottleCtl.Name = "btnThrottleCtl";
            this.btnThrottleCtl.Size = new System.Drawing.Size(202, 44);
            this.btnThrottleCtl.TabIndex = 12;
            this.btnThrottleCtl.Text = "Take Ctl";
            this.btnThrottleCtl.UseVisualStyleBackColor = true;
            this.btnThrottleCtl.Click += new System.EventHandler(this.button2_Click);
            // 
            // pgdRcChans
            // 
            this.pgdRcChans.Location = new System.Drawing.Point(1468, 106);
            this.pgdRcChans.Margin = new System.Windows.Forms.Padding(6);
            this.pgdRcChans.Name = "pgdRcChans";
            this.pgdRcChans.PropertySort = System.Windows.Forms.PropertySort.Alphabetical;
            this.pgdRcChans.Size = new System.Drawing.Size(424, 696);
            this.pgdRcChans.TabIndex = 7;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(1016, 581);
            this.label1.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(56, 25);
            this.label1.TabIndex = 29;
            this.label1.Text = "GPS";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(1016, 75);
            this.label2.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(85, 25);
            this.label2.TabIndex = 25;
            this.label2.Text = "Attitude";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Location = new System.Drawing.Point(0, 56);
            this.label3.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(106, 25);
            this.label3.TabIndex = 23;
            this.label3.Text = "Heartbeat";
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Location = new System.Drawing.Point(0, 721);
            this.label4.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(51, 25);
            this.label4.TabIndex = 27;
            this.label4.Text = "Hud";
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.Location = new System.Drawing.Point(502, 75);
            this.label5.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(73, 25);
            this.label5.TabIndex = 24;
            this.label5.Text = "Status";
            // 
            // label6
            // 
            this.label6.AutoSize = true;
            this.label6.Location = new System.Drawing.Point(1462, 75);
            this.label6.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label6.Name = "label6";
            this.label6.Size = new System.Drawing.Size(86, 25);
            this.label6.TabIndex = 26;
            this.label6.Text = "Rc Vals";
            // 
            // lblLinkStatus
            // 
            this.lblLinkStatus.AutoSize = true;
            this.lblLinkStatus.Location = new System.Drawing.Point(172, 56);
            this.lblLinkStatus.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.lblLinkStatus.Name = "lblLinkStatus";
            this.lblLinkStatus.Size = new System.Drawing.Size(135, 25);
            this.lblLinkStatus.TabIndex = 3;
            this.lblLinkStatus.TabStop = true;
            this.lblLinkStatus.Text = "lblLinkStatus";
            // 
            // btnArm
            // 
            this.btnArm.Location = new System.Drawing.Point(712, 758);
            this.btnArm.Margin = new System.Windows.Forms.Padding(6);
            this.btnArm.Name = "btnArm";
            this.btnArm.Size = new System.Drawing.Size(202, 44);
            this.btnArm.TabIndex = 14;
            this.btnArm.Text = "Arm Motors";
            this.btnArm.UseVisualStyleBackColor = true;
            this.btnArm.Click += new System.EventHandler(this.btnArm_Click);
            // 
            // btnForceRelease
            // 
            this.btnForceRelease.Location = new System.Drawing.Point(498, 758);
            this.btnForceRelease.Margin = new System.Windows.Forms.Padding(6);
            this.btnForceRelease.Name = "btnForceRelease";
            this.btnForceRelease.Size = new System.Drawing.Size(202, 44);
            this.btnForceRelease.TabIndex = 13;
            this.btnForceRelease.Text = "Force Release";
            this.btnForceRelease.UseVisualStyleBackColor = true;
            this.btnForceRelease.Click += new System.EventHandler(this.btnForceRelease_Click);
            // 
            // btnSaveLog
            // 
            this.btnSaveLog.Location = new System.Drawing.Point(442, 1281);
            this.btnSaveLog.Margin = new System.Windows.Forms.Padding(6);
            this.btnSaveLog.Name = "btnSaveLog";
            this.btnSaveLog.Size = new System.Drawing.Size(150, 38);
            this.btnSaveLog.TabIndex = 15;
            this.btnSaveLog.Text = "Save Log";
            this.btnSaveLog.UseVisualStyleBackColor = true;
            // 
            // btnLaunch
            // 
            this.btnLaunch.Location = new System.Drawing.Point(1468, 1181);
            this.btnLaunch.Margin = new System.Windows.Forms.Padding(6);
            this.btnLaunch.Name = "btnLaunch";
            this.btnLaunch.Size = new System.Drawing.Size(150, 44);
            this.btnLaunch.TabIndex = 19;
            this.btnLaunch.Text = "Launch";
            this.btnLaunch.UseVisualStyleBackColor = true;
            this.btnLaunch.Click += new System.EventHandler(this.btnLaunch_Click);
            // 
            // tb_server_address
            // 
            this.tb_server_address.Location = new System.Drawing.Point(568, 12);
            this.tb_server_address.Margin = new System.Windows.Forms.Padding(6);
            this.tb_server_address.MaxLength = 15;
            this.tb_server_address.Name = "tb_server_address";
            this.tb_server_address.Size = new System.Drawing.Size(172, 31);
            this.tb_server_address.TabIndex = 0;
            // 
            // btn_connect
            // 
            this.btn_connect.Location = new System.Drawing.Point(912, 12);
            this.btn_connect.Margin = new System.Windows.Forms.Padding(6);
            this.btn_connect.Name = "btn_connect";
            this.btn_connect.Size = new System.Drawing.Size(114, 40);
            this.btn_connect.TabIndex = 2;
            this.btn_connect.Text = "connect";
            this.btn_connect.UseVisualStyleBackColor = true;
            this.btn_connect.Click += new System.EventHandler(this.btn_connect_Click);
            // 
            // label7
            // 
            this.label7.AutoSize = true;
            this.label7.Location = new System.Drawing.Point(410, 17);
            this.label7.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label7.Name = "label7";
            this.label7.Size = new System.Drawing.Size(161, 25);
            this.label7.TabIndex = 21;
            this.label7.Text = "server address:";
            // 
            // label8
            // 
            this.label8.AutoSize = true;
            this.label8.Location = new System.Drawing.Point(758, 19);
            this.label8.Margin = new System.Windows.Forms.Padding(6, 0, 6, 0);
            this.label8.Name = "label8";
            this.label8.Size = new System.Drawing.Size(55, 25);
            this.label8.TabIndex = 22;
            this.label8.Text = "port:";
            // 
            // tb_port
            // 
            this.tb_port.Location = new System.Drawing.Point(812, 12);
            this.tb_port.Margin = new System.Windows.Forms.Padding(6);
            this.tb_port.MaxLength = 5;
            this.tb_port.Name = "tb_port";
            this.tb_port.Size = new System.Drawing.Size(82, 31);
            this.tb_port.TabIndex = 1;
            // 
            // throttleControl1
            // 
            this.throttleControl1.Location = new System.Drawing.Point(1458, 813);
            this.throttleControl1.Margin = new System.Windows.Forms.Padding(12);
            this.throttleControl1.Name = "throttleControl1";
            this.throttleControl1.Size = new System.Drawing.Size(422, 496);
            this.throttleControl1.TabIndex = 17;
            // 
            // button2
            // 
            this.button2.Location = new System.Drawing.Point(1468, 1237);
            this.button2.Margin = new System.Windows.Forms.Padding(6);
            this.button2.Name = "button2";
            this.button2.Size = new System.Drawing.Size(150, 44);
            this.button2.TabIndex = 30;
            this.button2.Text = "Set Mission";
            this.button2.UseVisualStyleBackColor = true;
            this.button2.Click += new System.EventHandler(this.button2_Click_1);
            // 
            // btnLand
            // 
            this.btnLand.Location = new System.Drawing.Point(1468, 1293);
            this.btnLand.Margin = new System.Windows.Forms.Padding(6);
            this.btnLand.Name = "btnLand";
            this.btnLand.Size = new System.Drawing.Size(150, 44);
            this.btnLand.TabIndex = 31;
            this.btnLand.Text = "Land";
            this.btnLand.UseVisualStyleBackColor = true;
            this.btnLand.Click += new System.EventHandler(this.btnLand_Click);
            // 
            // DirectControlTest
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(12F, 25F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1906, 1350);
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
            this.Margin = new System.Windows.Forms.Padding(6);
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