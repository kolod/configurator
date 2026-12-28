using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Configurator.Core.Values
{
    public enum RawValueKind { Integer, Boolean, Float, Text, Bytes }

    /// <summary>
    /// A value as the device holds it, before scaling. Immutable. Floats are kept as bits, because passing a
    /// NaN through a float variable may change it.
    /// </summary>
    public sealed class RawValue : IEquatable<RawValue>
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly long _number;
        private readonly string _text;
        private readonly byte[] _bytes;

        private RawValue(RawValueKind kind, long number, string text = null, byte[] bytes = null)
        {
            Kind = kind;
            _number = number;
            _text = text;
            _bytes = bytes;
        }

        public RawValueKind Kind { get; }
        public long Integer => Require(RawValueKind.Integer)._number;
        public bool Boolean => Require(RawValueKind.Boolean)._number != 0;
        public uint FloatBits => (uint)Require(RawValueKind.Float)._number;
        public float Float => BitConverter.ToSingle(BitConverter.GetBytes(FloatBits), 0);
        public string Text => Require(RawValueKind.Text)._text;

        public static RawValue FromInteger(long value) => new RawValue(RawValueKind.Integer, value);
        public static RawValue FromBoolean(bool value) => new RawValue(RawValueKind.Boolean, value ? 1 : 0);
        public static RawValue FromFloatBits(uint bits) => new RawValue(RawValueKind.Float, bits);

        public static RawValue FromFloat(float value) =>
            FromFloatBits(BitConverter.ToUInt32(BitConverter.GetBytes(value), 0));

        public static RawValue FromText(string value) =>
            new RawValue(RawValueKind.Text, 0, value ?? throw new ArgumentNullException(nameof(value)));

        /// <summary>Content of a text parameter that is not valid text.</summary>
        public static RawValue FromBytes(byte[] value) =>
            new RawValue(RawValueKind.Bytes, 0, null, (byte[])value.Clone());

        public byte[] GetBytes() => (byte[])Require(RawValueKind.Bytes)._bytes.Clone();

        /// <summary>Whether the value can be held by the type; the length in bytes matters only for text.</summary>
        public bool Fits(DataType type, int length)
        {
            switch (Kind)
            {
                case RawValueKind.Integer:
                    return (type.IsInteger() || type.IsBits()) && _number >= type.MinValue() && _number <= type.MaxValue();
                case RawValueKind.Boolean:
                    return type == DataType.Bool;
                case RawValueKind.Float:
                    return type == DataType.Float32;
                case RawValueKind.Text:
                    return type == DataType.Text && _text.Length <= length && IsValidText && Encoding.UTF8.GetByteCount(_text) <= length;
                default:
                    return type == DataType.Text && _bytes.Length <= length;
            }
        }

        /// <summary>False for a text with half of a surrogate pair, which has no bytes.</summary>
        internal bool IsValidText
        {
            get
            {
                try
                {
                    StrictUtf8.GetByteCount(Text);
                    return true;
                }
                catch (EncoderFallbackException)
                {
                    return false;
                }
            }
        }

        public bool Equals(RawValue other) =>
            other != null && Kind == other.Kind && _number == other._number && _text == other._text &&
            (_bytes == null || _bytes.SequenceEqual(other._bytes));

        public override bool Equals(object obj) => Equals(obj as RawValue);

        public override int GetHashCode() =>
            ((int)Kind * 397) ^ _number.GetHashCode() ^ (_text?.GetHashCode() ?? 0) ^ (_bytes?.Length ?? 0);

        public override string ToString()
        {
            switch (Kind)
            {
                case RawValueKind.Integer:
                    return _number.ToString(CultureInfo.InvariantCulture);
                case RawValueKind.Boolean:
                    return _number != 0 ? "true" : "false";
                case RawValueKind.Float:
                    return Float.ToString("G9", CultureInfo.InvariantCulture);
                case RawValueKind.Text:
                    return _text;
                default:
                    return BitConverter.ToString(_bytes);
            }
        }

        private RawValue Require(RawValueKind kind) =>
            Kind == kind ? this : throw new InvalidOperationException($"The value is {Kind}, not {kind}.");
    }
}
