using System;
using System.Globalization;
using System.Text;

namespace Keyence.Kv
{
    internal static class ValueCodec
    {
        internal static Encoding StrictEncoding(Encoding encoding)
        {
            Encoding copy = (Encoding)encoding.Clone();
            copy.EncoderFallback = EncoderFallback.ExceptionFallback;
            copy.DecoderFallback = DecoderFallback.ExceptionFallback;
            return copy;
        }

        internal static object Decode(KeyenceVariableInfo info, byte[] data, Encoding encoding, bool forceArray)
        {
            CheckLength(info, data);
            if (info.DataType == KeyenceDataType.Struct && !forceArray)
                return data;

            if (info.DataType == KeyenceDataType.String)
            {
                CheckString(info);
                byte[] text = (byte[])data.Clone();
                SwapWordBytes(text);
                int limit = Math.Min(info.StringCapacity, text.Length);
                int end = Array.IndexOf(text, (byte)0, 0, limit);
                string value = encoding.GetString(text, 0, end < 0 ? limit : end);
                if (forceArray)
                    return new[] { value };
                return value;
            }

            Type elementType = ElementType(info.DataType);
            CheckLayout(info, elementType);
            Array values = Array.CreateInstance(elementType, info.ElementCount);
            if (elementType == typeof(bool))
            {
                bool[] bits = (bool[])values;
                for (int i = 0; i < bits.Length; ++i)
                    bits[i] = (data[i / 8] & (1 << (i % 8))) != 0;
            }
            else
            {
                Buffer.BlockCopy(data, 0, values, 0, Buffer.ByteLength(values));
            }

            return forceArray || values.Length != 1 ? (object)values : values.GetValue(0);
        }

        internal static byte[] Encode(KeyenceVariableInfo info, object value, Encoding encoding)
        {
            if (value == null)
                throw new ArgumentNullException("value");
            if (info.DataType == KeyenceDataType.Struct)
            {
                byte[] raw = value as byte[];
                if (raw == null)
                    throw new ArgumentException("Whole structures require a byte[] payload.", "value");
                CheckLength(info, raw);
                return (byte[])raw.Clone();
            }

            byte[] data = new byte[info.ByteSize];
            if (info.DataType == KeyenceDataType.String)
            {
                CheckString(info);
                string text = value as string;
                if (text == null || text.IndexOf('\0') >= 0)
                    throw new ArgumentException("STRING requires a string without embedded NUL.", "value");
                byte[] encoded = encoding.GetBytes(text);
                if (encoded.Length > Math.Min(info.StringCapacity, data.Length))
                    throw new ArgumentException("The encoded STRING exceeds the PLC capacity.", "value");
                Buffer.BlockCopy(encoded, 0, data, 0, encoded.Length);
                SwapWordBytes(data);
                return data;
            }

            Type elementType = ElementType(info.DataType);
            CheckLayout(info, elementType);
            Array input = value as Array;
            if (input == null ? info.ElementCount != 1 : input.Rank != 1 || input.Length != info.ElementCount)
                throw new ArgumentException("The value must match the PLC element count and have one dimension.", "value");

            Array converted = Array.CreateInstance(elementType, info.ElementCount);
            for (int i = 0; i < info.ElementCount; ++i)
            {
                object element = input == null ? value : input.GetValue(input.GetLowerBound(0) + i);
                converted.SetValue(ConvertElement(element, info.DataType), i);
            }

            if (elementType == typeof(bool))
            {
                bool[] bits = (bool[])converted;
                for (int i = 0; i < bits.Length; ++i)
                {
                    if (bits[i])
                        data[i / 8] |= (byte)(1 << (i % 8));
                }
            }
            else
            {
                Buffer.BlockCopy(converted, 0, data, 0, Buffer.ByteLength(converted));
            }
            return data;
        }

        internal static void CheckLength(KeyenceVariableInfo info, byte[] buffer)
        {
            if (buffer.Length != info.ByteSize)
                throw new ArgumentException("The raw buffer must have exactly " + info.ByteSize + " bytes.", "buffer");
        }

        private static Type ElementType(KeyenceDataType type)
        {
            switch (type)
            {
                case KeyenceDataType.Bool: return typeof(bool);
                case KeyenceDataType.Int: return typeof(short);
                case KeyenceDataType.UInt: return typeof(ushort);
                case KeyenceDataType.DInt: return typeof(int);
                case KeyenceDataType.UDInt: return typeof(uint);
                case KeyenceDataType.Real: return typeof(float);
                case KeyenceDataType.LReal: return typeof(double);
                default: throw new NotSupportedException("Typed conversion is unavailable for PLC type " + type + ".");
            }
        }

        private static void CheckLayout(KeyenceVariableInfo info, Type elementType)
        {
            int width = elementType == typeof(double) ? 8 :
                elementType == typeof(short) || elementType == typeof(ushort) ? 2 : 4;
            long required = elementType == typeof(bool)
                ? (info.ElementCount + 7L) / 8 : (long)info.ElementCount * width;
            if (info.ElementCount <= 0 || (elementType == typeof(bool) ? required > info.ByteSize : required != info.ByteSize))
                throw new InvalidOperationException("PLC element count and raw buffer length disagree for " + info.Name + ".");
        }

        private static void CheckString(KeyenceVariableInfo info)
        {
            if (info.ElementCount != 1 || info.StringCapacity <= 0)
                throw new NotSupportedException("Typed STRING conversion requires one STRING of known capacity.");
        }

        private static void SwapWordBytes(byte[] data)
        {
            for (int i = 0; i + 1 < data.Length; i += 2)
            {
                byte low = data[i];
                data[i] = data[i + 1];
                data[i + 1] = low;
            }
        }

        private static object ConvertElement(object value, KeyenceDataType type)
        {
            if (type == KeyenceDataType.Bool)
            {
                if (!(value is bool))
                    throw new ArgumentException("BOOL requires a Boolean value.", "value");
                return value;
            }

            TypeCode code = value == null ? TypeCode.Empty : Type.GetTypeCode(value.GetType());
            if ((int)code < (int)TypeCode.SByte || (int)code > (int)TypeCode.Decimal || value.GetType().IsEnum)
                throw new ArgumentException("The PLC numeric type requires a CLR number.", "value");
            if (type == KeyenceDataType.Real || type == KeyenceDataType.LReal)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (type == KeyenceDataType.LReal)
                    return number;
                float real = (float)number;
                if (float.IsInfinity(real) && !double.IsInfinity(number))
                    throw new OverflowException("The value exceeds the PLC REAL range.");
                return real;
            }

            if (code == TypeCode.Single || code == TypeCode.Double)
            {
                double floating = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(floating) || double.IsInfinity(floating) || floating != Math.Truncate(floating))
                    throw new ArgumentException("A PLC integer requires a finite whole number.", "value");
            }
            decimal whole = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            if (whole != decimal.Truncate(whole))
                throw new ArgumentException("A PLC integer requires a whole number.", "value");
            switch (type)
            {
                case KeyenceDataType.Int: return checked((short)whole);
                case KeyenceDataType.UInt: return checked((ushort)whole);
                case KeyenceDataType.DInt: return checked((int)whole);
                case KeyenceDataType.UDInt: return checked((uint)whole);
                default: throw new NotSupportedException("Typed writing is unavailable for PLC type " + type + ".");
            }
        }
    }
}
