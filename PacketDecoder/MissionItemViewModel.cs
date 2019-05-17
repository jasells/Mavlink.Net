using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MavLink.Net.Core;
using MavLink.Net.Generated;

namespace PacketDecoder
{
    class MissionItemViewModel
    {
        public MAVLINK_MSG_ID MessageID => item.MessageID;

        public MAV_CMD MavCmd => item.Command;


        public MissionItemViewModel(MissionItem i)
        {
            item = i;
        }

        public void Display()
        {
            var view = new MissionItemDisplay();

            view.DataContext = this;

            view.Show();
        }

        private MavLink.Net.Core.MissionItem item;
    }
}
