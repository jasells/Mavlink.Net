using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using MavLink.Net.Generated;
using MavLink.Net.Core.Serializers;
using System.Reactive.Linq;
using System.Reactive.Concurrency;

namespace MavLink.Net.Core
{
    /// <summary>
    /// Provides basic pakcet parsing impl for the MAVlink protocol and provides events for supported 
    /// message types that are received.
    /// http://www.qgroundcontrol.org/mavlink/start
    /// </summary>
    public class MavLinkManager : IDisposable
    {
        public const byte MavStartByte = Constants.MAVLINK_STX_MAVLINK1;//0xFE;
        public const byte MavStartByte20 = Constants.MAVLINK_STX;

        /// <summary>
        /// standard bauds
        /// </summary>
        //public enum bauds { bps115200 = 115200, bps56700 = 56700, bps38400 = 38400, bps19200 = 19200, bps9600 = 9600 };

        public uint Badpackets { get { return decoder.Badpackets; } }

        public uint TotalPackets { get { return decoder.TotalPackets; } }

        /// <summary>
        /// 100% = no dropped packets.
        /// </summary>
        public float LinkQuality => qual;

        public IObservable<float> LinkQualityRx { get; private set; }

        private IObserver<float> LinkQualPub;

        private float CalcLinkQuality()
        {
            Debug.WriteLine("calc link qual");

            if (!qualIsDirty)
                return qual = 0;

            qualIsDirty = false;

            byte[] awin;

            lock (packetWindow)
            {
                awin = packetWindow.ToArray();//.Select(p => p.Sequence)
            }

            int count = awin.Length;

            int total = 0;
            for (int i = 1; i < count; ++i)
            {
                int dif = awin[i] - awin[i - 1];

                if (dif < 0)
                    dif += 256;

                total += dif;
            }
            var val = 1 - (1f * (total) / --count - 1f);
            val = Math.Max(val, 0);
           return qual = val * 100;
        }
        private volatile float qual;
        private volatile bool qualIsDirty = false;

        public MavlinkWireVersion MavlinkWireVersion => decoder.MavlinkWireVersion;


        Timer tmr;
        LinkedList<byte> packetWindow;

        IObservable<Packet> packetStream;// = new System.Reactive.Subjects.Subject<Packet>();
        PacketDecoder decoder;
        Rx.MavlinkSubject<HeartbeatEventArgs> HeartBeats;
        Rx.MavlinkSubject<VfrHudEventArgs> VfrHuds;
        Rx.MavlinkSubject<SystemStatusEventArgs> SystemStatus;
        Rx.MavlinkSubject<StatusTextEventArgs> StatusTextUpdates;
        Rx.MavlinkSubject<AttitudeEventArgs> Attitudes;
        Rx.MavlinkSubject<GpsEventArgs> GpsUpdates;
        Rx.MavlinkSubject<CmdAckEventArgs> CmdAks;
        Rx.MavlinkSubject<GpsRawIntEventArgs> RawGpsUpdates;
        Rx.MavlinkSubject<MissionAckventArgs> MissionAcks;
        Rx.MavlinkSubject<RcRawChanEventArgs> RcRawUpdates;
        Rx.MavlinkSubject<RcChanEventArgs> RcChanUpdates;
        Rx.MavlinkSubject<Parameter> ParamUpdates;
        Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_autopilot_version_t>> AutopilotVersionUpdates;
        Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_sensor_offsets_t>> SensorOffsetUpdates;
        Rx.MavlinkSubject<ScaledIMUEventArgs> ScaledImuUpdates;


        #region Mavlink Message Rx events

        /// <summary>
        /// genaeric event handler definition to as prototype for all MavLink messages
        /// </summary>
        /// <typeparam name="TMavlinkMessageType"></typeparam>
        /// <param name="msg"></param>
        //public delegate void MavLinkMessageHandler<TMavlinkMessageType>(MavlinkMsgEventArgs<TMavlinkMessageType> msg) where TMavlinkMessageType : struct;


        /// <summary>
        /// raised when a heartbeat message is received
        /// </summary>
        //public event MavLinkMessageHandler<mavlink_heartbeat_t> HeartBeatEvent;

        /// <summary>
        /// raised when a CMD_ACK message is received
        /// </summary>
        public IObservable<CmdAckEventArgs> CmdAckRx { get => this.CmdAks.Stream; }

        /// <summary>
        /// raised when a mavlink_mission_ack_t message is received
        /// </summary>
        public IObservable<MissionAckventArgs> MissionAckRx { get => this.MissionAcks.Stream; }


        /// <summary>
        /// Rx stream of HeartBeat msgs from the MAV
        /// </summary>
        public IObservable<HeartbeatEventArgs> HeartBeatRx { get => this.HeartBeats.Stream; }

        /// <summary>
        /// Rx stream of VfrHUD msgs 
        /// </summary>
        public IObservable<VfrHudEventArgs> VfrHudRx { get => this.VfrHuds.Stream; }


        public IObservable<SystemStatusEventArgs> SystemStatusRx { get => this.SystemStatus.Stream; }


        public IObservable<AttitudeEventArgs> AttitudeRx => this.Attitudes.Stream;

        public IObservable<GpsEventArgs> GpsStatusRx => this.GpsUpdates.Stream;

        public IObservable<StatusTextEventArgs> StatusTextRx => this.StatusTextUpdates.Stream; 
        
        /// <summary>
        /// Raised when mavlink_gps_raw_int_t received
        /// </summary>
        public IObservable<GpsRawIntEventArgs> GpsRawIntRx  => this.RawGpsUpdates.Stream; 


        /// <summary>
        /// Raised when rc raw channel info Rx
        /// </summary>
        public IObservable<RcRawChanEventArgs> RcRawChanRx => this.RcRawUpdates.Stream;

        /// <summary>
        /// Rc channel 
        /// </summary>
        public IObservable<RcChanEventArgs> RcChanRx => RcChanUpdates.Stream; 

        /// <summary>
        /// provides a stream of parameters reported by the platform
        /// **TODO: these should be saved for replay?
        /// </summary>
        public IObservable<Parameter> ParameterRx => this.ParamUpdates.Stream;


        public IObservable<MavlinkMsgEventArgs<mavlink_autopilot_version_t>> AutopilotVersionRx => this.AutopilotVersionUpdates.Stream;

        public IObservable<MavlinkMsgEventArgs<mavlink_sensor_offsets_t>> SensorOffsetsRx => this.SensorOffsetUpdates.Stream;


        /// <summary>
        /// Raised when scaled IMU msg Rx
        /// </summary>
        public IObservable<MavlinkMsgEventArgs<mavlink_scaled_imu_t>> ScaledImuRx;

        #endregion

        #region life cycle methods
        /// <summary>
        /// Need to know where the data is coming from.
        /// </summary>
        /// <param name="srcePort"></param>
        public MavLinkManager()
        {
            disposables = new List<IDisposable>();

            var pub = new System.Reactive.Subjects.ReplaySubject<float>(1);
            pub.OnNext(qual);//intial value
            LinkQualityRx = pub.Publish().AutoConnect();
            LinkQualPub = pub;

            HeartBeats = new Rx.MavlinkSubject<HeartbeatEventArgs>(MAVLINK_MSG_ID.HEARTBEAT);

            VfrHuds = new Rx.MavlinkSubject<VfrHudEventArgs>(MAVLINK_MSG_ID.VFR_HUD);

            SystemStatus = new Rx.MavlinkSubject<SystemStatusEventArgs>(MAVLINK_MSG_ID.SYS_STATUS);

            Attitudes = new Rx.MavlinkSubject<AttitudeEventArgs>(MAVLINK_MSG_ID.ATTITUDE);

            GpsUpdates = new Rx.MavlinkSubject<GpsEventArgs>(MAVLINK_MSG_ID.GPS_STATUS);

            StatusTextUpdates = new Rx.MavlinkSubject<StatusTextEventArgs>(MAVLINK_MSG_ID.STATUSTEXT);

            CmdAks = new Rx.MavlinkSubject<CmdAckEventArgs>(MAVLINK_MSG_ID.COMMAND_ACK);

            MissionAcks = new Rx.MavlinkSubject<MissionAckventArgs>(MAVLINK_MSG_ID.MISSION_ACK);

            RawGpsUpdates = new Rx.MavlinkSubject<GpsRawIntEventArgs>(MAVLINK_MSG_ID.GPS_RAW_INT);

            RcRawUpdates = new Rx.MavlinkSubject<RcRawChanEventArgs>(MAVLINK_MSG_ID.RC_CHANNELS_RAW);

            RcChanUpdates = new Rx.MavlinkSubject<RcChanEventArgs>(MAVLINK_MSG_ID.RC_CHANNELS);

            ParamUpdates = new Rx.MavlinkSubject<Parameter>(MAVLINK_MSG_ID.PARAM_VALUE);

            AutopilotVersionUpdates = new Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_autopilot_version_t>>(MAVLINK_MSG_ID.AUTOPILOT_VERSION);

            SensorOffsetUpdates = new Rx.MavlinkSubject<MavlinkMsgEventArgs<mavlink_sensor_offsets_t>>(MAVLINK_MSG_ID.SENSOR_OFFSETS);

            ScaledImuUpdates = new Rx.MavlinkSubject<ScaledIMUEventArgs>(MAVLINK_MSG_ID.SCALED_IMU);
        }


        List<IDisposable> disposables;

        /// <summary>
        /// Finalizer, called by GC.  Probably not necessary.
        /// </summary>
        ~MavLinkManager()
        {
            Dispose(false);
        }

        /// <summary>
        /// Cleans up resources/mem when this instance is no longer needed.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
        }

        protected virtual void Dispose(bool disposing)
        {
            //runRxT = false;//safe to do, even from GC

            if (disposing)
            {
                //**TODO: meed to stop the read thread first.
                //runRxT = false;

                //un-sub from Rx packet stream
                foreach (var c in disposables) c.Dispose();

                //while (!readThreadExited)
                //    //Thread.Sleep(1);//wait
                //    Task.Delay(TimeSpan.FromMilliseconds(1));

                //Close();//try to close the port
                //MessageFactories.Clear();//remove event factories, allow mem to reclaim, and prevent rogue read thread.
            }
            else
            {
                ////if called from Finalizer(GC), not safe to make calls to other managed types, so
                //// just release the refs so GC can clean them up sooner (maybe).
                ////myPort = null;
                //myReadStream = null;

                ////myReadThread = null;
                //myReadTask = null;

                ////MessageFactories = null;
            }
        }


        #endregion

        /// <summary>
        /// 
        /// </summary>
        /// <param name="decoder"></param>
        /// <param name="SystemID">value of 1 will subscribe to first autopilot observed with SystemID = 1 </param>
        /// <param name="Component"></param>
        /// <returns></returns>
        public MavLinkManager ObservePackets(PacketDecoder decoder, int SystemID = 1, int Component = 1 )
        {
            this.decoder = decoder;

            HeartBeats.ObservePackets(packetStream = decoder.PacketStream, p => new HeartbeatEventArgs(p), SystemID);
            VfrHuds.ObservePackets(packetStream, p => new VfrHudEventArgs(p), SystemID);
            SystemStatus.ObservePackets(packetStream, p => new SystemStatusEventArgs(p), SystemID);
            Attitudes.ObservePackets(packetStream, p => new AttitudeEventArgs(p), SystemID);
            GpsUpdates.ObservePackets(packetStream, p => new GpsEventArgs(p), SystemID);
            StatusTextUpdates.ObservePackets(packetStream, p => new StatusTextEventArgs(p), SystemID);
            CmdAks.ObservePackets(packetStream, p => new CmdAckEventArgs(p), SystemID);
            MissionAcks.ObservePackets(packetStream, p => new MissionAckventArgs(p), SystemID);
            RawGpsUpdates.ObservePackets(packetStream, p => new GpsRawIntEventArgs(p), SystemID);
            RcRawUpdates.ObservePackets(packetStream, p => new RcRawChanEventArgs(p), SystemID);
            RcChanUpdates.ObservePackets(packetStream, p => new RcChanEventArgs(p), SystemID);
            ParamUpdates.ObservePackets(packetStream, p => new Parameter(p), SystemID);
            AutopilotVersionUpdates.ObservePackets(packetStream, p => new MavlinkMsgEventArgs<mavlink_autopilot_version_t>(p), SystemID);
            SensorOffsetUpdates.ObservePackets(packetStream, p => new MavlinkMsgEventArgs<mavlink_sensor_offsets_t>(p), SystemID);
            ScaledImuUpdates.ObservePackets(packetStream, p => new ScaledIMUEventArgs(p), SystemID);

            packetWindow = new LinkedList<byte>();

            var win = packetStream.ObserveOn(Rx.SerialScheduler.DefaultScheduler)//TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
                                .Subscribe(nextP =>
                               {
                                   qualIsDirty = true;
                                   //Packet first = null;
                                   lock (packetWindow)
                                   {
                                       packetWindow.AddLast(nextP.Sequence);
                                       int count = 50;
                                       if (packetWindow.Count > count)
                                       {
                                           //first = packetWindow.First.Value;
                                           packetWindow.RemoveFirst();
                                       }
                                   }

                                   //first?.Release();
                               });

            if (tmr == null)
                tmr = new Timer(new TimerCallback(state => 
                {
                    if(qualIsDirty)
                        LinkQualPub.OnNext(CalcLinkQuality());
                }), null, 0, 330);


            //var obs = Observable.Interval(TimeSpan.FromMilliseconds(250), TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning)))
            //            .Publish()
            //            .Subscribe(next => 
            //            {
            //                if (qualIsDirty)
            //                {
            //                    LinkQualPub.OnNext(CalcLinkQuality());
            //                }
            //            });


            disposables.Add(win);

            return this;
        }


        /// <summary>
        /// Sends a message per specified MAVLINK_MSG_ID.  Generics used to aid sending correct payload struct
        /// </summary>
        /// <typeparam name="TMavStruct"></typeparam>
        /// <param name="msgId"></param>
        /// <param name="payload"></param>
        public async void SendMsg<TMavStruct>(System.IO.Stream writeStream, MAVLINK_MSG_ID msgId, TMavStruct payload, int sendCount = 1, int Hz = 20, MavlinkWireVersion format = MavlinkWireVersion.Mavlink10) where TMavStruct: struct
        {
            //**TODO: check MAVLINK_MSG_ID and TMavStruct match?

            if (writeStream == null) return;

            int sleep = (int)(1000 * 1f / Hz);

            //get the packet ( we need a local ref to the array for length)
            //**TODO: need to increment the msg sends for the sequence num.?
            //byte[] packet = GenerateMAVLinkPacket(msgId, payload, sequence++);

            byte[] packet;

            //if the dected version is 2.0, use it no matter what is specified in param?
            if (format != MavlinkWireVersion
                && 
                MavlinkWireVersion == MavlinkWireVersion.Mavlink20)
            {
                format = MavlinkWireVersion.Mavlink20;
            }

            if (format == MavlinkWireVersion.Mavlink10)
                packet = payload.GenPacket<TMavStruct>(msgId, sequence++);
            else
                packet = payload.GenPacket20<TMavStruct>(msgId, sequence++);


            for (int i = 0; i < sendCount; ++i, ++totalSends)
            {
                if (i > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(sleep)).ConfigureAwait(false);
                    //assumes v 1.0
                    packet[2] = sequence++;
                }
                try
                {
                    //**TODO: fix this mess!

                    Debug.WriteLine($"sending {format} format msg: {msgId}");

                    //lock (this)//we can read and write @ same time... so lock on this for the send...//**TOOD: check might need some validation that we're ok
                    writeStream.Write(packet, 0, packet.Length);
                    writeStream.Flush();
                }
                catch(Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"{nameof(MavLinkManager)}.{nameof(SendMsg)} write error: " + ex);
                }
            }
        }
        private uint totalSends = 0x0;
        private volatile byte sequence = 0x0;
    }
}