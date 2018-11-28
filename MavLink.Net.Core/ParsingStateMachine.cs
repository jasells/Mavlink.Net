using System;
using System.Collections.Generic;
using System.Text;

namespace MavLink.Net.Core
{
    internal enum ParsingPhase
    {
        Sync1,
        Sync2,
        Id,
        Length,
        Data,
        CrcPassed,
        CrcFailed,
    }

    internal class ParseResult
    {
        public ParsingPhase EndingPhase { get; set; }

        public byte[] Packet { get; set; }

        public int Offset { get; set; }
    }


    internal static class ParsingStateMachine
    {
        static ParsingPhase myPhase;

        static private byte _length;
        static private byte[] _buffer;
        static private byte _id;
        static private int _offset;

        // set to the correct val
        internal static byte SyncByteVal;

        static public event EventHandler<byte[]> FullPacket;

        public static ParseResult ParsePacket(byte[] packet)
        {
            var result = new ParseResult();

            foreach (var b in packet)
            {
                switch (myPhase)
                {
                    case ParsingPhase.Sync1:
                        if (b == SyncByteVal)
                        {
                            myPhase = ParsingPhase.Sync2;
                        }

                        break;
                    case ParsingPhase.Sync2:
                        if (b == SyncByteVal)
                        {
                            myPhase = ParsingPhase.Id;
                        }
                        else
                        {
                            myPhase = ParsingPhase.Sync1;
                        }

                        break;
                    case ParsingPhase.Id:
                        _id = b;
                        myPhase = ParsingPhase.Length;
                        break;
                    case ParsingPhase.Length:
                        if (b > 4)
                        {
                            _length = b;
                            _buffer = new byte[_length];
                            _buffer[0] = SyncByteVal;
                            _buffer[1] = SyncByteVal;
                            _buffer[2] = _id;
                            _buffer[3] = _length;
                            _offset = 4;
                            myPhase = ParsingPhase.Data;
                        }
                        else
                        {
                            if (b == SyncByteVal)
                            {
                                myPhase = ParsingPhase.Sync2;
                            }
                            else
                            {
                                myPhase = ParsingPhase.Sync1;
                            }
                        }

                        break;
                    case ParsingPhase.Data:
                        _buffer[_offset++] = b;
                        if (_offset == _length)
                        {
                            FullPacket?.Invoke(result, _buffer);
                            myPhase = ParsingPhase.Sync1;
                        }

                        break;
                }
            }

            return result;
        }
    }
}
