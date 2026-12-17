using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Keyence.Kv
{
    internal interface IHostLink
    {
        int Initialize();
        void RequireInitialization();
        IntPtr CreateSocket();
        int DestroySocket(IntPtr socket);
        int Connect(IntPtr socket, string address, ushort port, uint timeout);
        int Disconnect(IntPtr socket);
        IntPtr CreateBlocks();
        int DestroyBlocks(IntPtr blocks);
        int AddVariable(IntPtr blocks, string id, string name);
        int Resolve(IntPtr socket, IntPtr blocks);
        int Read(IntPtr socket, IntPtr blocks);
        int Write(IntPtr socket, IntPtr blocks);
        KeyenceDataType GetDataType(IntPtr blocks, string id);
        uint GetElementCount(IntPtr blocks, string id);
        uint GetStringSize(IntPtr blocks, string id);
        uint GetByteSize(IntPtr blocks, string id);
        int GetData(IntPtr blocks, string id, byte[] buffer);
        int SetData(IntPtr blocks, string id, byte[] buffer);
    }

    internal sealed class HostLinkHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly Func<IntPtr, int> release;

        internal HostLinkHandle(IntPtr value, Func<IntPtr, int> release) : base(true)
        {
            this.release = release;
            SetHandle(value);
        }

        internal IntPtr Value { get { return DangerousGetHandle(); } }

        protected override bool ReleaseHandle()
        {
            return release(handle) == 0;
        }
    }

    internal sealed class HostLinkNative : IHostLink
    {
        internal static readonly HostLinkNative Instance = new HostLinkNative();
        private const string Dll = "KvHostLinkBase.dll";
        private const CallingConvention Call = CallingConvention.StdCall;
        private readonly object initializationLock = new object();
        private bool initialized;

        private HostLinkNative() { }

        public int Initialize()
        {
            lock (initializationLock)
            {
                if (initialized)
                    return 0;
                int error = KHLInit();
                initialized = error == 0;
                return error;
            }
        }

        public void RequireInitialization()
        {
            lock (initializationLock)
                initialized = false;
        }

        public IntPtr CreateSocket() { return KHLCreateSockHandle(0); }
        public int DestroySocket(IntPtr socket) { return KHLDestroySockHandle(socket); }
        public int Connect(IntPtr socket, string address, ushort port, uint timeout)
        {
            return KHLConnect(address, port, timeout, socket);
        }
        public int Disconnect(IntPtr socket) { return KHLDisconnect(socket); }
        public IntPtr CreateBlocks() { return KHLCreateBlocksHandle(); }
        public int DestroyBlocks(IntPtr blocks) { return KHLDestroyBlocksHandle(blocks); }
        public int AddVariable(IntPtr blocks, string id, string name)
        {
            return KHLAddBlockOfVariableWithId(blocks, id, name);
        }
        public int Resolve(IntPtr socket, IntPtr blocks) { return KHLResolveWholeBlocks(socket, blocks); }
        public int Read(IntPtr socket, IntPtr blocks) { return KHLReadWholeBlocks(socket, blocks); }
        public int Write(IntPtr socket, IntPtr blocks) { return KHLWriteWholeBlocks(socket, blocks); }
        public KeyenceDataType GetDataType(IntPtr blocks, string id)
        {
            return KHLGetBlockDataTypeById(blocks, id);
        }
        public uint GetElementCount(IntPtr blocks, string id) { return KHLGetBlockArrayLengthById(blocks, id); }
        public uint GetStringSize(IntPtr blocks, string id) { return KHLGetBlockStringSizeById(blocks, id); }
        public uint GetByteSize(IntPtr blocks, string id) { return KHLGetBlockByteSizeById(blocks, id); }
        public int GetData(IntPtr blocks, string id, byte[] buffer)
        {
            return KHLGetBlockDataById(blocks, id, buffer, (uint)buffer.Length);
        }
        public int SetData(IntPtr blocks, string id, byte[] buffer)
        {
            return KHLSetBlockDataById(blocks, id, buffer, (uint)buffer.Length);
        }

        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLInit();
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern IntPtr KHLCreateSockHandle(byte socketType);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLDestroySockHandle(IntPtr socket);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern int KHLConnect(string address, ushort port, uint timeout, IntPtr socket);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLDisconnect(IntPtr socket);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern IntPtr KHLCreateBlocksHandle();
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLDestroyBlocksHandle(IntPtr blocks);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern int KHLAddBlockOfVariableWithId(IntPtr blocks, string id, string name);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLResolveWholeBlocks(IntPtr socket, IntPtr blocks);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLReadWholeBlocks(IntPtr socket, IntPtr blocks);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call)]
        private static extern int KHLWriteWholeBlocks(IntPtr socket, IntPtr blocks);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern KeyenceDataType KHLGetBlockDataTypeById(IntPtr blocks, string id);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern uint KHLGetBlockArrayLengthById(IntPtr blocks, string id);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern uint KHLGetBlockStringSizeById(IntPtr blocks, string id);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern uint KHLGetBlockByteSizeById(IntPtr blocks, string id);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern int KHLGetBlockDataById(IntPtr blocks, string id, [Out] byte[] data, uint size);
        [DllImport(Dll, ExactSpelling = true, CallingConvention = Call, CharSet = CharSet.Unicode)]
        private static extern int KHLSetBlockDataById(IntPtr blocks, string id, [In] byte[] data, uint size);
    }
}
