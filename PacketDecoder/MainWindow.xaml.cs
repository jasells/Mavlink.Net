using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Reactive;
using System.Reactive.Linq;
using Debug = System.Diagnostics.Debug;
using MavLink.Net.Core;

namespace PacketDecoder
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private MavLink.Net.Core.MavLinkManager myGcs;// msgs from GCS
        private MavLink.Net.Core.MavLinkManager myMav; // msgs from PX4/AP
        private MavLink.Net.Core.PacketDecoder decoder;

        //private System.IO.MemoryStream stream;
        private BlockingMemoryStream stream;

        public MainWindow()
        {
            InitializeComponent();

            //stream = new System.IO.MemoryStream();
            stream = new BlockingMemoryStream();
            myGcs = new MavLink.Net.Core.MavLinkManager();
            myGcs.ObservePackets(decoder = new MavLink.Net.Core.PacketDecoder(stream), 255);

            myMav = new MavLink.Net.Core.MavLinkManager();
            // use default systemID = 1 for AP
            myMav.ObservePackets(decoder);

            //decoder = new MavLink.Net.Core.PacketDecoder(stream);

            decoder.PacketStream
                .ObserveOn(this.Dispatcher)
                .Subscribe(p =>
            {
                Debug.WriteLine($"msg type: { p.MessageID }");
                lblMsgName.Content = p.MessageID.ToString();
            });
                       
            decoder.PacketStream
                .ObserveOn(this.Dispatcher)
                .Where(p => p.MessageID == MavLink.Net.Generated.MAVLINK_MSG_ID.MISSION_REQUEST_INT)
                .Subscribe( p =>
                {
                    Debug.WriteLine($"mission req detected: { p.MessageID }");

                });

            // this indicates the packet is MissionItem Sent from Qground control/GCS
            myGcs.MissionItemsRx
                .ObserveOn(this.Dispatcher)
                .Subscribe(item =>
               {
                   Debug.WriteLine($"mission item: { item.MissionID }");
               });

            myGcs.MissionCountRx
                .ObserveOn(Dispatcher)
                .Subscribe(count =>
                {
                    Debug.WriteLine($"mission item count sent: { count.MavLinkMessage.count }");

                });

            myMav.MissionRequestRx
                .ObserveOn(this.Dispatcher)
                .Subscribe(mReq =>
               {
                   Debug.WriteLine($"MissionReq: {mReq.MissionType}, index: {mReq.MissionIndex}");
               });
        }

        private void test()
        {
            string inputString = @"\xfd\x09\x00\x00\x17\xff\xbe\x00\x00\x00\x00\x00\x00\x00\x06\x08\x00\x00\x00\xff\x12";

            var tokens = inputString.Split(new string[] { "\\x" }, StringSplitOptions.RemoveEmptyEntries);
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            var tokens = txtIn.Text.Replace('\"', ' ')
                                   .Replace('\r',' ')
                                   .Replace('\n',' ')
                                   .TrimEnd('\\')
                                   .Trim()
                                   .Split(new string[] { "\\x" }, StringSplitOptions.RemoveEmptyEntries);

            if (stream.Position == stream.Length)
                stream.SetLength(0);

            foreach (var b in tokens)
            {
                stream.WriteByte(byte.Parse(b.Replace('\\', ' ').Trim(), System.Globalization.NumberStyles.AllowHexSpecifier));
            }

            stream.Position -= tokens.Count();
        }

        private void Button_Click_1(object sender, RoutedEventArgs e)
        {
            //new MissionItemViewModel().Display();
        }

    }
}
