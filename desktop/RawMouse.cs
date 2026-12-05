using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace NagaDesk
{
    internal sealed class RawMouse : IDisposable
    {
        private const int WmInput = 0x00FF;
        private const int WmInputDeviceChange = 0x00FE;
        private const uint RidInput = 0x10000003;
        private const uint RidiDeviceName = 0x20000007;
        private const uint InputSink = 0x100;
        private const uint DeviceNotify = 0x2000;
        private const uint Remove = 1;
        private static readonly string[] Buttons = { "Left", "Right", "Middle", "Button 4", "Button 5" };

        private readonly HwndSource window;
        private readonly Action<string> record;
        private readonly Action<short> recordVerticalWheel;
        private readonly Dictionary<IntPtr, bool> deviceCache = new Dictionary<IntPtr, bool>();
        private IntPtr buffer;
        private bool disposed;

        internal RawMouse(HwndSource window, Action<string> record, Action<short> recordVerticalWheel)
        {
            this.window = window;
            this.record = record;
            this.recordVerticalWheel = recordVerticalWheel;
            buffer = Marshal.AllocHGlobal(128);
            try
            {
                Register(InputSink | DeviceNotify, window.Handle);
                window.AddHook(OnMessage);
            }
            catch
            {
                Marshal.FreeHGlobal(buffer);
                throw;
            }
        }

        private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (message == WmInputDeviceChange)
                deviceCache.Remove(lparam);
            if (message != WmInput)
                return IntPtr.Zero;

            uint size = 128;
            uint header = (uint)(8 + 2 * IntPtr.Size);
            uint sizeRead = GetRawInputData(lparam, RidInput, buffer, ref size, header);
            if (sizeRead == uint.MaxValue || sizeRead < header + 24 || Marshal.ReadInt32(buffer) != 0)
                return IntPtr.Zero;

            ushort flags = unchecked((ushort)Marshal.ReadInt16(buffer, (int)header + 4));
            if (flags == 0 || !IsNaga(Marshal.ReadIntPtr(buffer, 8)))
                return IntPtr.Zero;
            short delta = Marshal.ReadInt16(buffer, (int)header + 6);
            if ((flags & 0x0400) != 0)
                recordVerticalWheel(delta);
            foreach (string item in Decode(flags, delta))
                record(item);
            return IntPtr.Zero;
        }

        internal static IEnumerable<string> Decode(ushort flags, short delta)
        {
            for (int i = 0; i < Buttons.Length; i++)
            {
                if ((flags & (1 << (2 * i))) != 0)
                    yield return Buttons[i] + " down";
                if ((flags & (2 << (2 * i))) != 0)
                    yield return Buttons[i] + " up";
            }
            if ((flags & 0x0400) != 0)
                yield return "Vertical wheel " + delta.ToString("+0;-0;0");
            if ((flags & 0x0800) != 0)
                yield return "Horizontal wheel " + delta.ToString("+0;-0;0");
        }

        private bool IsNaga(IntPtr device)
        {
            if (device == IntPtr.Zero)
                return false;
            bool isNaga;
            if (deviceCache.TryGetValue(device, out isNaga))
                return isNaga;
            uint size = 0;
            GetRawInputDeviceInfo(device, RidiDeviceName, null, ref size);
            if (size == 0 || size > 4096)
                return false;
            var name = new StringBuilder((int)size);
            if (GetRawInputDeviceInfo(device, RidiDeviceName, name, ref size) == uint.MaxValue)
                return false;
            string path = name.ToString().ToUpperInvariant();
            isNaga = path.Contains("VID_1532&PID_00E7") || path.Contains("VID_1532&PID_00E8");
            deviceCache[device] = isNaga;
            return isNaga;
        }

        private static void Register(uint flags, IntPtr hwnd)
        {
            var device = new RawInputDevice { Page = 1, Usage = 2, Flags = flags, Target = hwnd };
            if (!RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(RawInputDevice))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            window.RemoveHook(OnMessage);
            try { Register(Remove, IntPtr.Zero); }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDevice
        {
            public ushort Page;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, StringBuilder data, ref uint size);
    }
}
