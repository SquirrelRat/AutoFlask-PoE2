using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace AutoFlask;

public static class TcpHelper
{
    private const int AfInet = 2; 
    private const int TcpTableOwnerPidAll = 5;
    private const int MibTcpStateDeleteTcb = 12;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved = 0);

    [DllImport("iphlpapi.dll")]
    private static extern int SetTcpEntry(IntPtr pTcprow);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcprowOwnerPid
    {
        public uint state;
        public uint localAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] localPort;
        public uint remoteAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] remotePort;
        public uint owningPid;
    }

    public static void DisconnectProcess(int pid)
    {
        var bufferSize = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, false, AfInet, TcpTableOwnerPidAll);

        var bufferPtr = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var result = GetExtendedTcpTable(bufferPtr, ref bufferSize, false, AfInet, TcpTableOwnerPidAll);
            if (result != 0) return;

            var numberOfEntries = Marshal.ReadInt32(bufferPtr);
            var rowOffset = Marshal.SizeOf(typeof(int)); 
            var rowSize = Marshal.SizeOf(typeof(MibTcprowOwnerPid));

            for (var i = 0; i < numberOfEntries; i++)
            {
                var currentReadyRowPtr = IntPtr.Add(bufferPtr, rowOffset + (i * rowSize));
                var row = Marshal.PtrToStructure<MibTcprowOwnerPid>(currentReadyRowPtr);

                if (row.owningPid == pid)
                {
                    row.state = MibTcpStateDeleteTcb;
                    
                    var rowUpdatePtr = Marshal.AllocHGlobal(rowSize);
                    try
                    {
                        Marshal.StructureToPtr(row, rowUpdatePtr, false);
                        SetTcpEntry(rowUpdatePtr);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(rowUpdatePtr);
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(bufferPtr);
        }
    }
}