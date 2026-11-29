using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PeripheralBatteryTray
{
    public sealed class HidDeviceInfo
    {
        public string Path;
        public ushort Vid;
        public ushort Pid;
        public ushort UsagePage;
        public ushort Usage;
        public int InputLength;
        public int OutputLength;
        public int FeatureLength;
        public string Product;
    }

    public static class NativeHid
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        public const uint DIGCF_PRESENT = 0x00000002;
        public const uint DIGCF_ALLCLASSES = 0x00000004;
        public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

        public const uint DEVPROP_TYPE_BYTE = 0x00000003;
        public const uint DEVPROP_TYPE_BOOLEAN = 0x00000011;
        public const uint DEVPROP_TYPE_STRING = 0x00000012;

        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const int FILE_SHARE_READ = 0x00000001;
        public const int FILE_SHARE_WRITE = 0x00000002;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        public const uint ERROR_IO_PENDING = 997;
        public const uint WAIT_OBJECT_0 = 0x00000000;
        public const uint WAIT_TIMEOUT = 0x00000102;
        public const int SM_CXSMICON = 49;

        [StructLayout(LayoutKind.Sequential)]
        public struct GUID
        {
            public uint Data1;
            public ushort Data2;
            public ushort Data3;
            public byte b0, b1, b2, b3, b4, b5, b6, b7;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public GUID InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public GUID ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DEVPROPKEY
        {
            public GUID fmtid;
            public uint pid;
        }

        public static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery = new DEVPROPKEY
        {
            fmtid = new GUID
            {
                Data1 = 0x104EA319, Data2 = 0x6EE2, Data3 = 0x4701,
                b0 = 0xBD, b1 = 0x47, b2 = 0x8D, b3 = 0xDB, b4 = 0xF4, b5 = 0x25, b6 = 0xBB, b7 = 0xE5
            },
            pid = 2
        };

        public static readonly DEVPROPKEY DEVPKEY_Device_IsConnected = new DEVPROPKEY
        {
            fmtid = new GUID
            {
                Data1 = 0x83DA6326, Data2 = 0x97A6, Data3 = 0x4088,
                b0 = 0x94, b1 = 0x53, b2 = 0xA1, b3 = 0x92, b4 = 0x3F, b5 = 0x57, b6 = 0x3B, b7 = 0x29
            },
            pid = 15
        };

        public static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new DEVPROPKEY
        {
            fmtid = new GUID
            {
                Data1 = 0xA45C254E, Data2 = 0xDF1C, Data3 = 0x4EFD,
                b0 = 0x80, b1 = 0x20, b2 = 0x67, b3 = 0xD1, b4 = 0x46, b5 = 0xA8, b6 = 0x50, b7 = 0xE0
            },
            pid = 14
        };

        public static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new DEVPROPKEY
        {
            fmtid = new GUID
            {
                Data1 = 0xA45C254E, Data2 = 0xDF1C, Data3 = 0x4EFD,
                b0 = 0x80, b1 = 0x20, b2 = 0x67, b3 = 0xD1, b4 = 0x46, b5 = 0xA8, b6 = 0x50, b7 = 0xE0
            },
            pid = 2
        };

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OVERLAPPED
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public uint Offset;
            public uint OffsetHigh;
            public IntPtr hEvent;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsW(
            ref GUID ClassGuid,
            string Enumerator,
            IntPtr hwndParent,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsW(
            IntPtr ClassGuid,
            string Enumerator,
            IntPtr hwndParent,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInfo(
            IntPtr DeviceInfoSet,
            uint MemberIndex,
            ref SP_DEVINFO_DATA DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInstanceIdW(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            StringBuilder DeviceInstanceId,
            uint DeviceInstanceIdSize,
            out uint RequiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiGetDevicePropertyW(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            ref DEVPROPKEY PropertyKey,
            out uint PropertyType,
            byte[] PropertyBuffer,
            uint PropertyBufferSize,
            out uint RequiredSize,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr DeviceInfoSet,
            IntPtr DeviceInfoData,
            ref GUID InterfaceClassGuid,
            uint MemberIndex,
            ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInterfaceDetailW(
            IntPtr DeviceInfoSet,
            ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
            IntPtr DeviceInterfaceDetailData,
            uint DeviceInterfaceDetailDataSize,
            out uint RequiredSize,
            IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(out GUID HidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetAttributes(IntPtr HidDeviceObject, ref HIDD_ATTRIBUTES Attributes);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetPreparsedData(IntPtr HidDeviceObject, out IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_FreePreparsedData(IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern int HidP_GetCaps(IntPtr PreparsedData, out HIDP_CAPS Capabilities);

        [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool HidD_GetProductString(IntPtr HidDeviceObject, byte[] Buffer, uint BufferLength);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            int dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(
            IntPtr hFile,
            byte[] lpBuffer,
            int nNumberOfBytesToRead,
            out int lpNumberOfBytesRead,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(
            IntPtr hFile,
            IntPtr lpBuffer,
            int nNumberOfBytesToRead,
            out int lpNumberOfBytesRead,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(
            IntPtr hFile,
            byte[] lpBuffer,
            int nNumberOfBytesToWrite,
            out int lpNumberOfBytesWritten,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(
            IntPtr hFile,
            IntPtr lpBuffer,
            int nNumberOfBytesToWrite,
            out int lpNumberOfBytesWritten,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateEventW(
            IntPtr lpEventAttributes,
            bool bManualReset,
            bool bInitialState,
            string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ResetEvent(IntPtr hEvent);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetOverlappedResult(
            IntPtr hFile,
            IntPtr lpOverlapped,
            out int lpNumberOfBytesTransferred,
            bool bWait);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetTickCount();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        public static bool IsAnyKeyboardKeyPressed()
        {
            for (int vk = 0x08; vk <= 0xFE; vk++)
            {
                if (vk == 0xFF)
                {
                    continue;
                }
                if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        public static uint GetIdleTimeMs()
        {
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info))
            {
                return 0;
            }
            uint now = GetTickCount();
            return unchecked(now - info.dwTime);
        }

        public static List<HidDeviceInfo> EnumerateInterfaces(ushort vid, ushort pid, ushort usagePage)
        {
            List<HidDeviceInfo> list = new List<HidDeviceInfo>();
            GUID hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr devInfo = SetupDiGetClassDevsW(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == INVALID_HANDLE_VALUE || devInfo == IntPtr.Zero)
            {
                return list;
            }

            try
            {
                uint index = 0;
                while (true)
                {
                    SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, index, ref did))
                    {
                        break;
                    }
                    index++;

                    uint requiredSize = 0;
                    SetupDiGetDeviceInterfaceDetailW(devInfo, ref did, IntPtr.Zero, 0, out requiredSize, IntPtr.Zero);
                    if (requiredSize == 0)
                    {
                        continue;
                    }

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)requiredSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        uint dummy = 0;
                        if (!SetupDiGetDeviceInterfaceDetailW(devInfo, ref did, detailBuf, requiredSize, out dummy, IntPtr.Zero))
                        {
                            continue;
                        }

                        IntPtr pathPtr = new IntPtr(detailBuf.ToInt64() + 4);
                        string path = Marshal.PtrToStringUni(pathPtr);
                        if (string.IsNullOrEmpty(path))
                        {
                            continue;
                        }

                        IntPtr h = CreateFileW(
                            path,
                            0,
                            FILE_SHARE_READ | FILE_SHARE_WRITE,
                            IntPtr.Zero,
                            OPEN_EXISTING,
                            0,
                            IntPtr.Zero);

                        if (h == INVALID_HANDLE_VALUE || h == IntPtr.Zero)
                        {
                            continue;
                        }

                        try
                        {
                            HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
                            attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                            if (!HidD_GetAttributes(h, ref attr))
                            {
                                continue;
                            }

                            if (attr.VendorID != vid || attr.ProductID != pid)
                            {
                                continue;
                            }

                            IntPtr ppd = IntPtr.Zero;
                            HIDP_CAPS caps = new HIDP_CAPS();
                            if (!HidD_GetPreparsedData(h, out ppd) || ppd == IntPtr.Zero)
                            {
                                continue;
                            }
                            try
                            {
                                HidP_GetCaps(ppd, out caps);
                            }
                            finally
                            {
                                HidD_FreePreparsedData(ppd);
                            }

                            if (caps.UsagePage != usagePage)
                            {
                                continue;
                            }

                            string prod = string.Empty;
                            byte[] pbuf = new byte[256];
                            if (HidD_GetProductString(h, pbuf, (uint)pbuf.Length))
                            {
                                prod = Encoding.Unicode.GetString(pbuf).TrimEnd('\0');
                            }

                            HidDeviceInfo item = new HidDeviceInfo();
                            item.Path = path;
                            item.Vid = attr.VendorID;
                            item.Pid = attr.ProductID;
                            item.UsagePage = caps.UsagePage;
                            item.Usage = caps.Usage;
                            item.InputLength = caps.InputReportByteLength;
                            item.OutputLength = caps.OutputReportByteLength;
                            item.FeatureLength = caps.FeatureReportByteLength;
                            item.Product = prod;
                            list.Add(item);
                        }
                        finally
                        {
                            CloseHandle(h);
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }

            return list;
        }

        public static bool TryGetDevicePropertyBytes(
            IntPtr devInfo,
            ref SP_DEVINFO_DATA devData,
            DEVPROPKEY key,
            out uint propType,
            out byte[] data,
            out int len)
        {
            propType = 0;
            len = 0;
            byte[] buf = new byte[512];
            data = buf;
            uint required = 0;
            if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, buf, (uint)buf.Length, out required, 0))
            {
                return false;
            }
            len = (int)Math.Min(required, (uint)buf.Length);
            return len > 0;
        }

        public static string TryGetDeviceStringProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            byte[] buf;
            int len;
            if (!TryGetDevicePropertyBytes(devInfo, ref devData, key, out propType, out buf, out len))
            {
                return null;
            }
            if (propType != DEVPROP_TYPE_STRING || len < 2)
            {
                return null;
            }
            return Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0').Trim();
        }

        public static bool? TryGetDeviceBoolProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            byte[] buf;
            int len;
            if (!TryGetDevicePropertyBytes(devInfo, ref devData, key, out propType, out buf, out len))
            {
                return null;
            }
            if (propType != DEVPROP_TYPE_BOOLEAN || len < 1)
            {
                return null;
            }
            return buf[0] != 0;
        }

        public static int? TryGetDeviceByteProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            byte[] buf;
            int len;
            if (!TryGetDevicePropertyBytes(devInfo, ref devData, key, out propType, out buf, out len))
            {
                return null;
            }
            if (propType != DEVPROP_TYPE_BYTE || len < 1)
            {
                return null;
            }
            return (int)buf[0];
        }
    }
}
