using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NagaDesk
{
    public sealed class Profile
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int[] Wheel { get; set; }
        public string Error { get; set; }
        public string DisplayName { get { return String.IsNullOrEmpty(Name) ? "—" : Name; } }
        public string Choice { get { return "Slot " + Id + (String.IsNullOrEmpty(Name) ? "" : "  ·  " + Name); } }
        public string WheelMode { get { return HasWheel ? Dashboard.WheelName(Wheel[0]) : "Unavailable"; } }
        public string Acceleration { get { return HasWheel ? Dashboard.Assist(Wheel[1], Wheel[2]) : "—"; } }
        public string SmartReel { get { return HasWheel ? Dashboard.Assist(Wheel[3], Wheel[4]) : "—"; } }
        public string Cycle { get { return HasWheel ? Dashboard.CycleName(Wheel[5]) : "—"; } }
        private bool HasWheel { get { return Wheel != null && Wheel.Length == 6; } }
        public override string ToString() { return Choice; }
    }

    public sealed class BindingRow
    {
        public int Id { get; set; }
        public string Assignment { get; set; }
    }

    public sealed class PowerDetails
    {
        public int? BatteryPercent { get; set; }
        public bool? Charging { get; set; }
        public int? IdleSeconds { get; set; }
    }

    public sealed class DpiStage
    {
        public int Id { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public override string ToString() { return "Stage " + Id; }
    }

    public sealed class PerformanceTable
    {
        public int Active { get; set; }
        public DpiStage[] Stages { get; set; }
    }

    public sealed class PerformanceDetails
    {
        public int LiveX { get; set; }
        public int LiveY { get; set; }
        public PerformanceTable Table { get; set; }
        public int? PollingHz { get; set; }
        public int PollingCode { get; set; }
        public int IdleSeconds { get; set; }
    }

    public sealed class UsbDevice
    {
        public int? Code { get; set; }
        public string Port { get; set; }
    }

    public sealed class UsbPath
    {
        public string Connection { get; set; }
        public UsbDevice[] Devices { get; set; }
        public int? HidCount { get; set; }
        public string Reply { get; set; }
        public string Detail { get; set; }
    }

    public sealed class UsbInventory
    {
        public UsbPath[] Paths { get; set; }
        public UsbDevice[] Unknown { get; set; }
        public string Error { get; set; }
    }

    public sealed class DeviceReply
    {
        public string Error { get; set; }
        public string Message { get; set; }
        public string Connection { get; set; }
        public int Mode { get; set; }
        public int Slot { get; set; }
        public int[] Live { get; set; }
        public Profile[] Profiles { get; set; }
        public int? Maximum { get; set; }
        public BindingRow[] Bindings { get; set; }
        public PowerDetails Power { get; set; }
        public PerformanceDetails Performance { get; set; }
        public UsbInventory Usb { get; set; }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                var app = new Application();
                using (Stream design = Assembly.GetExecutingAssembly().GetManifestResourceStream("NagaDesk.xaml"))
                {
                    var controller = new Dashboard((Window)XamlReader.Load(design));
                    if (args.Length == 2 && args[0].StartsWith("--smoke", StringComparison.Ordinal))
                        controller.ConfigureSmoke(args[1], args[0] == "--smoke-usb");
                    return app.Run(controller.Window);
                }
            }
            catch (Exception error)
            {
                if (args.Length == 2 && args[0].StartsWith("--smoke", StringComparison.Ordinal))
                    File.WriteAllText(Path.Combine(args[1], "error.txt"), error.ToString());
                else
                    MessageBox.Show(error.Message, "Naga Desk", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }

    internal sealed class Dashboard
    {
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(8, 126, 115));
        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(23, 48, 53));
        private static readonly Brush Frame = new SolidColorBrush(Color.FromRgb(202, 219, 219));
        private static readonly Brush Pale = new SolidColorBrush(Color.FromRgb(228, 244, 241));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(119, 144, 149));
        private static readonly Brush ErrorColor = new SolidColorBrush(Color.FromRgb(158, 62, 44));
        private static readonly string[] Wheels = { "Tactile", "Free-Spin", "Precision Tactile" };
        private static readonly string[] Levels = { "0  ·  Low", "1", "2  ·  Medium", "3", "4  ·  High" };
        private static readonly string[] Instructions = {
            "Close Synapse and wake the mouse. The probe sends a short series of known HID reads.",
            "In Synapse, move the enabled acceleration slider one stop, wait two seconds, then restore it.",
            "In Synapse, move the enabled Smart-Reel slider one stop, wait two seconds, then restore it.",
            "In Synapse, toggle an inactive wheel mode, wait two seconds, then restore it.",
            "With Synapse open, reconnect the mouse by cable during the capture."
        };

        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private readonly string captureFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Naga Desk", "Captures");
        private readonly string python;
        private readonly DispatcherTimer timer;
        private readonly DispatcherTimer usbDebounce;
        private readonly DispatcherTimer traceTimer;
        private readonly ObservableCollection<string> activity = new ObservableCollection<string>();
        private readonly ObservableCollection<string> captures = new ObservableCollection<string>();
        private readonly ObservableCollection<DpiStage> dpiStages = new ObservableCollection<DpiStage>();
        private readonly Button[] modeButtons;
        private readonly CheckBox[] cycleButtons;
        private DeviceReply current;
        private Profile[] profiles = new Profile[0];
        private int? maximum;
        private bool refreshing;
        private bool rendering;
        private bool cycleDirty;
        private string previousState;
        private string previousUsb;
        private UsbInventory usb;
        private UsbInventory reconnectBefore;
        private UsbInventory reconnectUnplugged;
        private int? performanceSlot;
        private string performanceConnection;
        private string lastError;
        private RawMouse input;
        private int inputEvents;
        private readonly WheelMeasurement wheelMeasurement = new WheelMeasurement();
        private Task traceTask;
        private string traceId;
        private string traceLabel;
        private string traceMarker;
        private bool stopping;
        private bool smoke;
        private bool closed;

        internal Window Window { get; private set; }

        internal Dashboard(Window window)
        {
            Window = window;
            string packagedPython = Path.Combine(root, "runtime", "python.exe");
            python = File.Exists(packagedPython) ? packagedPython : "python.exe";
            modeButtons = new[] { Button("ModeTactile"), Button("ModeFree"), Button("ModePrecision") };
            cycleButtons = new[] { Check("CycleTactile"), Check("CycleFree"), Check("CyclePrecision") };
            List("Activity").ItemsSource = activity;
            List("TraceHistory").ItemsSource = captures;
            Combo("AccelerationLevel").ItemsSource = Levels;
            Combo("SmartLevel").ItemsSource = Levels;
            Combo("ActiveDpiStage").ItemsSource = dpiStages;
            Grid("DpiStages").ItemsSource = dpiStages;
            Check("PollToggle").IsChecked = true;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += async delegate
            {
                if (Check("PollToggle").IsChecked == true && !refreshing && traceTask == null)
                    await RunDevice(current == null ? "snapshot" : "status", null, null, false);
            };
            usbDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            usbDebounce.Tick += async delegate
            {
                usbDebounce.Stop();
                if (!smoke && Check("PollToggle").IsChecked == true && !refreshing && traceTask == null)
                    await RunDevice(current == null ? "snapshot" : "status", null, null, false);
            };
            traceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            traceTimer.Tick += delegate { CheckTraceMarker(); };
            WireEvents();
            UpdateTraceInstruction();
            UpdateControls();
        }

        private void WireEvents()
        {
            Window.SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(Window);
                if (source != null)
                    source.AddHook(OnUsbDeviceChange);
            };
            Window.Loaded += async delegate
            {
                if (smoke)
                    return;
                Log("App", "Ready. Hardware writes are verified against the mouse.");
                LoadCaptureHistory();
                await RunDevice("snapshot", null, null, false);
                if (!closed)
                    timer.Start();
            };
            Window.Closed += delegate
            {
                closed = true;
                timer.Stop();
                usbDebounce.Stop();
                traceTimer.Stop();
                if (input != null)
                {
                    try { input.Dispose(); }
                    catch (Win32Exception) { }
                }
            };
            Button("RefreshButton").Click += async delegate { await RunDevice("snapshot", null, null, false); };
            Combo("ConnectionChoice").SelectionChanged += async delegate
            {
                current = null;
                previousState = null;
                ResetDetails();
                await RunDevice("snapshot", null, null, false);
            };
            for (int i = 0; i < modeButtons.Length; i++)
            {
                int mode = i;
                modeButtons[i].Click += async delegate { await RunDevice("wheel", mode, 0, false); };
                cycleButtons[i].Click += delegate { cycleDirty = true; UpdateControls(); };
            }
            Button("ApplyCycle").Click += async delegate
            {
                int mask = 0;
                for (int i = 0; i < cycleButtons.Length; i++)
                    if (cycleButtons[i].IsChecked == true)
                        mask |= 1 << i;
                if (mask == 0)
                {
                    SetStatus("Enable at least one mode in the wheel button cycle.", true);
                    return;
                }
                cycleDirty = false;
                await RunDevice("wheel", mask, 5, false);
            };
            WireAssist("AccelerationToggle", "AccelerationLevel", 1);
            WireAssist("SmartToggle", "SmartLevel", 3);
            Combo("WriteTarget").SelectionChanged += delegate { Render(); };

            Check("DriverToggle").Click += async delegate
            {
                await RunDevice("mode", Check("DriverToggle").IsChecked == true ? 3 : 0, null, false);
            };
            Combo("ProfilePicker").SelectionChanged += delegate { if (!rendering) UpdateControls(); };
            Grid("ProfileTable").SelectionChanged += delegate
            {
                if (!rendering && Grid("ProfileTable").SelectedItem is Profile)
                    Combo("ProfilePicker").SelectedItem = Grid("ProfileTable").SelectedItem;
            };
            Button("SelectProfile").Click += async delegate
            {
                var profile = Combo("ProfilePicker").SelectedItem as Profile;
                if (profile != null)
                    await RunDevice("profile", profile.Id, null, false);
            };
            Button("ReadBinding").Click += async delegate
            {
                int value;
                string entered = Find<TextBox>("BindingId").Text.Trim();
                bool valid = entered.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? Int32.TryParse(entered.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
                    : Int32.TryParse(entered, NumberStyles.None, CultureInfo.InvariantCulture, out value);
                if (!valid || value < 1 || value > 255)
                    SetStatus("Enter a button ID from 1 to 255, such as 0x40.", true);
                else
                    await RunDevice("binding", value, null, false);
            };
            Button("ProbeV2").Click += async delegate { await RunDevice("v2", null, null, false); };
            Button("ReadPower").Click += async delegate { await RunDevice("power", null, null, false); };
            Button("InspectUsb").Click += async delegate { await RunDevice("usb", null, null, false); };
            Button("ReconnectButton").Click += async delegate { await AdvanceReconnectTest(); };
            Button("CancelReconnect").Click += delegate
            {
                CompleteReconnectTest("Reconnect test canceled.");
            };
            Button("ReadPerformance").Click += async delegate { await RunDevice("performance", null, null, false); };
            Button("AddStage").Click += delegate { AddDpiStage(); };
            Button("RemoveStage").Click += delegate { RemoveDpiStage(); };
            Button("SaveStages").Click += async delegate { await SaveDpiStages(); };
            Button("SavePoll").Click += async delegate
            {
                int rate;
                if (Int32.TryParse(Tag("PollingRate"), out rate))
                    await RunDevice("set-poll", rate, null, false);
                else
                    SetStatus("Choose a polling rate.", true);
            };
            Button("SaveIdle").Click += async delegate
            {
                int seconds;
                if (Int32.TryParse(Find<TextBox>("IdleTime").Text.Trim(), out seconds))
                    await RunDevice("set-idle", seconds, null, false);
                else
                    SetStatus("Enter the idle timer in seconds.", true);
            };
            Grid("DpiStages").SelectionChanged += delegate { UpdateControls(); };
            Button("InputButton").Click += delegate { ToggleInput(); };
            Button("KeyPad").Click += delegate
            {
                Button("KeyPad").Focus();
                if (input != null)
                    SetStatus("Test area focused. Press a mouse button that sends a key.", false);
            };
            Button("KeyPad").PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (input == null || !Button("KeyPad").IsKeyboardFocused || args.Key == Key.Tab)
                    return;
                if (!args.IsRepeat)
                    RecordInput("Focused test key " + (args.Key == Key.System ? args.SystemKey : args.Key) +
                        (current == null ? "" : " · Last read: " + Describe(current)));
                args.Handled = true;
            };
            Button("ClearLog").Click += delegate { activity.Clear(); inputEvents = 0; Text("InputCount").Text = "0 input events"; };
            Button("SaveLog").Click += delegate { SaveLog(); };
            Combo("TraceAction").SelectionChanged += delegate { UpdateTraceInstruction(); };
            Button("TraceButton").Click += async delegate { await RunTrace(); };
            Button("StopTrace").Click += delegate { RequestTraceStop(); };
            Button("OpenCaptures").Click += delegate
            {
                try
                {
                    Directory.CreateDirectory(captureFolder);
                    Process.Start(new ProcessStartInfo(captureFolder) { UseShellExecute = true });
                }
                catch (Exception error) { SetStatus(error.Message, true); }
            };
        }

        private IntPtr OnUsbDeviceChange(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x0219 && wParam.ToInt64() == 0x0007) // WM_DEVICECHANGE / DBT_DEVNODES_CHANGED
            {
                usbDebounce.Stop();
                usbDebounce.Start();
            }
            return IntPtr.Zero;
        }

        private void WireAssist(string toggleName, string levelName, int index)
        {
            Check(toggleName).Click += async delegate
            {
                await RunDevice("wheel", Check(toggleName).IsChecked == true ? 1 : 0, index, LiveTarget);
            };
            Combo(levelName).SelectionChanged += async delegate
            {
                int level = Combo(levelName).SelectedIndex;
                if (!rendering && level >= 0)
                    await RunDevice("wheel", level, index + 1, LiveTarget);
            };
        }

        private bool LiveTarget { get { return Combo("WriteTarget").SelectedIndex == 1; } }
        private string SelectedConnection { get { return Tag("ConnectionChoice"); } }

        private List<string> BackendArguments(string action, string connection)
        {
            var arguments = new List<string> { "-B", Path.Combine(root, "naga_gui_backend.py"), action };
            if (!String.IsNullOrEmpty(connection))
                arguments.AddRange(new[] { "--connection", connection });
            return arguments;
        }

        private async Task RunDevice(string action, int? value, int? index, bool live, string stages = null)
        {
            if (refreshing || traceTask != null || closed)
                return;
            bool mutation = action == "wheel" || action == "mode" || action == "profile" || action.StartsWith("set-", StringComparison.Ordinal);
            if (mutation && current == null)
                return;
            // A hotplug may change Auto's path between a read and a click.
            // Send mutations only to the connection shown in the readback.
            string connection = mutation ? current.Connection : SelectedConnection;
            var arguments = BackendArguments(action, connection);
            if (value.HasValue)
                arguments.AddRange(new[] { "--value", Number(value.Value) });
            if (index.HasValue)
                arguments.AddRange(new[] { "--index", Number(index.Value) });
            if (stages != null)
                arguments.AddRange(new[] { "--stages", stages });
            if (live)
                arguments.Add("--live");
            if (mutation)
                arguments.AddRange(new[] { "--expected-mode", Number(current.Mode), "--expected-slot", Number(current.Slot) });
            refreshing = true;
            UpdateControls();
            bool needsDetails = false;
            string changeError = null;
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments));
                if (closed)
                    return;
                if (result.Usb != null)
                    ShowUsb(result.Usb);
                if (action == "usb")
                {
                    if (current != null && usb != null && usb.Paths.Any(path => path.Connection == current.Connection && path.HidCount == 0))
                    {
                        current = null;
                        previousState = null;
                        ResetDetails();
                    }
                    SetStatus("USB inventory recorded. Refresh to test a mouse reply.", false);
                    return;
                }
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                if (result.Live == null || result.Live.Length != 6)
                    throw new InvalidOperationException("Incomplete wheel readback.");
                bool connectionChanged = current != null && current.Connection != result.Connection;
                bool slotChanged = current != null && (current.Slot != result.Slot || connectionChanged);
                bool cycleChanged = current != null && current.Live[5] != result.Live[5];
                bool wheelChanged = current != null && !current.Live.SequenceEqual(result.Live);
                if (result.Profiles != null)
                {
                    profiles = result.Profiles;
                    maximum = result.Maximum;
                }
                else if (connectionChanged)
                    ResetDetails();
                if (slotChanged || cycleChanged || result.Profiles != null)
                    cycleDirty = false;
                string summary = Describe(result);
                if (summary != previousState)
                {
                    Log("Device", summary);
                    previousState = summary;
                }
                current = result;
                lastError = null;
                if (result.Performance != null)
                    RenderPerformance(result.Performance, action == "performance" || action == "set-dpi");
                if (result.Bindings != null)
                {
                    Text("BindingInfo").Text = String.Join(Environment.NewLine, result.Bindings.Select(row =>
                        (row.Id == 0 ? "Live" : "Slot " + row.Id) + "  ·  " + row.Assignment));
                    Log("Bindings", "Button 0x" + value.Value.ToString("X2") + " read across " + (result.Bindings.Length - 1) + " saved slots.");
                }
                if (!String.IsNullOrEmpty(result.Message))
                    Log("Readback", String.Join(" | ", result.Message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)));
                if (result.Power != null)
                {
                    var power = result.Power;
                    string battery = power.BatteryPercent.HasValue ? power.BatteryPercent + "%" : "Battery unavailable";
                    string charging = !power.Charging.HasValue ? "Charge state unavailable" : power.Charging.Value ? "Charging" : "Charging off";
                    string idle = power.IdleSeconds.HasValue ? "Idle timer " + power.IdleSeconds + " s" : "Idle timer unavailable";
                    Text("PowerInfo").Text = battery + "  ·  " + charging + "  ·  " + idle;
                    Log("Power", Text("PowerInfo").Text);
                }
                if (action != "status")
                    SetStatus(mutation ? "Change verified on the mouse." : "Read complete.", false);
                needsDetails = (slotChanged || wheelChanged) && result.Profiles == null;
            }
            catch (Exception error)
            {
                if (closed)
                    return;
                if (error.Message != lastError || mutation)
                    Log("Error", error.Message);
                lastError = error.Message;
                SetStatus(error.Message, true);
                if (action == "status" || action == "snapshot" || mutation)
                {
                    current = null;
                    previousState = null;
                    ResetDetails();
                }
                if (mutation)
                    changeError = error.Message;
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    Render();
            }
            if ((needsDetails || changeError != null) && !closed)
            {
                await RunDevice("snapshot", null, null, false);
                if (changeError != null && current != null)
                    SetStatus(changeError, true);
            }
        }

        private DeviceReply CallBackend(List<string> arguments)
        {
            var start = new ProcessStartInfo(python, JoinArguments(arguments))
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using (var process = Process.Start(start))
            {
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(16000))
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    throw new TimeoutException("The mouse request timed out. Wake the mouse and refresh.");
                }
                string payload = stdout.GetAwaiter().GetResult();
                if (process.ExitCode != 0 || String.IsNullOrWhiteSpace(payload))
                    throw new InvalidOperationException("The device helper failed. " + stderr.GetAwaiter().GetResult().Trim());
                return new JavaScriptSerializer().Deserialize<DeviceReply>(payload);
            }
        }

        private void ResetDetails()
        {
            profiles = new Profile[0];
            maximum = null;
            cycleDirty = false;
            Text("PowerInfo").Text = "Battery and sleep timer";
        }

        private void Render()
        {
            rendering = true;
            try
            {
                var connected = current != null;
                Find<System.Windows.Shapes.Ellipse>("LinkDot").Fill = connected ? Accent : Muted;
                Text("LinkState").Text = connected ? ConnectionName(current.Connection) + " connected"
                    : (refreshing ? "Reading device…" : OfflineLink());
                Text("ModeSummary").Text = connected ? "Slot " + current.Slot + "  ·  " + DeviceMode(current.Mode) : "No device readback";
                Text("LiveWheelInfo").Text = connected
                    ? WheelName(current.Live[0]) + "  ·  Acceleration " + Assist(current.Live[1], current.Live[2]) +
                      "  ·  Smart-Reel " + Assist(current.Live[3], current.Live[4])
                    : "Waiting for the mouse";
                var picker = Combo("ProfilePicker");
                if (!ReferenceEquals(picker.ItemsSource, profiles))
                {
                    Profile old = picker.SelectedItem as Profile;
                    int previousChoice = old == null ? -1 : old.Id;
                    picker.ItemsSource = profiles;
                    Grid("ProfileTable").ItemsSource = profiles;
                    var selected = current == null ? null : profiles.FirstOrDefault(p => p.Id == current.Slot);
                    picker.SelectedItem = profiles.FirstOrDefault(p => p.Id == previousChoice) ?? selected;
                }
                var selectedProfile = connected ? profiles.FirstOrDefault(p => p.Id == current.Slot) : null;
                Text("ActiveProfileInfo").Text = connected
                    ? (selectedProfile == null ? "Slot " + current.Slot : selectedProfile.Choice) +
                      (maximum.HasValue ? "  ·  " + profiles.Length + " assigned / " + maximum + " supported" : "")
                    : "Waiting for the mouse";
                Check("DriverToggle").IsChecked = connected && current.Mode == 3;
                for (int i = 0; i < modeButtons.Length; i++)
                {
                    bool active = connected && current.Live[0] == i;
                    modeButtons[i].Background = active ? Pale : Brushes.White;
                    modeButtons[i].BorderBrush = active ? Accent : Frame;
                    modeButtons[i].Foreground = active ? Accent : Ink;
                    if (!cycleDirty)
                        cycleButtons[i].IsChecked = connected && (current.Live[5] & (1 << i)) != 0;
                }
                int[] assistance = connected ? current.Live : null;
                if (!LiveTarget && selectedProfile != null && selectedProfile.Wheel != null)
                    assistance = selectedProfile.Wheel;
                Check("AccelerationToggle").IsChecked = assistance != null && assistance[1] == 1;
                Check("SmartToggle").IsChecked = assistance != null && assistance[3] == 1;
                Combo("AccelerationLevel").SelectedIndex = assistance == null || assistance[2] > 4 ? -1 : assistance[2];
                Combo("SmartLevel").SelectedIndex = assistance == null || assistance[4] > 4 ? -1 : assistance[4];
            }
            finally
            {
                rendering = false;
                UpdateControls();
            }
        }

        private void UpdateControls()
        {
            bool idle = !refreshing && traceTask == null;
            bool ready = current != null && idle;
            Find<FrameworkElement>("WheelControls").IsEnabled = ready;
            Combo("ConnectionChoice").IsEnabled = idle;
            Button("RefreshButton").IsEnabled = idle;
            Button("ApplyCycle").IsEnabled = cycleDirty && ready;
            Check("DriverToggle").IsEnabled = ready && (current.Mode == 0 || current.Mode == 3);
            Combo("ProfilePicker").IsEnabled = ready && profiles.Length > 0;
            var choice = Combo("ProfilePicker").SelectedItem as Profile;
            Button("SelectProfile").IsEnabled = ready && choice != null && choice.Id != current.Slot;
            Button("ReadBinding").IsEnabled = ready;
            Button("ProbeV2").IsEnabled = ready;
            Button("ReadPower").IsEnabled = ready;
            bool performanceMatches = current != null && performanceSlot == current.Slot && performanceConnection == current.Connection;
            bool performanceReady = idle && performanceMatches;
            Button("ReadPerformance").IsEnabled = ready;
            Grid("DpiStages").IsEnabled = performanceMatches;
            Combo("ActiveDpiStage").IsEnabled = performanceMatches;
            if (performanceSlot.HasValue && !performanceMatches)
                Text("DpiSummary").Text = "Read settings again for the current USB connection and slot.";
            Button("SaveStages").IsEnabled = performanceReady;
            Button("AddStage").IsEnabled = performanceReady && dpiStages.Count < 5;
            Button("RemoveStage").IsEnabled = performanceReady && dpiStages.Count > 1 && Grid("DpiStages").SelectedItem is DpiStage;
            Button("SavePoll").IsEnabled = performanceReady;
            Button("SaveIdle").IsEnabled = performanceReady;
            Button("InspectUsb").IsEnabled = idle;
            Button("ReconnectButton").IsEnabled = idle;
            Button("CancelReconnect").IsEnabled = idle;
            Button("KeyPad").IsEnabled = input != null;
            Combo("TraceAction").IsEnabled = traceTask == null;
            Combo("TraceLength").IsEnabled = traceTask == null && Tag("TraceAction") != "probe";
            Button("TraceButton").IsEnabled = idle;
            Button("StopTrace").IsEnabled = traceTask != null && !stopping && Tag("TraceAction") != "probe";
        }

        private void RenderPerformance(PerformanceDetails details, bool loadDpi)
        {
            if (loadDpi)
            {
                performanceSlot = current.Slot;
                performanceConnection = current.Connection;
                dpiStages.Clear();
                foreach (DpiStage row in details.Table.Stages)
                    dpiStages.Add(row);
                Combo("ActiveDpiStage").SelectedItem = dpiStages.FirstOrDefault(row => row.Id == details.Table.Active);
                Grid("DpiStages").SelectedIndex = 0;
            }
            Text("DpiSummary").Text = "Slot " + current.Slot + "  ·  Live " + details.LiveX + " × " + details.LiveY + " DPI";
            Text("PollSummary").Text = details.PollingHz.HasValue
                ? "Configured rate " + details.PollingHz.Value.ToString("N0") + " Hz"
                : "Device code 0x" + details.PollingCode.ToString("X2") + " is outside the editor's standard rates.";
            Combo("PollingRate").SelectedItem = Combo("PollingRate").Items.Cast<ComboBoxItem>()
                .FirstOrDefault(item => details.PollingHz.HasValue && (string)item.Tag == Number(details.PollingHz.Value));
            Find<TextBox>("IdleTime").Text = Number(details.IdleSeconds);
        }

        private void AddDpiStage()
        {
            if (dpiStages.Count >= 5)
                return;
            int id = Enumerable.Range(1, 5).First(value => dpiStages.All(row => row.Id != value));
            DpiStage active = Combo("ActiveDpiStage").SelectedItem as DpiStage;
            var stage = new DpiStage { Id = id, X = active == null ? 1600 : active.X, Y = active == null ? 1600 : active.Y };
            dpiStages.Add(stage);
            Grid("DpiStages").SelectedItem = stage;
            UpdateControls();
        }

        private void RemoveDpiStage()
        {
            var currentRow = Grid("DpiStages").SelectedItem as DpiStage;
            if (currentRow == null || dpiStages.Count <= 1)
                return;
            dpiStages.Remove(currentRow);
            if (Combo("ActiveDpiStage").SelectedItem == null)
                Combo("ActiveDpiStage").SelectedIndex = 0;
            Grid("DpiStages").SelectedIndex = 0;
            UpdateControls();
        }

        private async Task SaveDpiStages()
        {
            var table = Grid("DpiStages");
            if (!table.CommitEdit(DataGridEditingUnit.Cell, true) || !table.CommitEdit(DataGridEditingUnit.Row, true))
            {
                SetStatus("Finish or correct the current DPI edit.", true);
                return;
            }
            var active = Combo("ActiveDpiStage").SelectedItem as DpiStage;
            if (active == null)
            {
                SetStatus("Choose an active DPI stage.", true);
                return;
            }
            string encoded = String.Join(",", dpiStages.Select(row => Number(row.Id) + ":" + Number(row.X) + ":" + Number(row.Y)));
            await RunDevice("set-dpi", active.Id, null, false, encoded);
        }

        private void ToggleInput()
        {
            try
            {
                if (input != null)
                {
                    try { input.Dispose(); }
                    finally { input = null; Button("InputButton").Content = "Start input test"; }
                    Log("Wheel", wheelMeasurement.Summary());
                    Log("Input", "Input test stopped.");
                }
                else
                {
                    var source = (HwndSource)PresentationSource.FromVisual(Window);
                    input = new RawMouse(source, RecordInput, RecordVerticalWheel);
                    wheelMeasurement.Reset();
                    Text("WheelMeasurement").Text = wheelMeasurement.Summary();
                    Button("InputButton").Content = "Stop input test";
                    Log("Input", "Input test started. Mouse events are filtered to the Naga; key tests require focus.");
                    if (current != null)
                        Log("Input", "Last read before trial: " + Describe(current));
                }
            }
            catch (Exception error) { SetStatus(error.Message, true); }
            finally { UpdateControls(); }
        }

        private void RecordVerticalWheel(short delta)
        {
            wheelMeasurement.Add(delta, Stopwatch.GetTimestamp());
            Text("WheelMeasurement").Text = wheelMeasurement.Summary();
        }

        private void RecordInput(string message)
        {
            inputEvents++;
            Text("InputCount").Text = inputEvents + (inputEvents == 1 ? " input event" : " input events");
            Log("Input", message);
        }

        private void Log(string category, string message)
        {
            if (activity.Count == 500)
                activity.RemoveAt(0);
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  [" + category + "]  " + message;
            activity.Add(line);
            if ((Find<TabControl>("Tabs").SelectedIndex == 2) && (category != "Input" || inputEvents % 4 == 1))
                List("Activity").ScrollIntoView(line);
        }

        private void SaveLog()
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Text files (*.txt)|*.txt",
                FileName = "naga-activity-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"
            };
            if (dialog.ShowDialog(Window) != true)
                return;
            try { File.WriteAllLines(dialog.FileName, activity, Encoding.UTF8); SetStatus("Activity log saved.", false); }
            catch (Exception error) { SetStatus(error.Message, true); }
        }

        private void UpdateTraceInstruction()
        {
            int action = Combo("TraceAction").SelectedIndex;
            if (action >= 0)
                Text("TraceInstruction").Text = Instructions[action];
            UpdateControls();
        }

        private async Task RunTrace()
        {
            if (traceTask != null || refreshing)
                return;
            string action = Tag("TraceAction");
            traceId = Guid.NewGuid().ToString("N");
            traceLabel = ((ComboBoxItem)Combo("TraceAction").SelectedItem).Content.ToString();
            traceMarker = null;
            stopping = false;
            try
            {
                Directory.CreateDirectory(captureFolder);
                var flags = new List<string> { "-NoProfile", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass",
                    "-File", Path.Combine(root, "capture_naga_usb.ps1"), "-Action", action, "-Seconds", Tag("TraceLength"),
                    "-OutputDirectory", captureFolder, "-RunId", traceId, "-PythonExecutable", python };
                if (!String.IsNullOrEmpty(SelectedConnection))
                    flags.AddRange(new[] { "-Connection", SelectedConnection });
                var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
                var start = new ProcessStartInfo(executable, JoinArguments(flags))
                {
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = root,
                    UseShellExecute = true
                };
                Text("TraceStatus").Text = "Waiting for Windows to approve the capture…";
                Task<int> running = Task.Run(() =>
                {
                    using (var process = Process.Start(start))
                    {
                        process.WaitForExit();
                        return process.ExitCode;
                    }
                });
                traceTask = running;
                traceTimer.Start();
                UpdateControls();
                int exit = await running;
                if (closed)
                    return;
                CheckTraceMarker();
                string trace = FindTraceFile(".etl");
                if (exit != 0 || trace == null)
                    throw new InvalidOperationException("Windows did not complete the capture. " + (traceMarker ?? "Check administrator access and the selected connection."));
                LoadCaptureHistory();
                Text("TraceStatus").Text = "Capture saved. " + CaptureItem(new FileInfo(trace));
                Log("USB", traceLabel + " saved.");
            }
            catch (Exception error)
            {
                var win32 = error as Win32Exception;
                string message = win32 != null && win32.NativeErrorCode == 1223
                    ? "Windows elevation was canceled." : error.Message;
                Text("TraceStatus").Text = message;
                Log("USB", message);
            }
            finally
            {
                traceTimer.Stop();
                try { File.Delete(Path.Combine(captureFolder, traceId + ".stop")); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                traceTask = null;
                stopping = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private string FindTraceFile(string extension)
        {
            return Directory.GetFiles(captureFolder, "*-" + traceId + extension).FirstOrDefault();
        }

        private static string CaptureItem(FileInfo item)
        {
            return item.Name + "  ·  " + ((item.Length + 1023) / 1024) + " KB";
        }

        private void LoadCaptureHistory()
        {
            try
            {
                if (!Directory.Exists(captureFolder))
                    return;
                var files = new DirectoryInfo(captureFolder).GetFiles("naga-*.etl")
                    .OrderByDescending(file => file.LastWriteTime).Take(25).ToArray();
                captures.Clear();
                foreach (FileInfo file in files)
                    captures.Add(CaptureItem(file));
            }
            catch (IOException error) { Log("USB", error.Message); }
            catch (UnauthorizedAccessException error) { Log("USB", error.Message); }
        }

        private void CheckTraceMarker()
        {
            try
            {
                string file = FindTraceFile(".txt");
                if (file == null)
                    return;
                string marker = File.ReadLines(file).LastOrDefault();
                if (!String.IsNullOrWhiteSpace(marker) && marker != traceMarker)
                {
                    traceMarker = marker;
                    Text("TraceStatus").Text = marker;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void RequestTraceStop()
        {
            try
            {
                File.WriteAllText(Path.Combine(captureFolder, traceId + ".stop"), "");
                stopping = true;
                Text("TraceStatus").Text = "Stopping capture…";
                UpdateControls();
            }
            catch (Exception error) { Text("TraceStatus").Text = error.Message; }
        }

        private void SetStatus(string message, bool error)
        {
            TextBlock text = Text("Status");
            text.Text = message;
            text.Foreground = error ? ErrorColor : Ink;
        }

        private string OfflineLink()
        {
            if (usb != null &&
                usb.Paths.Any(path => path.Connection == "receiver" && path.Reply == "unavailable") &&
                (String.IsNullOrEmpty(SelectedConnection) || SelectedConnection == "receiver"))
                return "Receiver present · no reply";
            return SelectedConnection == "wired" ? "Wired USB unavailable" : "No mouse data";
        }

        private static string UsbDeviceLocation(UsbDevice device)
        {
            string location = device.Port ?? "USB port unknown";
            return device.Code.HasValue && device.Code != 0 ? location + ", Code " + device.Code : location;
        }

        private static string SummarizeUsbPath(UsbPath path)
        {
            string friendly = path.Connection == "wired" ? "Wired 00E7" : "Receiver 00E8";
            string detection = path.Devices == null ? "Windows detection unknown" : path.Devices.Length == 0
                ? "not detected by Windows" : String.Join("; ", path.Devices.Select(UsbDeviceLocation));
            string hid = path.HidCount == 0 ? "no HID control" : path.HidCount == 1 ? "HID control present"
                : path.HidCount.HasValue ? path.HidCount + " HID controls" : "HID detection unknown";
            string reply = path.Reply == "responsive" ? " · mouse replied" : path.Reply == "unavailable"
                ? " · settings probe did not answer (" + path.Detail + ")" : "";
            return friendly + " · " + detection + " · " + hid + reply;
        }

        private void ShowUsb(UsbInventory inventory)
        {
            usb = inventory;
            var rows = UsbRows(inventory);
            Text("UsbStatus").Text = String.Join(Environment.NewLine, rows);
            string logText = String.Join(" | ", rows);
            if (logText != previousUsb)
            {
                Log("USB", logText);
                previousUsb = logText;
            }
        }

        private static List<string> UsbRows(UsbInventory inventory)
        {
            var rows = inventory.Paths.Select(SummarizeUsbPath).ToList();
            foreach (UsbDevice device in inventory.Unknown)
                rows.Add("Unidentified USB device · " + UsbDeviceLocation(device));
            if (!String.IsNullOrEmpty(inventory.Error))
                rows.Add(inventory.Error);
            return rows;
        }

        private async Task AdvanceReconnectTest()
        {
            if (refreshing || traceTask != null || closed)
                return;
            var previous = usb;
            await RunDevice("usb", null, null, false);
            if (closed)
                return;
            if (ReferenceEquals(previous, usb) || !ReconnectTest.HasInventory(usb))
            {
                Text("ReconnectStatus").Text = "Windows USB inventory was unavailable. Try this step again.";
                return;
            }

            if (reconnectBefore == null)
            {
                reconnectBefore = usb;
                LogReconnectSample("Before unplugging", usb);
                Button("ReconnectButton").Content = "Mark _removed";
                Button("CancelReconnect").Visibility = Visibility.Visible;
                Text("ReconnectStatus").Text = "Unplug the cable at the mouse, wait five seconds, then press Alt+R or select Mark removed.";
                return;
            }
            if (reconnectUnplugged == null)
            {
                reconnectUnplugged = usb;
                LogReconnectSample("Cable removed", usb);
                Button("ReconnectButton").Content = "Check _reconnected";
                Text("ReconnectStatus").Text = "Plug the cable back into the mouse, wait five seconds, then press Alt+R or select Check reconnected.";
                return;
            }

            UsbInventory after = usb;
            LogReconnectSample("After reconnecting", after);
            UsbPath probe = null;
            var wired = after.Paths.First(path => path.Connection == "wired");
            var removedWired = reconnectUnplugged.Paths.First(path => path.Connection == "wired");
            if (wired.HidCount > 0 && wired.Devices.Length > 0 && removedWired.Devices.Length == 0)
            {
                refreshing = true;
                UpdateControls();
                try
                {
                    var result = await Task.Run(() => CallBackend(BackendArguments("status", "wired")));
                    if (result.Usb != null)
                        probe = result.Usb.Paths.First(path => path.Connection == "wired");
                    if (!String.IsNullOrEmpty(result.Error))
                        Log("Reconnect", "Wired probe: " + result.Error);
                }
                catch (Exception error)
                {
                    Log("Reconnect", "Wired probe: " + error.Message);
                }
                finally
                {
                    refreshing = false;
                    if (!closed)
                        UpdateControls();
                }
            }
            if (!closed)
                CompleteReconnectTest(ReconnectTest.Compare(reconnectBefore, reconnectUnplugged, after, probe));
        }

        private void LogReconnectSample(string step, UsbInventory inventory)
        {
            Log("Reconnect", step + " · " + String.Join(" | ", UsbRows(inventory)));
        }

        private void CompleteReconnectTest(string result)
        {
            Log("Reconnect", result);
            Text("ReconnectStatus").Text = result;
            Button("ReconnectButton").Content = "_Reconnect test";
            Button("CancelReconnect").Visibility = Visibility.Collapsed;
            reconnectBefore = null;
            reconnectUnplugged = null;
        }

        internal static string WheelName(int mode) { return mode >= 0 && mode < Wheels.Length ? Wheels[mode] : "Unknown"; }
        internal static string Assist(int toggle, int level) { return (toggle == 1 ? "On" : (toggle == 0 ? "Off" : "Unknown")) + " / " + level; }
        internal static string CycleName(int mask)
        {
            return mask >= 1 && mask <= 7
                ? String.Join(", ", Wheels.Where((mode, index) => (mask & (1 << index)) != 0)) : "Unknown";
        }
        private static string DeviceMode(int mode) { return mode == 3 ? "Driver mode" : mode == 0 ? "Normal mode" : "Mode 0x" + mode.ToString("X2"); }
        private static string ConnectionName(string connection) { return connection == "wired" ? "Wired USB" : "2.4 GHz"; }
        private static string Describe(DeviceReply result)
        {
            return ConnectionName(result.Connection) + " | slot " + result.Slot + " | " + DeviceMode(result.Mode) +
                " | " + WheelName(result.Live[0]) + " | acceleration " + Assist(result.Live[1], result.Live[2]) +
                " | Smart-Reel " + Assist(result.Live[3], result.Live[4]) + " | cycle " + CycleName(result.Live[5]);
        }

        private string Tag(string name)
        {
            var item = Combo(name).SelectedItem as ComboBoxItem;
            return item == null || item.Tag == null ? "" : (string)item.Tag;
        }
        private static string Number(int number) { return number.ToString(CultureInfo.InvariantCulture); }
        private T Find<T>(string name) where T : class { return (T)Window.FindName(name); }
        private TextBlock Text(string name) { return Find<TextBlock>(name); }
        private ComboBox Combo(string name) { return Find<ComboBox>(name); }
        private ListBox List(string name) { return Find<ListBox>(name); }
        private DataGrid Grid(string name) { return Find<DataGrid>(name); }
        private CheckBox Check(string name) { return Find<CheckBox>(name); }
        private Button Button(string name) { return Find<Button>(name); }

        private static string JoinArguments(IEnumerable<string> arguments) { return String.Join(" ", arguments.Select(QuoteArgument)); }
        private static string QuoteArgument(string argument)
        {
            // The Windows command line doubles trailing backslashes in quoted arguments.
            var escaped = new StringBuilder("\"");
            int slashes = 0;
            foreach (char character in argument)
            {
                if (character == '\\')
                {
                    slashes++;
                    continue;
                }
                escaped.Append('\\', character == '"' ? 2 * slashes + 1 : slashes).Append(character);
                slashes = 0;
            }
            return escaped.Append('\\', 2 * slashes).Append('"').ToString();
        }

        private static void VerifyReconnectClassification()
        {
            var unknown = new UsbDevice { Code = 43, Port = "port 9, hub 3" };
            var absent = UsbSample(false);
            var stableError = UsbSample(false, unknown);
            var wired = UsbSample(true);
            string stable = ReconnectTest.Compare(stableError, stableError, stableError, null);
            string returning = ReconnectTest.Compare(stableError, absent, stableError, null);
            string newlyPresent = ReconnectTest.Compare(absent, absent, stableError, null);
            string verified = ReconnectTest.Compare(wired, absent, wired, new UsbPath { Reply = "responsive" });
            string neverRemoved = ReconnectTest.Compare(wired, wired, wired, new UsbPath { Reply = "responsive" });
            if (!stable.Contains("stayed present") || !returning.Contains("disappeared and returned") ||
                !newlyPresent.Contains("appeared after reconnect") || !verified.Contains("the mouse replied") ||
                !neverRemoved.Contains("still saw a wired V3 Pro"))
                throw new InvalidOperationException("Reconnect test did not classify the sample USB transitions correctly.");
        }

        private static UsbInventory UsbSample(bool wired, params UsbDevice[] unknown)
        {
            var devices = wired ? new[] { new UsbDevice { Code = 0, Port = "port 5, hub 3" } } : new UsbDevice[0];
            return new UsbInventory
            {
                Paths = new[] { new UsbPath { Connection = "wired", Devices = devices, HidCount = devices.Length } },
                Unknown = unknown
            };
        }

        internal void ConfigureSmoke(string directory, bool usbOnly)
        {
            smoke = true;
            Window.ShowActivated = false;
            Window.ShowInTaskbar = false;
            Window.Opacity = 0;
            Window.Loaded += async delegate
            {
                try
                {
                    await RunDevice("usb", null, null, false);
                    if (usb == null || usb.Paths.Length != 2 || !Text("UsbStatus").Text.Contains("Wired 00E7"))
                        throw new InvalidOperationException("Missing Windows USB path inventory.");
                    await RunDevice("snapshot", null, null, false);
                    if (!usbOnly && (current == null || profiles.Length == 0))
                        throw new InvalidOperationException(lastError ?? "Missing connected device and profile inventory.");
                    VerifyReconnectClassification();
                    await AdvanceReconnectTest();
                    await AdvanceReconnectTest();
                    await AdvanceReconnectTest();
                    if (reconnectBefore != null || !activity.Any(line => line.Contains("Before unplugging")) ||
                        !activity.Any(line => line.Contains("Cable removed")) ||
                        !activity.Any(line => line.Contains("After reconnecting")))
                        throw new InvalidOperationException("The reconnect test did not report all three steps.");
                    if (!RawMouse.Decode(0x0403, -120).SequenceEqual(new[] { "Left down", "Left up", "Vertical wheel -120" }))
                        throw new InvalidOperationException("Raw input flags were decoded incorrectly.");
                    ToggleInput();
                    if (input == null)
                        throw new InvalidOperationException("Failed to register the raw mouse input test.");
                    var measurement = new WheelMeasurement();
                    measurement.Add(120, 0);
                    measurement.Add(-60, Stopwatch.Frequency / 2);
                    if (measurement.ReportCount != 2 || measurement.NetDelta != 60 ||
                        measurement.MinDelta != -60 || measurement.MaxDelta != 120 || measurement.ElapsedMilliseconds != 500)
                        throw new InvalidOperationException("Wheel measurement did not preserve signed raw deltas.");
                    measurement.Reset();
                    if (measurement.ReportCount != 0 || measurement.NetDelta != 0)
                        throw new InvalidOperationException("Wheel measurement was not reset between trials.");
                    ToggleInput();
                    if (input != null)
                        throw new InvalidOperationException("Failed to stop the mouse input test.");
                    if (!usbOnly)
                    {
                        await RunDevice("binding", 0x40, null, false);
                        if (!Text("BindingInfo").Text.Contains("Live"))
                            throw new InvalidOperationException("Missing live binding.");
                        await RunDevice("v2", null, null, false);
                        if (!activity.Any(line => line.Contains("V2 wheel list")))
                            throw new InvalidOperationException("Missing V2 probe result.");
                        await RunDevice("power", null, null, false);
                        if (!activity.Any(line => line.Contains("[Power]")))
                            throw new InvalidOperationException("Missing battery and idle timer readback.");
                        await RunDevice("performance", null, null, false);
                        if (dpiStages.Count == 0 || !performanceSlot.HasValue || !Text("DpiSummary").Text.Contains("DPI"))
                            throw new InvalidOperationException("Missing DPI, polling, and idle readback.");
                    }
                    var tab = Find<TabControl>("Tabs");
                    var visual = (FrameworkElement)Window.Content;
                    for (int i = 0; i < tab.Items.Count; i++)
                    {
                        tab.SelectedIndex = i;
                        visual.UpdateLayout();
                        var image = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        image.Render(visual);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        using (var stream = File.Create(Path.Combine(directory, "tab-" + i + ".png")))
                            encoder.Save(stream);
                    }
                    File.WriteAllText(Path.Combine(directory, "passed.txt"), usbOnly
                        ? "GUI logged both USB paths, completed the three-step reconnect workflow, and passed the simulated transition cases."
                        : "GUI loaded all tabs, registered raw input, and read USB, wheel, profiles, bindings, V2 probe, power, and performance data.");
                    Application.Current.Shutdown(0);
                }
                catch (Exception error)
                {
                    File.WriteAllText(Path.Combine(directory, "error.txt"), error.ToString());
                    Application.Current.Shutdown(1);
                }
            };
        }
    }
}
