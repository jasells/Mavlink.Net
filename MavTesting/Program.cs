using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MavTesting
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            DirectControlTest app = new DirectControlTest();
            try
            {
                Application.Run(app);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("error in MavTesting.main: " + ex.ToString());
            }
            finally
            {
                //make sure to clean up.
                app.Dispose();
            }
        }
    }
}
