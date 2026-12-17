using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Keyence.Kv
{
    /// <summary>Reads and writes named KV-X variables over a V3.03 HostLink TCP connection.</summary>
    public sealed class KeyencePlcClient : IDisposable
    {
        private const int ResolveFailed = 10;
        private const int ResolutionRequired = 27;
        private const int BlocksChanged = 28;
        private const int SkippedBlocks = 31;
        private readonly object gate = new object();
        private readonly IHostLink native;
        private string peerAddress = string.Empty;
        private int port = 8500;
        private int receiveTimeLimit = 3000;
        private Encoding plcEncoding = ValueCodec.StrictEncoding(Encoding.GetEncoding(936));
        private HostLinkHandle socket;
        private PreparedGroup readGroup;
        private bool disposed;

        /// <summary>Creates a client using the app-local, matching-architecture V3.03 DLL.</summary>
        public KeyencePlcClient() : this(HostLinkNative.Instance) { }

        internal KeyencePlcClient(IHostLink native)
        {
            this.native = native;
        }

        /// <summary>PLC IPv4 address. Set while disconnected.</summary>
        public string PeerAddress
        {
            get { lock (gate) { return peerAddress; } }
            set
            {
                lock (gate)
                {
                    RequireDisconnected();
                    IPAddress address;
                    if (string.IsNullOrWhiteSpace(value) || !IPAddress.TryParse(value.Trim(), out address)
                        || address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != value.Trim())
                        throw new ArgumentException("An IPv4 address in dotted-decimal notation is required.", "value");
                    peerAddress = address.ToString();
                }
            }
        }

        /// <summary>PLC TCP port. Default 8500. Set while disconnected.</summary>
        public int Port
        {
            get { lock (gate) { return port; } }
            set
            {
                lock (gate)
                {
                    RequireDisconnected();
                    if (value < 1 || value > ushort.MaxValue)
                        throw new ArgumentOutOfRangeException("value", "TCP port must be between 1 and 65535.");
                    port = value;
                }
            }
        }

        /// <summary>Native connection and I/O timeout in milliseconds. Default 3000.</summary>
        public int ReceiveTimeLimit
        {
            get { lock (gate) { return receiveTimeLimit; } }
            set
            {
                lock (gate)
                {
                    RequireDisconnected();
                    if (value < 1)
                        throw new ArgumentOutOfRangeException("value", "The timeout must be positive.");
                    receiveTimeLimit = value;
                }
            }
        }

        /// <summary>PLC project string encoding. Default Windows code page 936.</summary>
        public Encoding PlcEncoding
        {
            get { lock (gate) { return (Encoding)plcEncoding.Clone(); } }
            set
            {
                if (value == null)
                    throw new ArgumentNullException("value");
                lock (gate)
                {
                    RequireDisconnected();
                    plcEncoding = ValueCodec.StrictEncoding(value);
                }
            }
        }

        /// <summary>Set true to connect or false to disconnect.</summary>
        public bool Active
        {
            get { return IsConnected; }
            set
            {
                lock (gate)
                {
                    ThrowIfDisposed();
                    if (value)
                    {
                        if (socket == null)
                            OpenConnection();
                    }
                    else
                    {
                        CloseConnection();
                    }
                }
            }
        }

        /// <summary>Last known connection state. Reading this property does not contact the PLC.</summary>
        public bool IsConnected { get { lock (gate) { return socket != null; } } }

        /// <summary>Reads a named PLC variable as a CLR value, typed array, or raw structure bytes.</summary>
        public object ReadVariable(string name)
        {
            return ReadOne(name, ReadKind.Typed);
        }

        /// <summary>Reads primitive array data in PLC order, retaining an array for one element.</summary>
        public Array ReadArray(string name)
        {
            return (Array)ReadOne(name, ReadKind.Array);
        }

        /// <summary>Reads multiple variables in one Blocks read and retains partial results in a batch exception.</summary>
        public Hashtable ReadVariableMultiple(string[] names)
        {
            lock (gate)
            {
                RequireConnection();
                string[] requested = NormalizeNames(names);
                if (requested.Length == 0)
                    return new Hashtable(StringComparer.Ordinal);
                var result = ReadCore(requested, ReadKind.Typed);
                if (result.Errors.Count != 0)
                    throw new KeyenceBatchReadException(result.Values, result.Errors, peerAddress, port, result.NativeCode);
                return result.Values;
            }
        }

        /// <summary>Queries the PLC for the variable's type, element count, and buffer size.</summary>
        public KeyenceVariableInfo GetVariableInfo(string name)
        {
            ValidateName(name);
            lock (gate)
            {
                RequireConnection();
                using (PreparedGroup group = Prepare(new[] { name }))
                    return RequirePoint(group.Points[0]).Info;
            }
        }

        /// <summary>Validates and writes a scalar, a one-dimensional array, or a raw structure payload.</summary>
        public void WriteVariable(string name, object value)
        {
            if (value == null)
                throw new ArgumentNullException("value");
            WriteCore(name, delegate(KeyenceVariableInfo info) { return ValueCodec.Encode(info, value, plcEncoding); });
        }

        /// <summary>Reads the exact native bytes returned for a named variable.</summary>
        public byte[] ReadRawData(string name)
        {
            return (byte[])ReadOne(name, ReadKind.Raw);
        }

        /// <summary>Writes raw PLC bytes after checking the resolved buffer size.</summary>
        public void WriteRawData(string name, byte[] data)
        {
            if (data == null)
                throw new ArgumentNullException("data");
            WriteCore(name, delegate(KeyenceVariableInfo info)
            {
                ValueCodec.CheckLength(info, data);
                return (byte[])data.Clone();
            });
        }

        /// <summary>Releases the connection and cached Blocks. Safe to call again.</summary>
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                CloseConnection();
            }
        }

        private void OpenConnection()
        {
            if (peerAddress.Length == 0)
                throw new InvalidOperationException("Set PeerAddress before connecting.");

            try
            {
                Check("KHLInit", null, native.Initialize());
                var handle = new HostLinkHandle(native.CreateSocket(), native.DestroySocket);
                try
                {
                    if (handle.IsInvalid)
                        throw Error("KHLCreateSockHandle", null, null, "Could not create a TCP socket.", null);
                    Check("KHLConnect", null, native.Connect(handle.Value, peerAddress, (ushort)port, (uint)receiveTimeLimit));
                    socket = handle;
                    handle = null;
                }
                finally
                {
                    if (handle != null)
                        handle.Dispose();
                }
            }
            catch (BadImageFormatException ex)
            {
                throw Error("LoadNative", null, null, "KvHostLinkBase.dll must match the " +
                    (IntPtr.Size == 8 ? "x64" : "x86") + " process architecture.", ex);
            }
            catch (DllNotFoundException ex)
            {
                string detail = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KvHostLinkBase.dll"))
                    ? "Check the matching Microsoft Visual C++ v14 runtime and native DLL dependencies."
                    : "Place the matching V3.03 KvHostLinkBase.dll next to the application EXE.";
                throw Error("LoadNative", null, null, detail, ex);
            }
            catch (EntryPointNotFoundException ex)
            {
                throw Error("LoadNative", null, null, "Use the V3.03 KvHostLinkBase.dll supplied with this package.", ex);
            }
        }

        private void CloseConnection()
        {
            ClearReadGroup();
            HostLinkHandle handle = socket;
            socket = null;
            if (handle == null)
                return;
            try
            {
                native.Disconnect(handle.Value);
            }
            finally
            {
                handle.Dispose();
            }
        }

        private void ClearReadGroup()
        {
            PreparedGroup group = readGroup;
            readGroup = null;
            if (group != null)
                group.Dispose();
        }

        private PreparedGroup Prepare(string[] names)
        {
            var group = new PreparedGroup(new HostLinkHandle(native.CreateBlocks(), native.DestroyBlocks), names);
            try
            {
                if (group.Handle.IsInvalid)
                    throw Error("KHLCreateBlocksHandle", null, null, "Could not create a Blocks group.", null);
                bool added = false;
                foreach (Point point in group.Points)
                {
                    int code = native.AddVariable(group.Handle.Value, point.Id, point.Name);
                    if (code == 0)
                        added = true;
                    else
                    {
                        if (IsTransportFailure(code))
                            Check("KHLAddBlockOfVariableWithId", point.Name, code);
                        point.Error = NativeError("KHLAddBlockOfVariableWithId", point.Name, code, false);
                    }
                }
                if (added)
                {
                    int code = native.Resolve(socket.Value, group.Handle.Value);
                    if (code != SkippedBlocks)
                        Check("KHLResolveWholeBlocks", names.Length == 1 ? names[0] : null, code);
                    group.ResolveCode = code;
                    foreach (Point point in group.Points)
                    {
                        if (point.Error == null)
                            LoadInfo(group.Handle.Value, point);
                    }
                }
                return group;
            }
            catch
            {
                group.Dispose();
                throw;
            }
        }

        private void LoadInfo(IntPtr blocks, Point point)
        {
            uint bytes = native.GetByteSize(blocks, point.Id);
            if (bytes == 0)
            {
                point.Error = NativeError("KHLResolveWholeBlocks", point.Name, ResolveFailed, false);
                return;
            }
            uint count = native.GetElementCount(blocks, point.Id);
            uint stringSize = native.GetStringSize(blocks, point.Id);
            if (bytes > int.MaxValue || count == 0 || count > int.MaxValue || stringSize > int.MaxValue)
            {
                point.Error = Error("GetVariableInfo", point.Name, null, "The PLC returned invalid variable metadata.", null);
                return;
            }
            point.Info = new KeyenceVariableInfo(point.Name, native.GetDataType(blocks, point.Id),
                (int)count, (int)bytes, (int)stringSize);
        }

        private object ReadOne(string name, ReadKind kind)
        {
            ValidateName(name);
            lock (gate)
            {
                RequireConnection();
                ReadResult result = ReadCore(new[] { name }, kind);
                Exception error;
                if (result.Errors.TryGetValue(name, out error))
                    throw error;
                return result.Values[name];
            }
        }

        private ReadResult ReadCore(string[] names, ReadKind kind)
        {
            try
            {
                return ReadPrepared(names, kind);
            }
            catch (KeyenceCommunicationException ex)
            {
                if (ex.NativeErrorCode != ResolutionRequired && ex.NativeErrorCode != BlocksChanged)
                    throw;
                ClearReadGroup();
                try
                {
                    return ReadPrepared(names, kind);
                }
                catch
                {
                    ClearReadGroup();
                    throw;
                }
            }
            finally
            {
                // A later request must be able to resolve any previously missing names.
                if (readGroup != null && readGroup.ResolveCode != 0)
                    ClearReadGroup();
            }
        }

        private ReadResult ReadPrepared(string[] names, ReadKind kind)
        {
            if (readGroup == null || !readGroup.Matches(names))
            {
                ClearReadGroup();
                readGroup = Prepare(names);
            }
            PreparedGroup group = readGroup;
            var result = new ReadResult();
            bool anyResolved = false;
            foreach (Point point in group.Points)
            {
                if (point.Error != null)
                {
                    result.Errors.Add(point.Name, point.Error);
                    if (!result.NativeCode.HasValue)
                        result.NativeCode = point.Error.NativeErrorCode;
                }
                else
                {
                    anyResolved = true;
                }
            }
            if (!anyResolved)
                return result;

            Check("KHLReadWholeBlocks", names.Length == 1 ? names[0] : null, native.Read(socket.Value, group.Handle.Value));
            foreach (Point point in group.Points)
            {
                if (point.Error != null)
                    continue;
                byte[] bytes = new byte[point.Info.ByteSize];
                int code = native.GetData(group.Handle.Value, point.Id, bytes);
                if (code != 0)
                {
                    if (IsTransportFailure(code) || code == ResolutionRequired || code == BlocksChanged)
                        Check("KHLGetBlockDataById", point.Name, code);
                    result.Errors.Add(point.Name, NativeError("KHLGetBlockDataById", point.Name, code, false));
                    if (!result.NativeCode.HasValue)
                        result.NativeCode = code;
                    continue;
                }
                try
                {
                    result.Values.Add(point.Name, kind == ReadKind.Raw ? (object)bytes :
                        ValueCodec.Decode(point.Info, bytes, plcEncoding, kind == ReadKind.Array));
                }
                catch (NotSupportedException ex)
                {
                    result.Errors.Add(point.Name, Error("Decode", point.Name, null, ex.Message, ex));
                }
                catch (DecoderFallbackException ex)
                {
                    result.Errors.Add(point.Name, Error("Decode", point.Name, null, ex.Message, ex));
                }
                catch (InvalidOperationException ex)
                {
                    result.Errors.Add(point.Name, Error("Decode", point.Name, null, ex.Message, ex));
                }
            }
            if (result.Errors.Count != 0 && group.ResolveCode != 0)
                result.NativeCode = group.ResolveCode;
            return result;
        }

        private void WriteCore(string name, Func<KeyenceVariableInfo, byte[]> getData)
        {
            ValidateName(name);
            lock (gate)
            {
                RequireConnection();
                using (PreparedGroup group = Prepare(new[] { name }))
                {
                    Point point = RequirePoint(group.Points[0]);
                    byte[] data = getData(point.Info);
                    Check("KHLSetBlockDataById", name, native.SetData(group.Handle.Value, point.Id, data));
                    int code = native.Write(socket.Value, group.Handle.Value);
                    if (code != 0)
                    {
                        bool uncertain = IsTransportFailure(code) && !(code >= 1000 && code < 10000);
                        KeyenceCommunicationException error = NativeError("KHLWriteWholeBlocks", name, code, uncertain);
                        InvalidateOnFailure(code);
                        throw error;
                    }
                }
            }
        }

        private static Point RequirePoint(Point point)
        {
            if (point.Error != null)
                throw point.Error;
            return point;
        }

        private static void ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOf('\0') >= 0)
                throw new ArgumentException("A valid PLC variable name is required.", "name");
        }

        private static string[] NormalizeNames(string[] names)
        {
            if (names == null)
                throw new ArgumentNullException("names");
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>();
            foreach (string name in names)
            {
                ValidateName(name);
                if (unique.Add(name))
                    result.Add(name);
            }
            return result.ToArray();
        }

        private void RequireDisconnected()
        {
            ThrowIfDisposed();
            if (socket != null)
                throw new InvalidOperationException("Disconnect before changing connection settings.");
        }

        private void RequireConnection()
        {
            ThrowIfDisposed();
            if (socket == null)
                throw new InvalidOperationException("Connect the PLC by setting Active to true.");
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
                throw new ObjectDisposedException("KeyencePlcClient");
        }

        private void Check(string stage, string name, int code)
        {
            if (code == 0)
                return;
            KeyenceCommunicationException error = NativeError(stage, name, code, false);
            InvalidateOnFailure(code);
            throw error;
        }

        private void InvalidateOnFailure(int code)
        {
            if (code >= 10000)
                native.RequireInitialization();
            if (IsTransportFailure(code))
                CloseConnection();
        }

        private static bool IsTransportFailure(int code)
        {
            return code == 3 || code == 5 || code == 11 || code == 20 || code == 21 || code == 23 || code >= 1000;
        }

        private KeyenceCommunicationException NativeError(string stage, string name, int code, bool uncertain)
        {
            string reason;
            switch (code)
            {
                case 3: reason = "Connection timed out."; break;
                case 5:
                case 21: reason = "The PLC connection is closed."; break;
                case 10: reason = "The PLC variable name or member path could not be resolved."; break;
                case 11: reason = "Variable resolution timed out."; break;
                case 12:
                case 13: reason = "The array index or dimension is invalid."; break;
                case 16:
                case 17: reason = "The PLC does not support the requested variable access."; break;
                case 20: reason = "The PLC response timed out."; break;
                case 23: reason = "Receiving the PLC response failed."; break;
                case 27:
                case 28: reason = "The Blocks definition needs to be resolved again."; break;
                case 31: reason = "One or more variables could not be resolved."; break;
                default: reason = "The HostLink SDK reported a failure."; break;
            }
            if (uncertain)
                reason += " Write outcome is unknown; read the target back before retrying.";
            return Error(stage, name, code, reason, null, uncertain);
        }

        private KeyenceCommunicationException Error(string stage, string name, int? code, string reason,
            Exception inner, bool uncertain = false)
        {
            string target = name == null ? string.Empty : " [" + name + "]";
            string sdk = code.HasValue ? " (KHL " + code.Value.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty;
            return new KeyenceCommunicationException(stage + target + sdk + ": " + reason, stage, name,
                peerAddress, port, code, uncertain, inner);
        }

        private enum ReadKind { Typed, Array, Raw }

        private sealed class ReadResult
        {
            internal readonly Hashtable Values = new Hashtable(StringComparer.Ordinal);
            internal readonly Dictionary<string, Exception> Errors = new Dictionary<string, Exception>(StringComparer.Ordinal);
            internal int? NativeCode;
        }

        private sealed class Point
        {
            internal readonly string Id;
            internal readonly string Name;
            internal KeyenceVariableInfo Info;
            internal KeyenceCommunicationException Error;

            internal Point(string name, int index)
            {
                Name = name;
                Id = "v" + index.ToString(CultureInfo.InvariantCulture);
            }
        }

        private sealed class PreparedGroup : IDisposable
        {
            internal readonly HostLinkHandle Handle;
            internal readonly Point[] Points;
            internal int ResolveCode;

            internal PreparedGroup(HostLinkHandle handle, string[] names)
            {
                Handle = handle;
                Points = new Point[names.Length];
                for (int i = 0; i < names.Length; ++i)
                    Points[i] = new Point(names[i], i);
            }

            internal bool Matches(string[] names)
            {
                if (names.Length != Points.Length)
                    return false;
                for (int i = 0; i < names.Length; ++i)
                {
                    if (!string.Equals(Points[i].Name, names[i], StringComparison.Ordinal))
                        return false;
                }
                return true;
            }

            public void Dispose() { Handle.Dispose(); }
        }
    }
}
