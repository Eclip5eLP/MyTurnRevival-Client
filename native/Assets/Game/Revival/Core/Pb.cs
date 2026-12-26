// REVIVAL core: protobuf wire helpers for the revival's own messages (ids 9100-9199, not in Protocol.proto, so there are no protoc
// classes). Replaces what lua-protobuf's pb.encode / pb.decode did with the .proto text inside each Lua module.
//
// PbWriter builds a request body from field numbers (proto3: zero / empty values are left out, as pb.encode did):
//   RevivalMsgs.Send(9123, new PbWriter().String(1, name).String(2, desc).Int(3, icon).Int(4, joinMode));
// PbMsg reads a body without a schema; every accessor takes the field number of the server's proto text (a missing field gives
// the default, a sub message that is missing gives an empty PbMsg, never null):
//   int guildId = msg.Int(2); string name = msg.Msg(1).Str(2); foreach (PbMsg m in msg.Msgs(3)) { ... m.Int(1) ... }
// The same field of a body is asked as what it is: Str() / Msg() / Bytes() read a length-delimited field, Int() / Long() / Bool()
// a varint, Float() / Double() a fixed field, Ints() both a packed and an unpacked repeated number.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Google.Protobuf;
using UnityEngine;

namespace Revival.Game.Core
{
    /// <summary>Builds a protobuf message body field by field (see the file header). Chain the calls; ToArray() gives the bytes.</summary>
    public sealed class PbWriter
    {
        readonly MemoryStream _ms;
        readonly CodedOutputStream _out;

        public PbWriter()
        {
            _ms = new MemoryStream();
            _out = new CodedOutputStream(_ms);
        }

        /// <summary>int32 / enum (0 is left out).</summary>
        public PbWriter Int(int field, int value)
        {
            if (value != 0)
            {
                _out.WriteTag(field, WireFormat.WireType.Varint);
                _out.WriteInt32(value);
            }
            return this;
        }

        /// <summary>int64 (0 is left out).</summary>
        public PbWriter Long(int field, long value)
        {
            if (value != 0)
            {
                _out.WriteTag(field, WireFormat.WireType.Varint);
                _out.WriteInt64(value);
            }
            return this;
        }

        /// <summary>bool (false is left out).</summary>
        public PbWriter Bool(int field, bool value)
        {
            if (value)
            {
                _out.WriteTag(field, WireFormat.WireType.Varint);
                _out.WriteBool(true);
            }
            return this;
        }

        public PbWriter Float(int field, float value)
        {
            if (value != 0f)
            {
                _out.WriteTag(field, WireFormat.WireType.Fixed32);
                _out.WriteFloat(value);
            }
            return this;
        }

        public PbWriter Double(int field, double value)
        {
            if (value != 0.0)
            {
                _out.WriteTag(field, WireFormat.WireType.Fixed64);
                _out.WriteDouble(value);
            }
            return this;
        }

        /// <summary>string (null / "" is left out).</summary>
        public PbWriter String(int field, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                _out.WriteTag(field, WireFormat.WireType.LengthDelimited);
                _out.WriteString(value);
            }
            return this;
        }

        public PbWriter Bytes(int field, byte[] value)
        {
            if (value != null && value.Length > 0)
            {
                _out.WriteTag(field, WireFormat.WireType.LengthDelimited);
                _out.WriteBytes(ByteString.CopyFrom(value));
            }
            return this;
        }

        /// <summary>A sub message (written even when it is empty: its presence means something).</summary>
        public PbWriter Msg(int field, PbWriter sub)
        {
            if (sub != null)
            {
                _out.WriteTag(field, WireFormat.WireType.LengthDelimited);
                _out.WriteBytes(ByteString.CopyFrom(sub.ToArray()));
            }
            return this;
        }

        /// <summary>repeated int32 (packed, as proto3 does).</summary>
        public PbWriter Ints(int field, IList<int> values)
        {
            if (values != null && values.Count > 0)
            {
                MemoryStream ms = new MemoryStream();
                CodedOutputStream o = new CodedOutputStream(ms);
                for (int i = 0; i < values.Count; i++)
                {
                    o.WriteInt32(values[i]);
                }
                o.Flush();
                _out.WriteTag(field, WireFormat.WireType.LengthDelimited);
                _out.WriteBytes(ByteString.CopyFrom(ms.ToArray()));
            }
            return this;
        }

        /// <summary>repeated string (each element is written, empty ones too).</summary>
        public PbWriter Strings(int field, IList<string> values)
        {
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    _out.WriteTag(field, WireFormat.WireType.LengthDelimited);
                    _out.WriteString(values[i] ?? "");
                }
            }
            return this;
        }

        public byte[] ToArray()
        {
            _out.Flush();
            return _ms.ToArray();
        }
    }

    /// <summary>One field of a PbMsg body.</summary>
    public sealed class PbField
    {
        public int Number;
        /// <summary>0 varint, 1 fixed64, 2 length-delimited, 5 fixed32.</summary>
        public int Wire;
        /// <summary>The value of a varint / fixed field.</summary>
        public ulong Bits;
        /// <summary>The bytes of a length-delimited field.</summary>
        public byte[] Data;
    }

    /// <summary>A protobuf body read without a schema (see the file header).</summary>
    public sealed class PbMsg
    {
        readonly List<PbField> _fields = new List<PbField>();

        public static readonly PbMsg EmptyMsg = new PbMsg();

        /// <summary>Never null: a broken or empty body gives the fields read so far (a warning is logged for a broken one).</summary>
        public static PbMsg Parse(byte[] data)
        {
            PbMsg msg = new PbMsg();
            if (data == null || data.Length == 0)
            {
                return msg;
            }
            try
            {
                CodedInputStream input = new CodedInputStream(data);
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    WireFormat.WireType wt = WireFormat.GetTagWireType(tag);
                    PbField f = new PbField();
                    f.Number = WireFormat.GetTagFieldNumber(tag);
                    f.Wire = (int)wt;
                    switch (wt)
                    {
                    case WireFormat.WireType.Varint:
                        f.Bits = input.ReadUInt64();
                        break;
                    case WireFormat.WireType.Fixed64:
                        f.Bits = input.ReadFixed64();
                        break;
                    case WireFormat.WireType.Fixed32:
                        f.Bits = input.ReadFixed32();
                        break;
                    case WireFormat.WireType.LengthDelimited:
                        f.Data = input.ReadBytes().ToByteArray();
                        break;
                    default:   // groups: not used by proto3
                        input.SkipLastField();
                        continue;
                    }
                    msg._fields.Add(f);
                }
            }
            catch (InvalidProtocolBufferException e)
            {
                Debug.LogWarning("[PbMsg] broken message: " + e.Message);
            }
            return msg;
        }

        public int FieldCount
        {
            get { return _fields.Count; }
        }

        /// <summary>The fields in wire order (for dumps and unusual layouts).</summary>
        public IList<PbField> Fields
        {
            get { return _fields.AsReadOnly(); }
        }

        public bool Has(int field)
        {
            return Last(field) != null;
        }

        PbField Last(int field)
        {
            for (int i = _fields.Count - 1; i >= 0; i--)
            {
                if (_fields[i].Number == field)
                {
                    return _fields[i];
                }
            }
            return null;
        }

        public int Int(int field, int def = 0)
        {
            PbField f = Last(field);
            return f != null && f.Wire != 2 ? (int)(long)f.Bits : def;
        }

        public long Long(int field, long def = 0)
        {
            PbField f = Last(field);
            return f != null && f.Wire != 2 ? (long)f.Bits : def;
        }

        public bool Bool(int field, bool def = false)
        {
            PbField f = Last(field);
            return f != null && f.Wire != 2 ? f.Bits != 0 : def;
        }

        public float Float(int field, float def = 0f)
        {
            PbField f = Last(field);
            if (f == null || f.Wire != 5)
            {
                return def;
            }
            return BitConverter.ToSingle(BitConverter.GetBytes((uint)f.Bits), 0);
        }

        public double Double(int field, double def = 0.0)
        {
            PbField f = Last(field);
            if (f == null || f.Wire != 1)
            {
                return def;
            }
            return BitConverter.Int64BitsToDouble((long)f.Bits);
        }

        /// <summary>A string field; "" when missing.</summary>
        public string Str(int field, string def = "")
        {
            PbField f = Last(field);
            return f != null && f.Wire == 2 ? Encoding.UTF8.GetString(f.Data) : def;
        }

        public byte[] Bytes(int field)
        {
            PbField f = Last(field);
            return f != null && f.Wire == 2 ? f.Data : new byte[0];
        }

        /// <summary>A sub message; an empty PbMsg when missing (so msg.Msg(1).Int(2) is always safe).</summary>
        public PbMsg Msg(int field)
        {
            PbField f = Last(field);
            return f != null && f.Wire == 2 ? Parse(f.Data) : EmptyMsg;
        }

        /// <summary>repeated sub messages.</summary>
        public List<PbMsg> Msgs(int field)
        {
            List<PbMsg> list = new List<PbMsg>();
            for (int i = 0; i < _fields.Count; i++)
            {
                PbField f = _fields[i];
                if (f.Number == field && f.Wire == 2)
                {
                    list.Add(Parse(f.Data));
                }
            }
            return list;
        }

        /// <summary>repeated string.</summary>
        public List<string> Strs(int field)
        {
            List<string> list = new List<string>();
            for (int i = 0; i < _fields.Count; i++)
            {
                PbField f = _fields[i];
                if (f.Number == field && f.Wire == 2)
                {
                    list.Add(Encoding.UTF8.GetString(f.Data));
                }
            }
            return list;
        }

        /// <summary>repeated int32 / enum / bool, packed or one field per element.</summary>
        public List<int> Ints(int field)
        {
            List<int> list = new List<int>();
            for (int i = 0; i < _fields.Count; i++)
            {
                PbField f = _fields[i];
                if (f.Number != field)
                {
                    continue;
                }
                if (f.Wire == 2)
                {
                    try
                    {
                        CodedInputStream input = new CodedInputStream(f.Data);
                        while (!input.IsAtEnd)
                        {
                            list.Add(input.ReadInt32());
                        }
                    }
                    catch (InvalidProtocolBufferException e)
                    {
                        Debug.LogWarning("[PbMsg] broken packed field " + field + ": " + e.Message);
                    }
                }
                else
                {
                    list.Add((int)(long)f.Bits);
                }
            }
            return list;
        }

        /// <summary>The fields as text, for logs: "1:varint=5 2:bytes[12]".</summary>
        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _fields.Count; i++)
            {
                PbField f = _fields[i];
                if (i > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(f.Number).Append(':');
                if (f.Wire == 2)
                {
                    sb.Append("bytes[").Append(f.Data.Length).Append(']');
                }
                else
                {
                    sb.Append(f.Wire == 0 ? "varint=" : "fixed=").Append(f.Bits);
                }
            }
            return sb.ToString();
        }
    }
}
