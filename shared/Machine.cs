using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ThinkPadT14Gen5
{
    static class Machine
    {
        /// <summary>Lenovo machine type is the first four characters: 21ML / 21MM = T14 Gen 5 Intel.</summary>
        public static bool IsSupported(string manufacturer, string product) =>
            manufacturer == "LENOVO" && product != null &&
            (product.StartsWith("21ML", StringComparison.Ordinal) || product.StartsWith("21MM", StringComparison.Ordinal));

        public static bool IsSupported() => IsSupported(Bios("SystemManufacturer"), Bios("SystemProductName"));

        public static string Bios(string value)
        {
            var text = new StringBuilder(256);
            int bytes = text.Capacity * 2;
            int status = RegGetValueW(new IntPtr(unchecked((int)0x80000002)), @"HARDWARE\DESCRIPTION\System\BIOS",
                value, 2 /* RRF_RT_REG_SZ */, IntPtr.Zero, text, ref bytes);
            return status == 0 ? text.ToString() : null;
        }

        [DllImport("advapi32", CharSet = CharSet.Unicode)]
        static extern int RegGetValueW(IntPtr key, string subKey, string value, uint flags, IntPtr type, StringBuilder data, ref int size);
    }
}
