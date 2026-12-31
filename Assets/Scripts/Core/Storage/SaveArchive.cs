using System;
using System.IO;
using System.Text;

namespace TheRavine.Base
{
    // One little-endian payload. The six-byte envelope distinguishes new saves from positional legacy data.
    public sealed class SaveArchive : IDisposable
    {
        public enum Kind : byte { Settings = 1, Config, World, Slot, Text, Strings, Gestures }
        public const int MaxBytes = 32 * 1024 * 1024;
        public const int HeaderBytes = 6;
        private const uint Magic = 0x565352FA;
        private const byte Version = 1;
        private const int MaxText = 1 << 20;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);
        private readonly MemoryStream _stream;
        private readonly BinaryReader _reader;
        private readonly BinaryWriter _writer;
        private readonly int _limit;
        private readonly bool _legacy;
        public bool Reading => _reader != null;

        public SaveArchive(Kind kind, byte[] input = null)
        {
            _limit = kind == Kind.Gestures ? 1 << 20 : MaxBytes;
            if (input == null)
            {
                _stream = new MemoryStream();
                _writer = new BinaryWriter(_stream);
                _writer.Write(Magic);
                _writer.Write(Version);
                _writer.Write((byte)kind);
                return;
            }

            Require(input.Length > 0 && input.Length <= _limit);
            _stream = new MemoryStream(input, false);
            _reader = new BinaryReader(_stream);
            if (input.Length >= sizeof(uint) && _reader.ReadUInt32() == Magic)
                Require(_reader.ReadByte() == Version && _reader.ReadByte() == (byte)kind);
            else
            {
                _legacy = true;
                _stream.Position = 0;
            }
        }

        public byte[] Finish()
        {
            Require(_stream.Position == _stream.Length && _stream.Length <= _limit);
            return Reading ? null : _stream.ToArray();
        }

        public void Dispose()
        {
            _reader?.Dispose();
            _writer?.Dispose();
            _stream.Dispose();
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid save format, version or field length");
        }

        private void Check(long bytes)
            => Require(bytes >= 0 && bytes <= (Reading ? _stream.Length : _limit) - _stream.Position);

        public int Members(bool missing, byte expected, int previous = -1, int older = -1)
        {
            byte n = missing ? byte.MaxValue : expected;
            Field(ref n);
            if (n == byte.MaxValue) return -1;
            Require(n == expected || n == previous || n == older || (_legacy && n < expected));
            return n;
        }

        public int Count(int count, int max, int minWidth)
        {
            Field(ref count);
            Require(count >= -1 && count <= max && minWidth > 0);
            if (count > 0) Check((long)count * minWidth);
            return count;
        }

        public void Field(ref string value, int maxChars = MaxText)
        {
            if (!Reading)
            {
                Require(value == null || value.Length <= maxChars);
                int bytes = value == null ? -1 : Utf8.GetByteCount(value);
                Check(4L + Math.Max(0, bytes));
                _writer.Write(bytes);
                if (bytes > 0) _writer.Write(Utf8.GetBytes(value));
                return;
            }

            int n = _reader.ReadInt32();
            if (n == -1) { value = null; return; }
            if (n == 0) { value = string.Empty; return; }
            // Legacy strings use positive UTF-16 code units or complemented UTF-8 bytes and a character count.
            int chars = 0;
            Encoding encoding = Utf8;
            if (_legacy && n > 0)
            {
                Require(n <= maxChars);
                n *= 2;
                encoding = Utf16;
            }
            else if (_legacy)
            {
                n = ~n;
                chars = _reader.ReadInt32();
                Require(chars <= maxChars);
            }
            Require(n > 0 && n <= 3L * maxChars);
            Check(n);
            value = encoding.GetString(_reader.ReadBytes(n));
            Require(value.Length <= maxChars && (chars <= 0 || value.Length == chars));
        }

        public void Field(ref bool value)
        {
            byte b = value ? (byte)1 : (byte)0;
            Field(ref b);
            Require(b <= 1);
            if (Reading) value = b != 0;
        }

        public void Field(ref bool? value)
        {
            bool present = value.HasValue, flag = value.GetValueOrDefault();
            Field(ref present);
            Field(ref flag);
            if (Reading) value = present ? flag : (bool?)null;
        }

        public void Field(ref byte value)
        {
            Check(sizeof(byte));
            if (Reading) value = _reader.ReadByte();
            else _writer.Write(value);
        }

        public void Field(ref int value)
        {
            Check(sizeof(int));
            if (Reading) value = _reader.ReadInt32();
            else _writer.Write(value);
        }

        public void Field(ref long value)
        {
            Check(sizeof(long));
            if (Reading) value = _reader.ReadInt64();
            else _writer.Write(value);
        }

        public void Field(ref float value)
        {
            Check(sizeof(float));
            if (Reading) value = _reader.ReadSingle();
            else _writer.Write(value);
        }

        public void Field(ref ulong value)
        {
            Check(sizeof(ulong));
            if (Reading) value = _reader.ReadUInt64();
            else _writer.Write(value);
        }

        public void Field(ref ushort value)
        {
            Check(sizeof(ushort));
            if (Reading) value = _reader.ReadUInt16();
            else _writer.Write(value);
        }
    }
}
