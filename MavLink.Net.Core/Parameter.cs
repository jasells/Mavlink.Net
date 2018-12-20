using MavLinkNetGenerated;
using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core
{
    /// <summary>
    /// ParamValue (downloink msg)?
    /// </summary>
    public class Parameter : MavLinkManager.MavlinkMsgEventArgs<MavLinkNetGenerated.mavlink_param_value_t>
    {
        /// <summary>
        /// the param_id
        /// </summary>
        public string Name
        {
            get => UTF8Encoding.UTF8.GetString(MavLinkMessage.param_id).TrimEnd('\0');
            set
            {
                MavLinkMessage.param_id.Initialize();//clear old string
                UTF8Encoding.UTF8.GetBytes(value).CopyTo(MavLinkMessage.param_id, 0);
            }
        }

        public float RawVal { get => MavLinkMessage.param_value; }

        public MavLinkNetGenerated.MAV_PARAM_TYPE ParameterType { get => (MavLinkNetGenerated.MAV_PARAM_TYPE)MavLinkMessage.param_type; }

        /// <summary>
        /// Total parameters onboard the source of this paramter
        /// </summary>
        public ushort ParameterCount { get => MavLinkMessage.param_count; }
        
        /// <summary>
        /// The index of this parameter in total list
        /// </summary>
        public ushort Index { get => MavLinkMessage.param_index; }


        public Parameter(MavLinkNetGenerated.mavlink_param_value_t p) :this(p, null) {  }

        internal Parameter(MavLinkNetGenerated.mavlink_param_value_t p, byte[] packet) :base(p, MAVLINK_MSG_ID.PARAM_VALUE, packet) {}

        //public void Update(MAVLink.mavlink_param_value_t p) { MavLinkMessage = p; }
        public dynamic Value
        {
            get
            {
                switch (ParameterType)
                {
                    case MavLinkNetGenerated.MAV_PARAM_TYPE.INT32:
                        return (int)RawVal;// BitConverter.ToInt32(base.Packet, 5);
                        break;
                    case MAV_PARAM_TYPE.INT8:
                        return (byte)RawVal;
                    case MavLinkNetGenerated.MAV_PARAM_TYPE.REAL32:
                    default:
                        return RawVal;// BitConverter.ToSingle(base.Packet, 5);
                        break;
                }
            }

            //set
            //{
            //    switch (ParameterType)
            //    {
            //        case MAVLink.MAV_PARAM_TYPE.INT32:
            //            BitConverter.ToInt32(base.Packet, 0);
            //            break;
            //        case MAVLink.MAV_PARAM_TYPE.REAL32:
            //        default:
            //            BitConverter.ToSingle(base.Packet, 0);
            //            break;
            //    }
            //}
        }

    }
}