using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace Anemos.Hardware
{
    /// <summary>
    /// Whether the NVIDIA GPU sleeps, from what Windows already knows about the device. It asks neither the GPU nor its driver, so it
    /// does not wake it. The laptop's sensor is not enough: it keeps showing a temperature for a while after the GPU falls asleep.
    /// </summary>
    internal sealed class GpuPower
    {
        private const int Success = 0, D3 = 4;                      // DEVICE_POWER_STATE: D0 is 1 and D3 is 4
        private const uint OnlyPresent = 0x100, OfClass = 0x200, BinaryValue = 0x1003;
        private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}", Nvidia = @"PCI\VEN_10DE&";
        private static PropertyKey powerData = new PropertyKey { Group = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 32 };

        private uint device;
        private bool found;

        /// <summary>True in D3, false in any other state, and null when Windows does not say.</summary>
        public bool? Asleep()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!found && !(found = Find(out device))) return null;
                var data = new byte[128];
                int size = data.Length;
                if (CM_Get_DevNode_Property(device, ref powerData, out uint type, data, ref size, 0) == Success && type == BinaryValue) return Parse(data, size);
                found = false;      // the driver may have been installed again: look for the device once more
            }
            return null;
        }

        /// <summary>CM_POWER_DATA: its size, then the state of the device.</summary>
        internal static bool? Parse(byte[] data, int size)
        {
            if (data == null || size < 8 || data.Length < size) return null;
            int state = BitConverter.ToInt32(data, 4);
            return state < 1 || state > D3 ? (bool?)null : state == D3;
        }

        private static bool Find(out uint device)
        {
            device = 0;
            if (CM_Get_Device_ID_List_Size(out int length, DisplayClass, OnlyPresent | OfClass) != Success || length <= 1) return false;
            var list = new char[length];
            if (CM_Get_Device_ID_List(DisplayClass, list, length, OnlyPresent | OfClass) != Success) return false;
            string id = new string(list).Split('\0').FirstOrDefault(one => one.StartsWith(Nvidia, StringComparison.OrdinalIgnoreCase));
            return id != null && CM_Locate_DevNode(out device, id, 0) == Success;
        }

        [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Group; public uint Id; }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_Size(out int length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List(string filter, [Out] char[] list, int length, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNode(out uint device, string id, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
        private static extern int CM_Get_DevNode_Property(uint device, ref PropertyKey key, out uint type, [Out] byte[] data, ref int size, uint flags);
    }
}
