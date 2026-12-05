using System;
using System.Collections.Generic;
using System.Linq;

namespace NagaDesk
{
    internal static class ReconnectTest
    {
        internal static bool HasInventory(UsbInventory inventory)
        {
            return inventory != null && inventory.Paths != null && inventory.Unknown != null &&
                inventory.Paths.Any(path => path.Connection == "wired") &&
                inventory.Paths.All(path => path.Devices != null);
        }

        internal static string Compare(UsbInventory before, UsbInventory unplugged, UsbInventory after, UsbPath probe)
        {
            if (!HasInventory(before) || !HasInventory(unplugged) || !HasInventory(after))
                return "Windows USB inventory was unavailable during the test. Repeat the test to compare all three states.";

            UsbPath removedWired = unplugged.Paths.First(path => path.Connection == "wired");
            UsbPath wired = after.Paths.First(path => path.Connection == "wired");
            if (removedWired.Devices.Length > 0)
                return "Windows still saw a wired V3 Pro at the unplugged step. Repeat the test with the cable removed at the mouse end.";
            if (wired.Devices.Length > 0)
            {
                string locations = String.Join("; ", wired.Devices.Select(Location));
                if (probe != null && probe.Reply == "responsive")
                    return "Wired USB is working. Windows detected 00E7 at " + locations + " and the mouse replied.";
                if (wired.HidCount == 0)
                    return "Windows detected wired 00E7 at " + locations + ", but the Naga HID control interface did not appear.";
                if (probe != null && probe.Reply == "unavailable")
                    return "Windows detected wired 00E7 at " + locations + ", but the settings probe did not answer. " + probe.Detail;
                return "Windows detected wired 00E7 at " + locations + ". A settings reply has yet to be verified.";
            }

            var beforePorts = Ports(before.Unknown);
            var removedPorts = Ports(unplugged.Unknown);
            var afterPorts = Ports(after.Unknown);
            var followedCable = beforePorts.Except(removedPorts).Intersect(afterPorts).ToArray();
            if (followedCable.Length > 0)
                return MissingWired + " An unidentified USB device disappeared and returned at " +
                    String.Join("; ", after.Unknown.Where(device => followedCable.Contains(device.Port)).Select(Location)) +
                    ". The timing links this USB error to the reconnect.";
            var newPorts = afterPorts.Except(beforePorts).Except(removedPorts).ToArray();
            if (newPorts.Length > 0)
                return MissingWired + " An unidentified USB device appeared after reconnect at " +
                    String.Join("; ", after.Unknown.Where(device => newPorts.Contains(device.Port)).Select(Location)) +
                    ". Repeat the test to see whether it follows the cable.";
            var beforeUnknown = before.Unknown.Select(Location).OrderBy(location => location).ToArray();
            if (beforeUnknown.Length > 0 && beforeUnknown.SequenceEqual(unplugged.Unknown.Select(Location).OrderBy(location => location)) &&
                beforeUnknown.SequenceEqual(after.Unknown.Select(Location).OrderBy(location => location)))
                return MissingWired + " The unidentified USB entries stayed present throughout, with no change linking them to this reconnect.";
            return MissingWired + " Windows did not record an identifiable wired connection after reconnect.";
        }

        private static IEnumerable<string> Ports(IEnumerable<UsbDevice> devices)
        {
            return devices.Select(device => device.Port).Where(port => !String.IsNullOrEmpty(port));
        }

        private static string Location(UsbDevice device)
        {
            return (device.Port ?? "unknown USB port") +
                (device.Code.HasValue && device.Code != 0 ? ", Code " + device.Code : "");
        }

        private const string MissingWired = "Windows did not detect a wired Naga V3 Pro (00E7).";
    }
}
