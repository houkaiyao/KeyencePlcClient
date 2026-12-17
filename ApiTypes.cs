using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: InternalsVisibleTo("KeyencePlcClient.Tests")]

namespace Keyence.Kv
{
    /// <summary>Data type codes returned by the V3.03 Blocks API.</summary>
    public enum KeyenceDataType : byte
    {
        /// <summary>Bit value.</summary>
        Bool = 0,
        /// <summary>Unsigned 16-bit integer.</summary>
        UInt = 1,
        /// <summary>Unsigned 32-bit integer.</summary>
        UDInt = 2,
        /// <summary>Signed 16-bit integer.</summary>
        Int = 3,
        /// <summary>Signed 32-bit integer.</summary>
        DInt = 4,
        /// <summary>32-bit floating point.</summary>
        Real = 5,
        /// <summary>64-bit floating point.</summary>
        LReal = 6,
        /// <summary>PLC string.</summary>
        String = 7,
        /// <summary>Timer, available as raw data.</summary>
        Timer = 8,
        /// <summary>Counter, available as raw data.</summary>
        Counter = 9,
        /// <summary>Structure, available as raw data.</summary>
        Struct = 10,
        /// <summary>Time, available as raw data.</summary>
        Time = 11
    }

    /// <summary>Metadata for a variable resolved on the connected PLC.</summary>
    public sealed class KeyenceVariableInfo
    {
        internal KeyenceVariableInfo(string name, KeyenceDataType type, int count, int bytes, int stringSize)
        {
            Name = name;
            DataType = type;
            ElementCount = count;
            ByteSize = bytes;
            StringCapacity = stringSize;
        }

        /// <summary>Requested PLC variable name.</summary>
        public string Name { get; private set; }
        /// <summary>PLC element type or structure type code.</summary>
        public KeyenceDataType DataType { get; private set; }
        /// <summary>Total element count. A scalar and a one-element array both report one.</summary>
        public int ElementCount { get; private set; }
        /// <summary>Required raw buffer length in bytes.</summary>
        public int ByteSize { get; private set; }
        /// <summary>Declared string capacity reported by the SDK. Zero for other types.</summary>
        public int StringCapacity { get; private set; }
    }

    /// <summary>A failure reported while accessing a PLC or loading the SDK.</summary>
    public class KeyenceCommunicationException : Exception
    {
        internal KeyenceCommunicationException(string message, string operation, string variableName,
            string address, int port, int? nativeErrorCode, bool writeOutcomeUnknown, Exception inner)
            : base(message, inner)
        {
            Operation = operation;
            VariableName = variableName;
            PeerAddress = address;
            Port = port;
            NativeErrorCode = nativeErrorCode;
            WriteOutcomeUnknown = writeOutcomeUnknown;
        }

        /// <summary>Stage that reported the failure.</summary>
        public string Operation { get; private set; }
        /// <summary>Variable name when the failure applies to one variable.</summary>
        public string VariableName { get; private set; }
        /// <summary>PLC address at the time of failure.</summary>
        public string PeerAddress { get; private set; }
        /// <summary>PLC TCP port at the time of failure.</summary>
        public int Port { get; private set; }
        /// <summary>Original SDK error code when one was returned.</summary>
        public int? NativeErrorCode { get; private set; }
        /// <summary>The write was submitted and its outcome could not be confirmed.</summary>
        public bool WriteOutcomeUnknown { get; private set; }
    }

    /// <summary>A batch completed with one or more variable errors.</summary>
    public sealed class KeyenceBatchReadException : KeyenceCommunicationException
    {
        internal KeyenceBatchReadException(Hashtable values, Dictionary<string, Exception> errors,
            string address, int port, int? code)
            : base(string.Format("Batch read returned {0} value(s) and {1} error(s).", values.Count, errors.Count),
                "ReadVariableMultiple", null, address, port, code, false, null)
        {
            Values = values;
            Errors = errors;
        }

        /// <summary>Successfully read values keyed by PLC variable name.</summary>
        public Hashtable Values { get; private set; }
        /// <summary>Errors keyed by failed PLC variable name.</summary>
        public IDictionary<string, Exception> Errors { get; private set; }
    }
}
