using System;
using System.Collections.Generic;
using System.Text;
using System.Reactive.Subjects;
using System.Reactive.Linq;
using MavLink.Net.Generated;
using Debug = System.Diagnostics.Debug;
using System.Reactive.Concurrency;
using System.Threading.Tasks;

namespace MavLink.Net.Core.Rx
{
    public abstract class SerialScheduler
    {
        /// <summary>
        /// A default single threaded scheduler for pushing new Mavlink messages?
        /// Possibly keeps ordering, but creates new threads?
        /// </summary>
        readonly public static IScheduler DefaultScheduler = new Lazy<IScheduler>(() => new EventLoopScheduler()).Value;

        //TaskPoolScheduler.Default).Value;

        //new EventLoopScheduler()).Value;

        //TaskPoolScheduler.Default.DisableOptimizations(typeof(ISchedulerLongRunning))).Value;

        //private readonly static ISchedu myDefSched;
    }

    /// <summary>
    /// provides a stream of typed objects representing
    /// a Mavlink msg of type <see cref="T"/>
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class MavlinkSubject<T>: SerialScheduler, IDisposable
    {
        private ReplaySubject<T> Subject;



        //new EventLoopScheduler()).Value;
        //NewThreadScheduler.Default.AsLongRunning() as IScheduler).Value;

        public IObservable<T> Stream => Subject.AsObservable();

        private void OnNextPacket(Packet p)
        {
            if (Subject.HasObservers && ConvertPacket != null)
            {
                Subject.OnNext(ConvertPacket(p));
            }
            //else if(ConvertPacket == null)
            //{
            //    Subject.OnError(new ArgumentNullException("no packet converter function set."));
            //}
        }

        //this is necessary b/c of the MavlinkEventArg<T> inheritance + non-empty ctor requirements
        //a refactor of this base class and child classes to composition *may* allow for a more 
        //generic/universal way of creating empty converted message types and then initializing them
        //via property injection?
        Func<Packet, T> ConvertPacket;
        readonly internal MAVLINK_MSG_ID myID;

        public MavlinkSubject<T> ConvertPackets(Func<Packet, T> onPacket)
        {
            ConvertPacket = onPacket;

            return this;
        }

        public MavlinkSubject(MAVLINK_MSG_ID msgID, int bufferSize = 0)
        {
            //mySched = new EventLoopScheduler();

            Subject = new ReplaySubject<T>( bufferSize);
            myID = msgID;
        }

        IDisposable packetSource;

        public MavlinkSubject<T> ObservePackets(IObservable<Packet> packStream, 
                                                Func<Packet, T> onPacket = null,
                                                int systemID = 1,
                                                IScheduler subscribeScheduler = null)
        {
            if (onPacket != null) ConvertPacket = onPacket;

            packetSource?.Dispose();//cancel previous sub

            packetSource =
                packStream //*TODO: add sysID to filter multi-vehicle streams
                .Where(p => p.MessageID == myID && p.SystemID == systemID)
                .ObserveOn(subscribeScheduler == null ? DefaultScheduler : subscribeScheduler)//todo: provide a task scheduler that provides a single thread
                .SubscribeOn(subscribeScheduler == null? DefaultScheduler: subscribeScheduler)
                .Subscribe(
                    nextP =>
                    {
                        //Debug.WriteLine($"--threadID: {System.Threading.Thread.CurrentThread.ManagedThreadId}");
                        //Debug.WriteLine($"--Rx a {nameof(Packet)}: MessageID: {nextP.MessageID}, {nextP.Sequence}");

                        OnNextPacket(nextP);
                        //nextP.Release();//this is not safe!
                    });

            return this;
        }


        public MavlinkSubject<T> StopObservePackets()
        {
            packetSource?.Dispose();
            return this;
        }

        public void Dispose()
        {
            ((IDisposable)Subject).Dispose();
            packetSource?.Dispose();
        }
    }
}
