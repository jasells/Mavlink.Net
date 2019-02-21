using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using MavLink.Net.Generated;
using System.Threading;
using MavLink.Net.Core;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Reactive.Concurrency;
using Debug = System.Diagnostics.Debug;
using System.Linq;
using MavLink.Net.Extensions.MissionProtocol;

//This file breaks out the base MssionProtocol impl for MavController... makes for easy port to seperate class, if desired

namespace MavLink.Net.Extensions
{
    public partial class MavController
    {

        /// <summary>
        /// uploads all waypoints currently defined in <seealso cref=""/>
        /// </summary>
        /// <param name="waypointCount"></param>
        /// <returns></returns>
        virtual public async Task<MissionAckEventArgs> UploadMission(IEnumerable<MissionItem> mission)
        {
            //check the mission to make sure only one type of missionis being upload (mission, fence, etc)
            var mTypes = mission.Select(mItem => mItem.MissionType).Distinct();

            if (mTypes.Count() > 1) throw new ArgumentOutOfRangeException($"only one {nameof(MissionItem.MissionType)} allowed when uploading mission. \n Upload differenet {nameof(MissionItem.MissionType)}s seperately");

            var missionType = mTypes.First();


            var countMsg = new mavlink_mission_count_t
            {
                target_system = SystemID,
                target_component = ComponentID,
                count = (ushort)mission.Count(),
                mission_type = (byte)missionType,
            };


            int timeout = 1500;
            bool ready = false;

            do
            {
                //watch for response to count msg (remote sys is ready)
                var countAck = myLinkMan
                    .MissionRequestRx
                    .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                    .Where(m => m.MissionType == missionType)
                    .Take(1)
                    .ToTask(new CancellationTokenSource(timeout).Token)
                    .ContinueWith(t =>
                    {
                        if (!t.IsCanceled)
                            ready = (t.IsCompleted && t.Result != null);
                        else
                            ready = false;
                    });

                //tell remote sys hoy many waypoints we're about to send...
                SendMsg(MAVLINK_MSG_ID.MISSION_COUNT, countMsg);

                //await to make sure count was Rc remotely before we send...
                await countAck.ConfigureAwait(false);

            } while (!ready);

            var result = GetMissionUploadAckAsync(missionType, timeout*3);

            ////ardupilot also send this afer ack...
            //var ackT = myLinkMan.StatusTextRx
            //    .Where(m => m.StatusTxt.ToLower().Contains("flight plan"))
            //    .Take(1)
            //    .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
            //    .ToTask(new CancellationTokenSource(timeout).Token)
            //    .ContinueWith(t =>
            //    {
            //        if (t.Status == TaskStatus.RanToCompletion)
            //        //&& t.Result.StatusTxt.Equals("flight plan received"))
            //        {
            //            accepted = true;

            //            Debug.WriteLine($"mission upload ack: {t.Result.StatusTxt}");
            //        }
            //    });

            foreach (var item in mission)
            {
                SendMsg(MAVLINK_MSG_ID.MISSION_ITEM_INT, item.MavLinkMessage);
            }

            EndMissionUpload(missionType);

            return await result.ConfigureAwait(false);
        }

        protected Task<MissionAckEventArgs> GetMissionUploadAckAsync(MAV_MISSION_TYPE missionType, int timeout)
        {
            //Mission ack only sent @ end ...
            return myLinkMan.MissionAckRx
                            .ObserveOn(TaskPoolScheduler.Default)
                            .Where(m => m.MissionType == missionType)
                            .Take(1)
                            .ToTask(new CancellationTokenSource(timeout).Token)
                            .ContinueWith(t =>
                            {
                                if (t.Status == TaskStatus.RanToCompletion)
                                    return t.Result;
                                else
                                    return MAV_MISSION_RESULT.MAV_MISSION_ERROR.ToMissionAck(missionType);
                            });
        }

        /// <summary>
        /// tells remote node that all items are sent
        /// </summary>
        /// <param name="missionType"></param>
        private void EndMissionUpload(MAV_MISSION_TYPE missionType)
        {
            var end = new MissionAckEventArgs(MavlinkWireVersion.Mavlink20)
            {
                ComponentID = ComponentID,
                SystemID = SystemID,
                MissionType = missionType,
            };

            //send end of mission msg
            SendMsg(MAVLINK_MSG_ID.MISSION_ACK, end.MavLinkMessage);
        }

        ///// <summary>
        ///// sends a msg to mark the end of mission waypoint upload
        ///// </summary>
        //virtual protected async Task<bool> EndMissionWaypoints()
        //{
        //    //**TODO: need refactor.  not sure this was ever valid?  Appears not valid in MAV2.0, as no ENUM_END val

        //    var req = new mavlink_mission_ack_t();
        //    req.target_system = SystemID;
        //    req.target_component = ComponetID;
        //    req.type = (byte)MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED;//tell the AV that this is end of waypoints

        //    SendMsg(MAVLINK_MSG_ID.MISSION_ACK, req);

        //    //           return true;

        //    //return false to indicate no-op, but avoid larger re-factor right now
        //    return await Task.FromResult(false);
        //}

        /// <summary>
        /// clears the Mission waypoints from remote
        /// </summary>
        /// <param name="timeOut"></param>
        /// <param name="retries"></param>
        /// <returns></returns>
        virtual public async Task<MissionAckEventArgs> ClearMission(int timeOut = 1500, int retries = 5)
        {
            bool timedOut = true;
            int iTry = 0;
            MissionAckEventArgs ack;

            do
            {
                ack = await ClearMissionAsync(MAV_MISSION_TYPE.MISSION, timeOut).ConfigureAwait(false);
                timedOut = ack.TimedOut;
                ++iTry;
            }
            while (timedOut && iTry < retries);

            return ack;
        }

        virtual protected async Task<MissionAckEventArgs> ClearMissionAsync(MAV_MISSION_TYPE mType, int timeout = 200)
        {
            var clear = new mavlink_mission_clear_all_t
            {
                target_component = ComponentID,
                target_system = SystemID,
                mission_type = (byte)mType,
            };

            SendMsg( MAVLINK_MSG_ID.MISSION_CLEAR_ALL, clear);

            return await myLinkMan.MissionAckRx
                .ObserveOn(System.Reactive.Concurrency.TaskPoolScheduler.Default)
                //if MavLink had the mission-waypoint index in this message... we could do this faster!
                .Where(m => m.MavLinkMessage.type == clear.mission_type)
                .Take(1)
                .ToTask(new CancellationTokenSource(timeout).Token)
                .ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        System.Diagnostics.Debug.WriteLine($"got Clear Mission Ack: {t.Result.Result}");

                        return t.Result;
                    }
                    else  //time out 
                    {
                        System.Diagnostics.Debug.WriteLine($"Clear Mission failed: {t.Status}");

                        return MAV_MISSION_RESULT.MAV_MISSION_ERROR.ToMissionAck(MAV_MISSION_TYPE.MISSION);
                    }
                })
                .ConfigureAwait(false);
        }



        /// <summary>
        /// request some, or all of the Mission from remote node
        /// </summary>
        /// <param name="missionCount"></param>
        /// <returns></returns>
        virtual public async Task<List<MissionItem>> RequestMissionList(ushort missionCount = 0)
        {
            ushort mycount = missionCount;

            //if provided the missionCount, that's how many we'll ask for, otherwise, ask the MAV for all
            if (missionCount == 0)
                mycount = await RequestMissionCount();

            var mItems = myLinkMan.MissionItemsRx.ObserveOn(TaskPoolScheduler.Default)
                                    .Subscribe(item => Debug.WriteLine(item));

            //var sw = new System.Diagnostics.Stopwatch();
            //sw.Restart();

            var requests = new List<Task<MissionItemRes>>(mycount);
            var mission = new List<MissionItem>(mycount);

            for (ushort i = 0; i < mycount; ++i)
                requests.Add(RequestMissionItem(i, timeout: 1500 + i*50));//multiple items take longer...

            do
            {
                //Debug.WriteLine($"waiting for items.....");
                //Task.WaitAll(requests.ToArray());//this will work ok for a fairly short list... may be too slow for long missions....(see timeout above)?
                Task.WaitAny(requests.ToArray());

                //filter requests down to the ones that failed and retry
                var retry = requests.Where(t => !t.IsCompleted).ToList();
                retry.AddRange(requests.Where(t => t.IsCompleted && !t.Result.Successful)
                                       .Select(r => RequestMissionItem(r.Result.MissionID)).ToList());

                //retry.addrange and mission.addrange are in race condition.... should only manifest on long missions, 
                mission.AddRange(requests.Where(t => t.IsCompleted && t.Result.Successful ).Select(t => t.Result.Item));

                requests = retry;
            }
            while (requests.Count() > 0);//do we need an over-all timeout? how do communicate if it timed out?

            //**note: ArduPilot responds in < 500ms *if* telem msgs are coming down.  Longer if not...
            Task.WaitAll(requests.ToArray());
            //var c = mission.Count();

            //make sure to clean up duplicates....
            mission = mission.Distinct(new MissionItemComparer()).OrderBy(m => m.MissionID).ToList();
            //sw.Stop();

            //await Task.Delay(10000);//for debugging, allow extra time to see if timeouts are too short...

            mItems.Dispose();//clear the observer

            //** perhaps we should push the updated MisstionItems via an Observable (above instead of adding to list???
            return mission; //may need to filter out duplicates due to race condition in retry loop for long missions.....
        }

        protected async Task<ushort> RequestMissionCount( MAV_MISSION_TYPE mType = MAV_MISSION_TYPE.MISSION)
        {
            ushort mycount = 0;
            bool gotCount = false;
            var cmd = new mavlink_mission_request_list_t
            {
                target_component = ComponentID,
                target_system = SystemID,
                mission_type = (byte)mType,
            };

            do
            {
                SendMsg(MAVLINK_MSG_ID.MISSION_REQUEST_LIST, cmd, 3);

                var mCount = myLinkMan.MissionCountRx.ObserveOn(TaskPoolScheduler.Default)
                                        .Take(1)
                                        .ToTask(new CancellationTokenSource(500).Token);
                using (mCount)
                {
                    try
                    {
                        mycount = (await mCount.ConfigureAwait(false)).MavLinkMessage.count;
                        gotCount = true;
                        Debug.WriteLine($"Rx MissionCount: [{(MAV_MISSION_TYPE)mCount.Result.MavLinkMessage.mission_type}, {mCount.Result.MavLinkMessage.count}]");
                    }
                    catch (TaskCanceledException tex)
                    {
                        var ex = tex.StackTrace;
                    }
                }
            } while (!gotCount);//rettry

            return mycount;
        }

        /// <summary>
        /// provides Response to MissionItemRequests sent
        /// </summary>
        public class MissionItemRes
        {
            public MissionItem Item;
            public ushort MissionID;
            public bool Successful = true;

        }

        /// <summary>
        /// send a requist for a single MissionItem (Waypoint) from the remote node (MAV)
        /// </summary>
        /// <param name="missionID"></param>
        /// <param name="missionType"></param>
        /// <param name="timeout"></param>
        /// <returns></returns>
        virtual public async Task<MissionItemRes> RequestMissionItem(ushort missionID, MAV_MISSION_TYPE missionType = MAV_MISSION_TYPE.MISSION, int timeout = 1500)
        {
            var req = new mavlink_mission_request_int_t
            {
                target_component = ComponentID,
                target_system = SystemID,
                mission_type = (byte)missionType,
                seq = missionID,//the waypoint/item's ID
            };

            SendMsg( MAVLINK_MSG_ID.MISSION_REQUEST_INT, req);

            return await myLinkMan.MissionItemsRx
                                .ObserveOn(TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                                .Where(item => item.MissionID == missionID && item.MissionType == missionType)
                                .Take(1)//look for only one
                                .ToTask(new CancellationTokenSource(timeout).Token)
                                .ContinueWith(t =>
                                {
                                    if (t.Status != TaskStatus.RanToCompletion)
                                    {
                                        Debug.WriteLine($"Timeout waiting for item:{missionID}");
                                        return new MissionItemRes { MissionID = missionID, Successful = false };
                                    }
                                    else
                                        return new MissionItemRes { Item = t.Result };
                                })
                                .ConfigureAwait(false);
        }

        public class NavToResult
        {
            public ushort MissionID;
            public bool Success;
            public StatusTextEventArgs FailureMsg;

            public override string ToString()
            {
                var val = $"{nameof(NavToResult)}: [{nameof(Success)}: {Success}, {nameof(MissionID)}:{MissionID} ";

                if(!Success)
                {
                    val += FailureMsg.StatusTxt;
                }

                val += "]";

                return val;
            }
        }

        /// <summary>
        /// tells the remote system to immediately go to the specified mission waypoint
        /// </summary>
        /// <param name="missionID"></param>
        /// <returns></returns>
        public async Task<NavToResult> NavTo(ushort missionID, int timeout = 1500)
        {
            var cmd = new mavlink_mission_set_current_t
            {
                target_component = ComponentID,
                target_system = SystemID,
                seq = missionID,
            };

            var cancelF = new CancellationTokenSource(timeout + 1);
            var failureWatch = myLinkMan.StatusTextRx.ObserveOn(TaskPoolScheduler.Default)
                                        .Take(1)
                                        .ToTask(cancelF.Token)
                                        .ContinueWith(t =>
                                        {
                                            if (t.IsCanceled) //timedout and got nor ffailure msg...
                                            {
                                                return new StatusTextEventArgs { StatusTxt = "timed out waiting for error msg"};
                                            }
                                            else
                                                return t.Result;
                                        });

            SendMsg(MAVLINK_MSG_ID.MISSION_SET_CURRENT, cmd, 1);

            bool timedOut = false;

            var success = myLinkMan.CurrentMissionItemRx.ObserveOn(TaskPoolScheduler.Default)
                                    .Take(1)
                                    .ToTask(new CancellationTokenSource(timeout).Token)
                                    .ContinueWith(t =>
                                    {
                                        if(t.IsCanceled)
                                        {
                                            timedOut = true;
                                            return (ushort)0;
                                        }
                                        else
                                        {
                                            return t.Result.MavLinkMessage.seq;
                                        }
                                    });

            var res = new NavToResult() { Success = true };

            await success.ConfigureAwait(false);

            if (timedOut)
            {
                res.Success = false;
                res.FailureMsg = await failureWatch.ConfigureAwait(false);
            }
            else
            {
                cancelF.Cancel();//no need to continue watching for failure
                res.MissionID = success.Result;
            }

            return res;
        }
    }
}
