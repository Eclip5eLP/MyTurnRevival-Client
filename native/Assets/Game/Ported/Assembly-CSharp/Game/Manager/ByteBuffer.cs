// Ported from the 2.1 arm64 build (Game.Manager.ByteBuffer, tolua's ByteBuffer as modified by the game). All methods
// ported. Differences from stock tolua kept as in the binary: WriteString writes a uint length, ReadString/ReadBytes
// read a uint length (WriteBytes writes an int), ReadBuffer wraps the whole stream (stream.ToArray()).
using System;
using System.IO;
using System.Text;

namespace Game.Manager
{
	public class ByteBuffer
	{
		private MemoryStream stream;

		private BinaryWriter writer;

		private BinaryReader reader;

		public ByteBuffer()
		{
			stream = new MemoryStream();
			writer = new BinaryWriter(stream);
		}

		public ByteBuffer(byte[] data)
		{
			if (data != null)
			{
				stream = new MemoryStream(data);
				reader = new BinaryReader(stream);
			}
			else
			{
				stream = new MemoryStream();
				writer = new BinaryWriter(stream);
			}
		}

		public void Close()
		{
			if (writer != null)
			{
				writer.Close();
			}
			if (reader != null)
			{
				reader.Close();
			}
			stream.Close();
			writer = null;
			reader = null;
			stream = null;
		}

		public void WriteByte(byte v)
		{
			writer.Write(v);
		}

		public void WriteInt16(short v)
		{
			writer.Write(v);
		}

		public void WriteUInt16(ushort v)
		{
			writer.Write(v);
		}

		public void WriteInt32(int v)
		{
			writer.Write(v);
		}

		public void WriteUInt32(uint v)
		{
			writer.Write(v);
		}

		public void WriteInt64(long v)
		{
			writer.Write(v);
		}

		public void WriteUInt64(ulong v)
		{
			writer.Write(v);
		}

		public void WriteFloat(float v)
		{
			byte[] bytes = BitConverter.GetBytes(v);
			Array.Reverse(bytes);
			writer.Write(BitConverter.ToSingle(bytes, 0));
		}

		public void WriteDouble(double v)
		{
			byte[] bytes = BitConverter.GetBytes(v);
			Array.Reverse(bytes);
			writer.Write(BitConverter.ToDouble(bytes, 0));
		}

		public void WriteString(string v)
		{
			byte[] bytes = Encoding.UTF8.GetBytes(v);
			writer.Write((uint)bytes.Length);
			writer.Write(bytes);
		}

		public void WriteBytes(byte[] v)
		{
			writer.Write(v.Length);
			writer.Write(v);
		}

		public void WriteRawBytes(byte[] v)
		{
			writer.Write(v);
		}

		public byte ReadByte()
		{
			return reader.ReadByte();
		}

		public short ReadInt16()
		{
			return reader.ReadInt16();
		}

		public ushort ReadUInt16()
		{
			return reader.ReadUInt16();
		}

		public int ReadInt32()
		{
			return reader.ReadInt32();
		}

		public uint ReadUInt32()
		{
			return reader.ReadUInt32();
		}

		public long ReadInt64()
		{
			return reader.ReadInt64();
		}

		public ulong ReadUInt64()
		{
			return reader.ReadUInt64();
		}

		public float ReadFloat()
		{
			byte[] bytes = BitConverter.GetBytes(reader.ReadSingle());
			Array.Reverse(bytes);
			return BitConverter.ToSingle(bytes, 0);
		}

		public double ReadDouble()
		{
			byte[] bytes = BitConverter.GetBytes(reader.ReadDouble());
			Array.Reverse(bytes);
			return BitConverter.ToDouble(bytes, 0);
		}

		public string ReadString()
		{
			int len = (int)reader.ReadUInt32();
			byte[] buffer = new byte[len];
			buffer = reader.ReadBytes(len);
			return Encoding.UTF8.GetString(buffer);
		}

		public byte[] ReadBytes()
		{
			int count = (int)reader.ReadUInt32();
			return reader.ReadBytes(count);
		}

		public byte[] ToBytes()
		{
			if (writer != null)
			{
				writer.Flush();
			}
			return stream.ToArray();
		}

		public void Flush()
		{
			writer.Flush();
		}
	}
}
