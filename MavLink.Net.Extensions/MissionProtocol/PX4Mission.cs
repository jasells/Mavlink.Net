using System;
using System.Collections.Generic;
using System.Text;
using MavLink.Net.Extensions;
using System.Threading.Tasks;
using MavLink.Net.Generated;
using System.Threading;
using MavLink.Net.Core;
using System.Linq;
using MavLink.Net.Extensions.MissionProtocol;

namespace MavLink.Net.Extensions
{
    /// <summary>
    /// encapsulates PX4 specific impl related to Mission management/updates, etc
    /// </summary>
    public partial class PX4Controller
    {
        /// <summary>
        /// PX4 only supports mission Upload "microservice protocol" as described XXX
        /// </summary>
        /// <param name="mission"></param>
        /// <param name="retries"></param>
        /// <returns></returns>
        public override async Task<MissionAckEventArgs> UploadMission(IEnumerable<MissionItem> mission, int retries = 3)
        {
            commandedMission.Clear();
            commandedMission.AddRange(mission);

            //check the mission to make sure only one type of mission is being upload (mission, fence, etc)
            var mTypes = mission.Select(mItem => mItem.MissionType).Distinct();

            if (mTypes.Count() > 1) throw new ArgumentOutOfRangeException($"only one {nameof(MissionItem.MissionType)} allowed when uploading mission. \n Upload differenet {nameof(MissionItem.MissionType)}s seperately");

            var missionType = mTypes.First();

            // store the mission in the mission Updates lookup for the request handler to send from
            foreach (var item in mission)
            {
                // copies all items from mission into MissionUpdates (replaces the old item in MissionUpdates, if it already has an item with same key)
                MissionUpdates.AddOrUpdate(item.MissionID, item, (key, oldItem) => item);
            }

            int timeout = 1500 * 3;
            var MissionCountAck = SendMissionCount((ushort)mission.Count(), missionType, retries, timeout);

            var result = GetMissionUploadAckAsync(missionType, timeout);

            return await result.ConfigureAwait(false);
        }

        protected override bool FilterMissionItemsReceived(MissionItem item, ushort missionID, MAV_MISSION_TYPE missionType = MAV_MISSION_TYPE.MISSION)
        {
            //should allow us to now pull mission from the mav, since PX4 for fixed wing seems to be mangling
            //the missionType field, we will ignore it.
            // check for specifc AP stuff here  since PX doesn't appear to respond to the RequestAutoPilotVersion()
            if (myLinkMan.ReportedType == MAV_TYPE.FIXED_WING)
            {
                return item.MissionID == missionID;
            }
            else
            {
                return base.FilterMissionItemsReceived(item, missionID, missionType);
            }
        }

        protected override bool FilterMissionItemRequests(MissionRequestEventArgs req)
        {
            if (myLinkMan.ReportedType == MAV_TYPE.FIXED_WING)
            {
                return true;// no filtering
            }
            else
            {
                return base.FilterMissionItemRequests(req);
            }
        }

        /// <summary>
        ///  PX4 doesn't appear to send an ack for the count...  it just starts asking for missionItems.
        /// </summary>
        /// <param name="mission"></param>
        /// <param name="retries"></param>
        /// <param name="missionType"></param>
        /// <param name="timeout"></param>
        /// <returns></returns>
        protected override async Task<bool> SendMissionCount(ushort missionItemCount, MAV_MISSION_TYPE missionType, int retries, int timeout = 1500 * 3)
        {
            await base.SendMissionCount(missionItemCount, missionType, retries);


            // this needs to be faked to fit PX4's protocol impl... we *may* be able to track the individual missionitem requests as an ack/progress?
            // would have to treat request for item N as an ack for item N-1....
            return await Task.FromResult(true);
        }

        /// <summary>
        /// PX4 does not support partial mission update (consider removing this from <see cref="MavController"/>)
        /// </summary>
        /// <param name="partialMission"></param>
        /// <returns></returns>
        public override Task<bool> UpdateMission(IEnumerable<MissionItem> partialMission)
        {
            return Task.FromResult(false);
        }
    }
}
