using MavLink.Net.Generated;
using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Text;

namespace MavLink.Net.Core
{
    /// <summary>
    /// This derivation of LinkManager enables some uplink messages.  Was built for reverse engineering 
    /// qGroundControl messages sent to PX4.
    /// </summary>
    public class DebugMan : MavLink.Net.Core.MavLinkManager
    {
        Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_set_mode_t>> SetModes;
        Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_command_int_t>> CommandInts;
        Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_command_long_t>> CommandLongs;


        public IObservable<MavlinkMsgEventArgs<mavlink_set_mode_t>> SetModeRx { get => SetModes.Stream; }
        public IObservable<MavlinkMsgEventArgs<mavlink_command_int_t>> CommandIntRx { get => CommandInts.Stream; }
        public IObservable<MavlinkMsgEventArgs<mavlink_command_long_t>> CommandLongRx { get => CommandLongs.Stream; }

        public DebugMan() : base()
        {
            SetModes = new Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_set_mode_t>>(MAVLINK_MSG_ID.SET_MODE);
            CommandInts = new Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_command_int_t>>(MAVLINK_MSG_ID.COMMAND_INT);
            CommandLongs = new Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_command_long_t>>(MAVLINK_MSG_ID.COMMAND_LONG);

        }

        public override MavLinkManager ObservePackets(PacketDecoder decoder, int SystemID = 1, int Component = 1)
        {
            //use 255 for the GCS systemID, since this is the system sending it, not the vehicle (default of systemID = 1)
            SetModes.ObservePackets( decoder.PacketStream, p => new MavlinkMsgEventArgs<mavlink_set_mode_t>(p), 255);
            CommandInts.ObservePackets( decoder.PacketStream, p => new MavlinkMsgEventArgs<mavlink_command_int_t>(p), 255);
            CommandLongs.ObservePackets( decoder.PacketStream, p => new MavlinkMsgEventArgs<mavlink_command_long_t>(p), 255);

            //do the debug/mset mode command listening here
            SetModeRx.ObserveOn(TaskPoolScheduler.Default)//may cause out-of order printing!
                     .SubscribeOn(TaskPoolScheduler.Default)
                     .Subscribe(m =>
                        {
                            System.Diagnostics.Debug.WriteLine($"set mode cmd: {m.MavLinkMessage.base_mode.ToString("x2")}, {m.MavLinkMessage.custom_mode.ToString("x8")}");
                            System.Diagnostics.Debug.WriteLine($"base mode: {((MAV_MODE_FLAG)m.MavLinkMessage.base_mode)}");
                        });

            CommandIntRx.ObserveOn(TaskPoolScheduler.Default)
                     .SubscribeOn(TaskPoolScheduler.Default)
                     .Subscribe(m =>
                     {
                         System.Diagnostics.Debug.WriteLine($"cmd int: {(MAV_CMD)m.MavLinkMessage.command}");
                     });

            CommandLongRx.ObserveOn(TaskPoolScheduler.Default)
                    .SubscribeOn(TaskPoolScheduler.Default)
                    .Subscribe(m =>
                    {
                        System.Diagnostics.Debug.WriteLine($"cmd long: {(MAV_CMD)m.MavLinkMessage.command}");
                    });

            //init all the base streams/filters
            return base.ObservePackets(decoder, SystemID);
        }
    }
}
