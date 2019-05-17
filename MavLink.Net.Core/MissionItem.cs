using System;
using System.Collections.Generic;
using System.Linq;
using MavLink.Net.Generated;

namespace MavLink.Net.Core
{
    /// <summary> used with mavlink_mission_item_t </summary>
    public enum AutoContinueModes : byte
    {
        /// <summary>
        /// do nothing after the waypoint 
        /// </summary>
        No = 0,
        /// <summary>
        /// Go to next WP after this one (if loiter time set, then after ploiter time exp)
        /// </summary>
        Yes = 1,
        /// <summary>
        /// Guided mode: used to tell the MAV to go to this WP now??;
        /// the specified WP is not part of a "mission script"
        /// </summary>
        Guided = 2
    };

    public class MissionItemComparer : System.Collections.Generic.IEqualityComparer<MissionItem>
    {
        public bool Equals(MissionItem x, MissionItem y) => x.MissionID == y.MissionID && x.MissionType == y.MissionType;        

        public int GetHashCode(MissionItem obj)
        {
            //probably could just check ID and type like above...
            return (int)$"{obj.MissionType}:{obj.MissionID}".To32BitFnv1aHash();//
            //throw new NotImplementedException();
        }
    }
       
    /// <summary>
    /// provides a fast has for checking equality...
    /// </summary>
    internal static class FnvHash
    {
        public static readonly uint FnvPrime32 = 16777619;
        public static readonly ulong FnvPrime64 = 1099511628211;
        public static readonly uint FnvOffset32 = 2166136261;
        public static readonly ulong FnvOffset64 = 14695981039346656037;

        internal static uint To32BitFnv1aHash(this string toHash,
                                            bool separateUpperByte = false)
        {
            IEnumerable<byte> bytesToHash;

            if (separateUpperByte)
                bytesToHash = toHash.ToCharArray()
                                    .Select(c => new[] { (byte)((c - (byte)c) >> 8), (byte)c })
                                    .SelectMany(c => c);
            else
                bytesToHash = toHash.ToCharArray().Select(Convert.ToByte);

            //this is the actual hash function; very simple
            uint hash = FnvHash.FnvOffset32;

            foreach (var chunk in bytesToHash)
            {
                hash ^= chunk;
                hash *= FnvHash.FnvPrime32;
            }

            return hash;
        }
    }

    /// <summary>
    /// makes using the generated mission items easier to use
    /// </summary>
    public class MissionItem: MavlinkMsgEventArgs<mavlink_mission_item_int_t>
    {
        /// <summary>
        /// default ctor that creates an empty msg
        /// </summary>
        public MissionItem(MavlinkWireVersion version)
            : base(new mavlink_mission_item_int_t(), MAVLINK_MSG_ID.MISSION_ITEM_INT, null)
        {
            CoordinateFrame = MAV_FRAME.GLOBAL_RELATIVE_ALT;
            MissionType = MAV_MISSION_TYPE.MISSION;
            Command = MAV_CMD.WAYPOINT;
        }

        public MissionItem(mavlink_mission_item_int_t msg)
            : base(msg, null)
        { }

        internal MissionItem(Packet p) : base(p.Deserialize<mavlink_mission_item_int_t>(), p) { }

        /// <summary>
        /// Default is Mission, but can be changed efore sending request, if desired
        /// </summary>
        public MAV_MISSION_TYPE MissionType
        {
            get => (MAV_MISSION_TYPE)rawMsg.mission_type;
            set => rawMsg.mission_type = (byte)value;
        }

        protected const double DegToInt = 10000000.0;

        public MAV_CMD Command { get => (MAV_CMD)rawMsg.command; set => rawMsg.command = (ushort)value; }

        public double Lattitude { get => rawMsg.x / DegToInt; set => rawMsg.x = (int)(value * DegToInt); }

        public double Longitude { get => rawMsg.y / DegToInt; set => rawMsg.y = (int)(value * DegToInt); }

        public byte TargetSystem { get => rawMsg.target_system; set => rawMsg.target_system = value; }

        public MAV_COMPONENT TargetComponent { get => (MAV_COMPONENT)rawMsg.target_component; set => rawMsg.target_component = (byte)value; }

        /// <summary>
        /// meters (frame decides relative (from launch) or absolute (msl))
        /// </summary>
        public float Altitude { get => rawMsg.z; set => rawMsg.z = value; }

        public AutoContinueModes Continuation
        {
            get => (AutoContinueModes)rawMsg.autocontinue;
            set => rawMsg.autocontinue = (byte)value;
        }

        /// <summary>
        /// Zero indexed ID for each item in mission
        /// </summary>
        public ushort MissionID { get => rawMsg.seq; set => rawMsg.seq = value; }

        /// <summary>
        /// default is <see cref="MAV_FRAME.GLOBAL_RELATIVE_ALT"/>
        /// </summary>
        public MAV_FRAME CoordinateFrame
        {
            get => (MAV_FRAME)MavLinkMessage.frame;

            protected set => rawMsg.frame = (byte)value;
        }

        public override string ToString()
        {
            return $"{nameof(MissionItem)} Type:{MissionType} {MissionID}: [{Lattitude}, {Longitude}, {Altitude}]";
        }
    }
}
