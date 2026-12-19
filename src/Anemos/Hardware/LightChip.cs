using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Anemos.Hardware
{
    public interface ILights
    {
        /// <summary>
        /// Sends light messages to the laptop. The chip cannot be read back, so only the eyes can confirm the result.
        /// Stops before the next light if "outdated" says that newer messages are waiting. Returns how many messages were written.
        /// </summary>
        int Send(IReadOnlyList<byte[]> reports, Func<bool> outdated = null);

        /// <summary>The messages that bring back the lights that the laptop has without Anemos.</summary>
        IReadOnlyList<byte[]> Factory();
    }

    /// <summary>
    /// The laptop's lighting chip (ENEK5130), a HID device of its own that Windows offers to any program. It is opened for each change,
    /// so that nothing stays open during sleep.
    /// </summary>
    internal sealed class LightChip : ILights
    {
        private const ushort Vendor = 0x0CF2, Product = 0x5130;
        private const string PathStart = @"\\?\hid#enek5130#";
        private const byte TargetList = 0xA1;
        private const uint ShareAll = 3, OpenExisting = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct Attributes { public int Size; public ushort Vendor, Product, Version; }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid type);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] report, int length);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] report, int length);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid type, string device, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List(ref Guid type, string device, char[] list, int length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        private readonly LightPacer pacer = new LightPacer();
        private readonly bool readOnly;

        public LightChip(bool readOnly) => this.readOnly = readOnly;

        public int Send(IReadOnlyList<byte[]> reports, Func<bool> outdated = null)
        {
            if (readOnly) throw new InvalidOperationException("Read-only session: hardware writes are blocked.");
            foreach (var report in reports) LightReport.Check(report);
            using (var chip = Open())
            {
                byte[] targets = ReadTargets(chip);
                return pacer.Send(reports, report =>
                {
                    if (!targets.Contains(report[1])) throw new InvalidOperationException($"The lighting chip has no light {report[1]:X2}.");
                    if (!HidD_SetFeature(chip, report, report.Length)) throw new Win32Exception(Marshal.GetLastWin32Error());
                }, outdated);
            }
        }

        public IReadOnlyList<byte[]> Factory() => FactoryLights.Read();

        /// <summary>The lights that the chip says it has. Read only.</summary>
        public static byte[] ReadTargets()
        {
            using (var chip = Open()) return ReadTargets(chip);
        }

        private static byte[] ReadTargets(SafeFileHandle chip)
        {
            var list = new byte[LightReport.Length];
            list[0] = TargetList;
            if (!HidD_GetFeature(chip, list, list.Length)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (list[0] != TargetList || list[1] == 0 || list[1] > list.Length - 2) throw new InvalidOperationException("The lighting chip gave an unexpected answer.");
            return list.Skip(2).Take(list[1]).ToArray();
        }

        private static SafeFileHandle Open()
        {
            HidD_GetHidGuid(out Guid type);
            if (CM_Get_Device_Interface_List_Size(out int length, ref type, null, 0) != 0 || length <= 1) throw NotFound();
            var list = new char[length];
            if (CM_Get_Device_Interface_List(ref type, null, list, length, 0) != 0) throw NotFound();
            string path = new string(list).Split('\0').FirstOrDefault(name => name.StartsWith(PathStart, StringComparison.OrdinalIgnoreCase)) ?? throw NotFound();

            // Feature reports need no read or write access, so the keyboard driver and Acer's service are not disturbed.
            var chip = CreateFile(path, 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (chip.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var found = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
            if (HidD_GetAttributes(chip, ref found) && found.Vendor == Vendor && found.Product == Product) return chip;
            chip.Dispose();
            throw NotFound();
        }

        private static Exception NotFound() => new InvalidOperationException("The lighting chip was not found.");
    }
}
