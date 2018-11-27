namespace MavTesting
{
    partial class DdsMavSrvTest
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
            this.pgBatt = new System.Windows.Forms.PropertyGrid();
            this.btnLaunch = new System.Windows.Forms.Button();
            this.btnDDSCtlEnable = new System.Windows.Forms.Button();
            this.btnResetFlight = new System.Windows.Forms.Button();
            this.btnTest = new System.Windows.Forms.Button();
            this.btnPlus = new System.Windows.Forms.Button();
            this.btnSub = new System.Windows.Forms.Button();
            this.txtAltOFfset = new System.Windows.Forms.TextBox();
            this.SuspendLayout();
            // 
            // pgBatt
            // 
            this.pgBatt.Location = new System.Drawing.Point(13, 13);
            this.pgBatt.Name = "pgBatt";
            this.pgBatt.Size = new System.Drawing.Size(330, 232);
            this.pgBatt.TabIndex = 0;
            // 
            // btnLaunch
            // 
            this.btnLaunch.Location = new System.Drawing.Point(13, 184);
            this.btnLaunch.Name = "btnLaunch";
            this.btnLaunch.Size = new System.Drawing.Size(141, 61);
            this.btnLaunch.TabIndex = 1;
            this.btnLaunch.Text = "ABORT";
            this.btnLaunch.UseVisualStyleBackColor = true;
            this.btnLaunch.Click += new System.EventHandler(this.btnLaunch_Click);
            // 
            // btnDDSCtlEnable
            // 
            this.btnDDSCtlEnable.Location = new System.Drawing.Point(226, 204);
            this.btnDDSCtlEnable.Name = "btnDDSCtlEnable";
            this.btnDDSCtlEnable.Size = new System.Drawing.Size(117, 41);
            this.btnDDSCtlEnable.TabIndex = 2;
            this.btnDDSCtlEnable.Text = "allow DDS control";
            this.btnDDSCtlEnable.UseVisualStyleBackColor = true;
            this.btnDDSCtlEnable.Click += new System.EventHandler(this.btnDDSCtlEnable_Click);
            // 
            // btnResetFlight
            // 
            this.btnResetFlight.Enabled = false;
            this.btnResetFlight.Location = new System.Drawing.Point(160, 204);
            this.btnResetFlight.Name = "btnResetFlight";
            this.btnResetFlight.Size = new System.Drawing.Size(60, 41);
            this.btnResetFlight.TabIndex = 3;
            this.btnResetFlight.Text = "Reset Flight";
            this.btnResetFlight.UseVisualStyleBackColor = true;
            this.btnResetFlight.Click += new System.EventHandler(this.btnResetFlight_Click);
            // 
            // btnTest
            // 
            this.btnTest.Location = new System.Drawing.Point(283, 157);
            this.btnTest.Name = "btnTest";
            this.btnTest.Size = new System.Drawing.Size(60, 41);
            this.btnTest.TabIndex = 4;
            this.btnTest.Text = "Test";
            this.btnTest.UseVisualStyleBackColor = true;
            this.btnTest.Visible = false;
            this.btnTest.Click += new System.EventHandler(this.btnTest_Click);
            // 
            // btnPlus
            // 
            this.btnPlus.Location = new System.Drawing.Point(349, 87);
            this.btnPlus.Name = "btnPlus";
            this.btnPlus.Size = new System.Drawing.Size(29, 23);
            this.btnPlus.TabIndex = 5;
            this.btnPlus.Text = "+";
            this.btnPlus.UseVisualStyleBackColor = true;
            this.btnPlus.Click += new System.EventHandler(this.btnPlus_Click);
            // 
            // btnSub
            // 
            this.btnSub.Location = new System.Drawing.Point(349, 142);
            this.btnSub.Name = "btnSub";
            this.btnSub.Size = new System.Drawing.Size(29, 23);
            this.btnSub.TabIndex = 6;
            this.btnSub.Text = "-";
            this.btnSub.UseVisualStyleBackColor = true;
            this.btnSub.Click += new System.EventHandler(this.btnSub_Click);
            // 
            // txtAltOFfset
            // 
            this.txtAltOFfset.Location = new System.Drawing.Point(349, 116);
            this.txtAltOFfset.Name = "txtAltOFfset";
            this.txtAltOFfset.Size = new System.Drawing.Size(29, 20);
            this.txtAltOFfset.TabIndex = 7;
            // 
            // DdsMavSrvTest
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(380, 251);
            this.ControlBox = false;
            this.Controls.Add(this.txtAltOFfset);
            this.Controls.Add(this.btnSub);
            this.Controls.Add(this.btnPlus);
            this.Controls.Add(this.btnTest);
            this.Controls.Add(this.btnResetFlight);
            this.Controls.Add(this.btnDDSCtlEnable);
            this.Controls.Add(this.btnLaunch);
            this.Controls.Add(this.pgBatt);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.SizableToolWindow;
            this.MinimizeBox = false;
            this.Name = "DdsMavSrvTest";
            this.SizeGripStyle = System.Windows.Forms.SizeGripStyle.Hide;
            this.Text = "DdsPubTestForm";
            this.TopMost = true;
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.PropertyGrid pgBatt;
        private System.Windows.Forms.Button btnLaunch;
        private System.Windows.Forms.Button btnDDSCtlEnable;
        private System.Windows.Forms.Button btnResetFlight;
        private System.Windows.Forms.Button btnTest;
        private System.Windows.Forms.Button btnPlus;
        private System.Windows.Forms.Button btnSub;
        private System.Windows.Forms.TextBox txtAltOFfset;
    }
}