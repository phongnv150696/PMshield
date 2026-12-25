using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class WifiNativeMethods
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct InterfaceInfo
    {
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Description;
        public uint State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ProfileInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Name;
        public uint Flags;
    }

    [DllImport("wlanapi.dll")]
    internal static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

    [DllImport("wlanapi.dll")]
    internal static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    internal static extern void WlanFreeMemory(IntPtr data);

    [DllImport("wlanapi.dll")]
    internal static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr interfaces);

    [DllImport("wlanapi.dll")]
    internal static extern int WlanGetProfileList(IntPtr handle, ref Guid id, IntPtr reserved, out IntPtr profiles);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int WlanGetProfile(IntPtr handle, ref Guid id, string name, IntPtr reserved,
        out IntPtr xml, ref uint flags, out uint access);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int WlanDeleteProfile(IntPtr handle, ref Guid id, string name, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    internal static extern int WlanQueryInterface(IntPtr handle, ref Guid id, int opcode, IntPtr reserved,
        out uint size, out IntPtr data, out uint valueType);
}

public sealed class PMshieldWifiClient : IDisposable
{
    private IntPtr handle;

    public PMshieldWifiClient()
    {
        uint version;
        Check(WifiNativeMethods.WlanOpenHandle(2, IntPtr.Zero, out version, out handle));
    }

    public sealed class Profile
    {
        public Guid InterfaceId { get; internal set; }
        public string InterfaceDescription { get; internal set; }
        public string Name { get; internal set; }
        public bool IsPolicy { get; internal set; }
        public bool IsPerUser { get; internal set; }
    }

    public Profile[] ListProfiles()
    {
        var result = new List<Profile>();
        IntPtr interfaces;
        Check(WifiNativeMethods.WlanEnumInterfaces(handle, IntPtr.Zero, out interfaces));
        try
        {
            foreach (var adapter in ReadList<WifiNativeMethods.InterfaceInfo>(interfaces))
            {
                IntPtr profiles;
                Guid id = adapter.Id;
                Check(WifiNativeMethods.WlanGetProfileList(handle, ref id, IntPtr.Zero, out profiles));
                try
                {
                    foreach (var profile in ReadList<WifiNativeMethods.ProfileInfo>(profiles))
                    {
                        result.Add(new Profile {
                            InterfaceId = id,
                            InterfaceDescription = adapter.Description,
                            Name = profile.Name,
                            IsPolicy = (profile.Flags & 1) != 0,
                            IsPerUser = (profile.Flags & 2) != 0
                        });
                    }
                }
                finally { WifiNativeMethods.WlanFreeMemory(profiles); }
            }
        }
        finally { WifiNativeMethods.WlanFreeMemory(interfaces); }
        return result.ToArray();
    }

    public string ReadProfile(Guid interfaceId, string name)
    {
        IntPtr xml;
        uint flags = 0; // Do not request plaintext keys.
        uint access;
        int code = WifiNativeMethods.WlanGetProfile(handle, ref interfaceId, name, IntPtr.Zero, out xml, ref flags, out access);
        if (code != 0) return null;
        try { return Marshal.PtrToStringUni(xml); }
        finally { WifiNativeMethods.WlanFreeMemory(xml); }
    }

    public bool IsSafeToForget(Guid interfaceId, string name)
    {
        const int InterfaceState = 6;
        const int CurrentConnection = 7;
        const int Connected = 1;
        const int Disconnected = 4;
        uint size, valueType;
        IntPtr data;
        if (WifiNativeMethods.WlanQueryInterface(handle, ref interfaceId, InterfaceState, IntPtr.Zero,
            out size, out data, out valueType) != 0) return false;
        int state;
        try { state = size >= 4 ? Marshal.ReadInt32(data) : -1; }
        finally { WifiNativeMethods.WlanFreeMemory(data); }

        if (state == Disconnected) return true;
        if (state != Connected) return false;
        if (WifiNativeMethods.WlanQueryInterface(handle, ref interfaceId, CurrentConnection, IntPtr.Zero,
            out size, out data, out valueType) != 0) return false;
        try {
            // WLAN_CONNECTION_ATTRIBUTES begins with state, connection mode, and WCHAR profileName[256].
            if (size < 520) return false;
            var profileName = Marshal.PtrToStringUni(IntPtr.Add(data, 8), 256).Split('\0')[0];
            return profileName.Length > 0 && !String.Equals(profileName, name, StringComparison.OrdinalIgnoreCase);
        }
        finally { WifiNativeMethods.WlanFreeMemory(data); }
    }

    public int DeleteProfile(Guid interfaceId, string name)
    {
        return WifiNativeMethods.WlanDeleteProfile(handle, ref interfaceId, name, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (handle == IntPtr.Zero) return;
        WifiNativeMethods.WlanCloseHandle(handle, IntPtr.Zero);
        handle = IntPtr.Zero;
    }

    private static IEnumerable<T> ReadList<T>(IntPtr list) where T : struct
    {
        // Both WLAN lists start with two DWORDs: item count and current index.
        int count = Marshal.ReadInt32(list);
        int itemSize = Marshal.SizeOf(typeof(T));
        for (int i = 0; i < count; i++)
        {
            yield return (T)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * itemSize), typeof(T));
        }
    }

    private static void Check(int code)
    {
        if (code != 0) throw new Win32Exception(code);
    }
}
