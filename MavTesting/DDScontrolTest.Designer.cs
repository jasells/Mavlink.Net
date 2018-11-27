namespace MavTesting
{
    partial class DDScontrolTest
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

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.throttleControl1 = new MavTesting.ThrottleControl();
            this.SuspendLayout();
            // 
            // throttleControl1
            // 
            this.throttleControl1.Location = new System.Drawing.Point(428, 120);
            this.throttleControl1.Name = "throttleControl1";
            this.throttleControl1.Size = new System.Drawing.Size(211, 258);
            this.throttleControl1.TabIndex = 1;
            // 
            // DDScontrolTest
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(666, 437);
            this.Controls.Add(this.throttleControl1);
            this.Name = "DDScontrolTest";
            this.Text = "DDScontrolTest";
            this.Controls.SetChildIndex(this.throttleControl1, 0);
            this.ResumeLayout(false);

        }

        #endregion

        private ThrottleControl throttleControl1;
    }
}