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
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    public sealed class ButtonApplyReport
    {
        public int? Bank { get; set; }
        public int? AppliedCount { get; set; }
        public int? SkippedCount { get; set; }
        public int? LiveSyncedCount { get; set; }
        public string[] Warnings { get; set; }
        public object Failed { get; set; }
        public object RolledBack { get; set; }
        public object[] RollbackErrors { get; set; }
    }

    public sealed class BankChoice
    {
        public int? Bank { get; set; }
        public string Label { get; set; }
        public override string ToString() { return Label; }
    }

    public sealed class LocalProfileItem
    {
        public LocalProfileData Data { get; set; }
        public string Id { get { return Data == null ? "" : Data.Id; } }
        public string Summary
        {
            get
            {
                if (Data == null)
                    return "";
                int count = Data.Buttons == null ? 0 : Data.Buttons.Length;
                string bank = Data.SourceBank.HasValue
                    ? (Data.SourceBank.Value == 0 ? "Live bank 0" : "Slot " + Data.SourceBank.Value)
                    : "Imported";
                string updated = FormatTimestamp(Data.UpdatedAt);
                return Data.Name + "  ·  " + bank + "  ·  " + count + " entries" +
                    (String.IsNullOrEmpty(updated) ? "" : "  ·  " + updated);
            }
        }
        private static string FormatTimestamp(string iso)
        {
            DateTime dt;
            if (!String.IsNullOrEmpty(iso) && DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return "";
        }
    }

    internal struct ButtonLayerKey : IEquatable<ButtonLayerKey>
    {
        public int ButtonId;
        public int Layer;
        public ButtonLayerKey(int buttonId, int layer) { ButtonId = buttonId; Layer = layer; }
        public bool Equals(ButtonLayerKey other) { return ButtonId == other.ButtonId && Layer == other.Layer; }
        public override bool Equals(object obj) { return obj is ButtonLayerKey && Equals((ButtonLayerKey)obj); }
        public override int GetHashCode() { return (ButtonId * 397) ^ Layer; }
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
        public ButtonMapData ButtonMap { get; set; }
        public ButtonApplyReport ButtonReport { get; set; }
        public LocalProfileData[] LocalProfiles { get; set; }
        public LocalProfileData LocalProfile { get; set; }
    }

    internal static class Program
    {
        private static readonly string DiagLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Naga Desk", "nagadesk.log");

        internal static void WriteDiagLog(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagLogPath));
                File.AppendAllText(DiagLogPath,
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch (Exception) { }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool isSmoke = args.Length == 2 && args[0].StartsWith("--smoke", StringComparison.Ordinal);
            Mutex singleInstance = null;
            EventWaitHandle activateEvent = null;
            bool ownsMutex = false;
            Dashboard controller = null;
            try
            {
                if (!isSmoke)
                {
                    bool createdNew;
                    singleInstance = new Mutex(true, "Local\\NagaDeskSingleInstance", out createdNew);
                    ownsMutex = createdNew;
                    activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NagaDeskActivateEvent");
                    if (!createdNew)
                    {
                        activateEvent.Set();
                        return 0;
                    }
                    WriteDiagLog("App starting (pid=" + Process.GetCurrentProcess().Id + ").");
                }

                var app = new Application();
                if (!isSmoke)
                {
                    app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
                    {
                        WriteDiagLog("DispatcherUnhandledException: " + e.Exception);
                        if (controller != null)
                        {
                            try { controller.SetStatus(e.Exception.Message, true); }
                            catch (Exception) { }
                        }
                        e.Handled = true;
                    };
                    AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                    {
                        WriteDiagLog("AppDomain UnhandledException: " + e.ExceptionObject);
                        if (controller != null)
                            controller.EmergencyCleanup();
                    };
                    TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
                    {
                        WriteDiagLog("UnobservedTaskException: " + e.Exception);
                        e.SetObserved();
                    };
                }

                using (Stream design = Assembly.GetExecutingAssembly().GetManifestResourceStream("NagaDesk.xaml"))
                {
                    controller = new Dashboard((Window)XamlReader.Load(design), activateEvent);
                    if (isSmoke)
                        controller.ConfigureSmoke(args[1], args[0] == "--smoke-usb");
                    return app.Run(controller.Window);
                }
            }
            catch (Exception error)
            {
                WriteDiagLog("Main exception: " + error);
                if (controller != null)
                    controller.EmergencyCleanup();
                if (isSmoke)
                    File.WriteAllText(Path.Combine(args[1], "error.txt"), error.ToString());
                else
                    MessageBox.Show(error.Message, "Naga Desk", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            finally
            {
                if (activateEvent != null)
                {
                    try { activateEvent.Dispose(); }
                    catch (Exception) { }
                }
                if (singleInstance != null)
                {
                    if (ownsMutex)
                    {
                        try { singleInstance.ReleaseMutex(); }
                        catch (Exception) { }
                    }
                    try { singleInstance.Dispose(); }
                    catch (Exception) { }
                }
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
        private static readonly Brush DeepAccent = new SolidColorBrush(Color.FromRgb(6, 90, 82));
        private static readonly Brush LineBrush = new SolidColorBrush(Color.FromRgb(214, 228, 227));
        private static readonly Brush AmberBg = new SolidColorBrush(Color.FromRgb(255, 248, 235));
        private static readonly Brush AmberBorder = new SolidColorBrush(Color.FromRgb(217, 155, 56));
        private static readonly Brush AmberInk = new SolidColorBrush(Color.FromRgb(138, 86, 0));
        private static readonly Brush StoppedBg = new SolidColorBrush(Color.FromRgb(237, 244, 244));
        private const string LeftClickRaw = "01010100000000";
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
        private bool inputTestActive;
        private readonly WheelMeasurement wheelMeasurement = new WheelMeasurement();
        private Task traceTask;
        private string traceId;
        private string traceLabel;
        private string traceMarker;
        private bool stopping;
        private bool smoke;
        private bool closed;

        // Staged scroll & tray state
        private ScrollConfig scrollConfig;
        private ScrollHookHost scrollHost;
        private readonly ObservableCollection<ScrollStage> scrollStages = new ObservableCollection<ScrollStage>();
        private readonly DispatcherTimer scrollHudTimer;
        private TrayHelper trayHelper;
        private bool syncingScrollUi;
        private bool exitingApp;
        private readonly EventHandler processExitHandler;
        private readonly EventWaitHandle activateEvent;
        private readonly ManualResetEvent stopActivateWait = new ManualResetEvent(false);
        private Thread activateListener;
        private static readonly int[] CurveSampleTicks = { 1, 2, 5, 8, 9, 12, 16, 20, 28, 40 };
        private static readonly string[] ScrollPresetNames = { "Precision Staged", "Gentle Reading", "Code & Logs Turbo", "Fixed 1-Line" };

        // Buttons tab state
        private ButtonMapData buttonMap;
        private string buttonMapConnection;
        private int? buttonMapActiveSlot;
        private int? buttonMapMode;
        private bool buttonMapStale;
        private bool buttonsAutoLoaded;
        private bool localProfilesLoaded;
        private int activeButtonLayer;
        private string activeButtonView = "all";
        private int? selectedButtonId;
        private readonly Dictionary<int, Border> buttonTiles = new Dictionary<int, Border>();
        private readonly Dictionary<ButtonLayerKey, string> pendingEdits = new Dictionary<ButtonLayerKey, string>();
        private readonly ObservableCollection<string> pendingDiffLines = new ObservableCollection<string>();
        private readonly ObservableCollection<LocalProfileItem> localProfiles = new ObservableCollection<LocalProfileItem>();
        private bool editingEditor;
        private bool updatingBankPicker;
        private BankChoice lastBankChoice;
        private int? loadedCustomMediaUsage;

        internal Window Window { get; private set; }

        internal Dashboard(Window window, EventWaitHandle activateEvent = null)
        {
            Window = window;
            this.activateEvent = activateEvent;
            if (activateEvent != null)
            {
                activateListener = new Thread((ThreadStart)delegate
                {
                    WaitHandle[] handles = { this.activateEvent, stopActivateWait };
                    while (true)
                    {
                        int idx;
                        try { idx = WaitHandle.WaitAny(handles); }
                        catch (ObjectDisposedException) { break; }
                        if (idx != 0)
                            break;
                        try { Window.Dispatcher.BeginInvoke(new Action(RestoreFromTray)); }
                        catch (Exception) { break; }
                    }
                }) { IsBackground = true, Name = "NagaDeskActivateListener" };
                activateListener.Start();
            }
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
            InitializeButtonsTabControls();
            scrollConfig = ScrollConfig.Load(ScrollConfig.DefaultConfigPath());
            if (scrollConfig == null)
                scrollConfig = ScrollConfig.CreatePreset("Precision Staged");
            scrollConfig.Normalize();
            scrollHost = new ScrollHookHost(scrollConfig);
            processExitHandler = delegate
            {
                try
                {
                    if (scrollHost != null)
                        scrollHost.Dispose();
                }
                catch (Exception) { }
            };
            AppDomain.CurrentDomain.ProcessExit += processExitHandler;
            trayHelper = new TrayHelper();
            trayHelper.OpenRequested += delegate
            {
                Window.Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            };
            trayHelper.ToggleScrollRequested += delegate
            {
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (closed)
                        return;
                    CheckBox toggle = Check("StagedScrollToggle");
                    toggle.IsChecked = !(toggle.IsChecked == true);
                    HandleStagedScrollToggleChanged();
                }));
            };
            trayHelper.ExitRequested += delegate
            {
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    exitingApp = true;
                    Window.Close();
                }));
            };
            scrollHudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            scrollHudTimer.Tick += delegate
            {
                if (!closed && Window.Visibility == Visibility.Visible &&
                    (scrollHost.IsRunning || ReferenceEquals(Find<TabControl>("Tabs").SelectedItem, Find<TabItem>("StagedScrollTab"))))
                    RefreshScrollHud();
            };
            InitializeStagedScrollTab();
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
                if (scrollConfig.Enabled)
                    StartScrollHost();
                scrollHudTimer.Start();
                LoadCaptureHistory();
                await RunDevice("snapshot", null, null, false);
                if (!closed)
                    timer.Start();
            };
            Window.StateChanged += delegate
            {
                if (!smoke && !exitingApp && Window.WindowState == WindowState.Minimized &&
                    scrollConfig != null && scrollConfig.MinimizeToTray && scrollHost != null && scrollHost.IsRunning)
                {
                    Program.WriteDiagLog("Window minimized -> hiding to system tray.");
                    Window.Hide();
                    trayHelper.Show("Naga Desk \u2014 Staged Scroll Active", true, true);
                }
            };
            Window.Closing += delegate
            {
                if (!smoke)
                    Program.WriteDiagLog("Window closing.");
            };
            Window.Closed += delegate
            {
                if (!smoke)
                    Program.WriteDiagLog("Window closed.");
                closed = true;
                timer.Stop();
                usbDebounce.Stop();
                traceTimer.Stop();
                scrollHudTimer.Stop();
                try { stopActivateWait.Set(); }
                catch (ObjectDisposedException) { }
                if (activateListener != null)
                {
                    try { activateListener.Join(500); }
                    catch (Exception) { }
                    activateListener = null;
                }
                try { stopActivateWait.Dispose(); }
                catch (Exception) { }
                EmergencyCleanup();
                AppDomain.CurrentDomain.ProcessExit -= processExitHandler;
                if (trayHelper != null)
                {
                    try { trayHelper.Dispose(); }
                    catch (Exception) { }
                }
                if (input != null)
                {
                    try { input.Dispose(); }
                    catch (Win32Exception) { }
                    input = null;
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
                if (inputTestActive)
                    SetStatus("Test area focused. Press a mouse button that sends a key.", false);
            };
            Button("KeyPad").PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!inputTestActive || !Button("KeyPad").IsKeyboardFocused || args.Key == Key.Tab)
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
            WireButtonsTabEvents();
            WireStagedScrollEvents();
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
            if (!smoke && !closed && current != null && !buttonsAutoLoaded && buttonMap == null &&
                ReferenceEquals(Find<TabControl>("Tabs").SelectedItem, Find<TabItem>("ButtonsTab")) &&
                !refreshing && traceTask == null)
                await LoadButtonMapAsync();
        }

        private DeviceReply CallBackend(List<string> arguments, int timeoutMs = 16000)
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
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    throw new TimeoutException("The mouse request timed out. Wake the mouse and refresh.");
                }
                string payload = stdout.GetAwaiter().GetResult();
                if (process.ExitCode != 0 || String.IsNullOrWhiteSpace(payload))
                    throw new InvalidOperationException("The device helper failed. " + stderr.GetAwaiter().GetResult().Trim());
                var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                return serializer.Deserialize<DeviceReply>(payload);
            }
        }

        private void ResetDetails()
        {
            profiles = new Profile[0];
            maximum = null;
            cycleDirty = false;
            Text("PowerInfo").Text = "Battery and sleep timer";
            UpdateButtonMapStaleState();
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
                RefreshBankPicker();
                UpdateButtonMapStaleState();
                RenderButtonsSummaryBadges();
                RenderButtonsBanners();
                if (scrollHost != null)
                    scrollHost.SetCurrentWheelMode(connected && current.Live != null && current.Live.Length > 0 ? current.Live[0] : -1);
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
            Button("KeyPad").IsEnabled = inputTestActive;
            Combo("TraceAction").IsEnabled = traceTask == null;
            Combo("TraceLength").IsEnabled = traceTask == null && Tag("TraceAction") != "probe";
            Button("TraceButton").IsEnabled = idle;
            Button("StopTrace").IsEnabled = traceTask != null && !stopping && Tag("TraceAction") != "probe";
            UpdateButtonsTabControls(idle, ready);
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
                if (inputTestActive)
                {
                    inputTestActive = false;
                    if (scrollHost != null)
                        scrollHost.SetRawInputObserver(null);
                    try
                    {
                        if (input != null)
                            input.Dispose();
                    }
                    finally
                    {
                        input = null;
                        Button("InputButton").Content = "Start input test";
                    }
                    Log("Wheel", wheelMeasurement.Summary());
                    Log("Input", "Input test stopped.");
                }
                else
                {
                    inputTestActive = true;
                    if (scrollHost != null && scrollHost.IsRunning)
                    {
                        if (input != null)
                        {
                            try { input.Dispose(); }
                            finally { input = null; }
                        }
                        scrollHost.SetRawInputObserver(OnHookRawNagaInput);
                    }
                    else
                    {
                        var source = (HwndSource)PresentationSource.FromVisual(Window);
                        input = new RawMouse(source, RecordInput, RecordVerticalWheel);
                    }
                    wheelMeasurement.Reset();
                    Text("WheelMeasurement").Text = wheelMeasurement.Summary();
                    Button("InputButton").Content = "Stop input test";
                    Log("Input", "Input test started. Mouse events are filtered to the Naga; key tests require focus.");
                    if (current != null)
                        Log("Input", "Last read before trial: " + Describe(current));
                }
            }
            catch (Exception error)
            {
                if (input == null && (scrollHost == null || !scrollHost.IsRunning))
                    inputTestActive = false;
                SetStatus(error.Message, true);
            }
            finally { UpdateControls(); }
        }

        private void OnHookRawNagaInput(ushort flags, short delta, long timestamp)
        {
            Window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (closed || !inputTestActive)
                    return;
                if ((flags & 0x0400) != 0)
                    RecordVerticalWheel(delta, timestamp);
                foreach (string item in RawMouse.Decode(flags, delta))
                    RecordInput(item);
            }));
        }

        private void RecordVerticalWheel(short delta)
        {
            RecordVerticalWheel(delta, Stopwatch.GetTimestamp());
        }

        private void RecordVerticalWheel(short delta, long timestamp)
        {
            wheelMeasurement.Add(delta, timestamp);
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
            if (ReferenceEquals(Find<TabControl>("Tabs").SelectedItem, Find<TabItem>("DiagnosticsTab")) && (category != "Input" || inputEvents % 4 == 1))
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

        internal void SetStatus(string message, bool error)
        {
            TextBlock text = Text("Status");
            text.Text = message;
            text.Foreground = error ? ErrorColor : Ink;
        }

        internal void EmergencyCleanup()
        {
            if (scrollHost != null)
            {
                try { scrollHost.SetRawInputObserver(null); }
                catch (Exception) { }
                try { scrollHost.Dispose(); }
                catch (Exception) { }
            }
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
                    ButtonCodec.VerifySelfTest();
                    ScrollEngine.VerifySelfTest();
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

        // ------------------------------------------------------------------
        // Buttons tab: initialization, wiring, state & backend workflows
        // ------------------------------------------------------------------

        private void InitializeButtonsTabControls()
        {
            List("PendingDiffList").ItemsSource = pendingDiffLines;
            List("LocalProfilesList").ItemsSource = localProfiles;
            Combo("EditorKeyCombo").ItemsSource = ButtonCodec.KeyOptions;
            Combo("EditorMouseCombo").ItemsSource = ButtonCodec.MouseChoices;
            Combo("EditorMediaCombo").ItemsSource = ButtonCodec.MediaChoices;
            Combo("EditorActionType").SelectedIndex = 0;
            Combo("EditorDpiOpCombo").SelectedIndex = 0;
            Combo("EditorProfileOpCombo").SelectedIndex = 0;
            Combo("EditorProfileSlotCombo").SelectedIndex = 0;
            Combo("EditorHypershiftCombo").SelectedIndex = 0;
            Combo("EditorDisabledCombo").SelectedIndex = 0;
            RefreshBankPicker();
            StyleLayerButtons();
            StyleViewButtons();
            UpdateEditorActionPanels();
            RenderButtonsSummaryBadges();
        }

        private void WireButtonsTabEvents()
        {
            Find<TabControl>("Tabs").SelectionChanged += async delegate(object sender, SelectionChangedEventArgs args)
            {
                if (smoke || closed || !ReferenceEquals(args.Source, Find<TabControl>("Tabs")))
                    return;
                if (ReferenceEquals(Find<TabControl>("Tabs").SelectedItem, Find<TabItem>("ButtonsTab")))
                {
                    if (!localProfilesLoaded)
                        await LoadLocalProfilesAsync();
                    if (!closed && current != null && !buttonsAutoLoaded && buttonMap == null && !refreshing && traceTask == null)
                        await LoadButtonMapAsync();
                }
            };
            Button("LayerStandardButton").Click += delegate { SetActiveLayer(0); };
            Button("LayerHypershiftButton").Click += delegate { SetActiveLayer(1); };
            Button("ViewAllButton").Click += delegate { SetActiveView("all"); };
            Button("ViewBodyButton").Click += delegate { SetActiveView("Top / Body"); };
            Button("View12PlateButton").Click += delegate { SetActiveView("12-Button Plate"); };
            Button("View6PlateButton").Click += delegate { SetActiveView("6-Button Plate"); };
            Button("View2PlateButton").Click += delegate { SetActiveView("2-Button Plate"); };
            Combo("ButtonBankPicker").SelectionChanged += async delegate { await HandleBankPickerChangedAsync(); };
            Button("ReadButtonsButton").Click += async delegate { await LoadButtonMapAsync(); };
            Button("ReloadStaleButtonsButton").Click += async delegate { await LoadButtonMapAsync(); };
            Button("ResetViewDefaultsButton").Click += delegate { StageViewDefaults(); };
            Button("OpenKeyTestButton").Click += delegate
            {
                Find<TabControl>("Tabs").SelectedItem = Find<TabItem>("DiagnosticsTab");
                if (!inputTestActive)
                    ToggleInput();
                Button("KeyPad").Focus();
            };
            Button("DiscardPendingButton").Click += delegate { DiscardAllPending(); };
            Button("ApplyPendingButton").Click += async delegate { await ApplyPendingButtonsAsync(); };

            Combo("EditorActionType").SelectionChanged += delegate
            {
                if (!editingEditor)
                {
                    UpdateEditorActionPanels();
                    UpdateEditorPreview();
                }
            };
            Find<TextBox>("EditorKeyCapture").PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                HandleKeyCapture(args);
            };
            Combo("EditorKeyCombo").SelectionChanged += delegate
            {
                if (!editingEditor)
                {
                    SyncKeyCaptureLabel();
                    UpdateEditorPreview();
                }
            };
            foreach (string modName in ModifierBoxNames())
            {
                Check(modName).Click += delegate
                {
                    if (!editingEditor)
                    {
                        SyncKeyCaptureLabel();
                        UpdateEditorPreview();
                    }
                };
            }
            Combo("EditorMouseCombo").SelectionChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Combo("EditorMediaCombo").SelectionChanged += delegate
            {
                if (!editingEditor)
                {
                    loadedCustomMediaUsage = null;
                    Text("EditorMediaHint").Visibility = Visibility.Collapsed;
                    UpdateEditorPreview();
                }
            };
            Find<Slider>("EditorRateSlider").ValueChanged += delegate
            {
                if (!editingEditor)
                {
                    editingEditor = true;
                    Find<TextBox>("EditorRateBox").Text = Number((int)Math.Round(Find<Slider>("EditorRateSlider").Value));
                    editingEditor = false;
                    UpdateEditorPreview();
                }
            };
            Find<TextBox>("EditorRateBox").TextChanged += delegate
            {
                if (!editingEditor)
                {
                    int rate;
                    if (Int32.TryParse(Find<TextBox>("EditorRateBox").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rate) &&
                        rate >= 1 && rate <= 255)
                    {
                        editingEditor = true;
                        Find<Slider>("EditorRateSlider").Value = rate;
                        editingEditor = false;
                    }
                    UpdateEditorPreview();
                }
            };
            Combo("EditorDpiOpCombo").SelectionChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Find<TextBox>("EditorClutchX").TextChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Find<TextBox>("EditorClutchY").TextChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Combo("EditorProfileOpCombo").SelectionChanged += delegate
            {
                if (!editingEditor)
                {
                    UpdateProfileSlotVisibility();
                    UpdateEditorPreview();
                }
            };
            Combo("EditorProfileSlotCombo").SelectionChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Combo("EditorHypershiftCombo").SelectionChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Combo("EditorDisabledCombo").SelectionChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };
            Find<TextBox>("EditorRawHexBox").TextChanged += delegate { if (!editingEditor) UpdateEditorPreview(); };

            Button("StageChangeButton").Click += delegate { StageSelectedButtonEdit(); };
            Button("RestoreDefaultButton").Click += delegate { StageSelectedButtonDefault(); };
            Button("RevertPendingButton").Click += delegate { RevertSelectedButtonPending(); };

            List("LocalProfilesList").SelectionChanged += delegate { UpdateControls(); };
            Button("SaveLocalProfileButton").Click += async delegate { await SaveLocalProfileAsync(); };
            Button("LoadLocalProfileButton").Click += async delegate { await LoadLocalProfileIntoPendingAsync(); };
            Button("CompareLocalProfileButton").Click += async delegate { await CompareLocalProfileAsync(); };
            Button("DeleteLocalProfileButton").Click += async delegate { await DeleteLocalProfileAsync(); };
            Button("ImportProfileButton").Click += async delegate { await ImportLocalProfileAsync(); };
            Button("ExportProfileButton").Click += async delegate { await ExportLocalProfileAsync(); };
            Button("CloseCompareButton").Click += delegate { Find<Border>("ProfileCompareBox").Visibility = Visibility.Collapsed; };
        }

        private static string[] ModifierBoxNames()
        {
            return new[] { "ModLCtrl", "ModLShift", "ModLAlt", "ModLWin", "ModRCtrl", "ModRShift", "ModRAlt", "ModRWin" };
        }

        private int? SelectedBankArg()
        {
            var choice = Combo("ButtonBankPicker").SelectedItem as BankChoice;
            return choice == null ? (int?)null : choice.Bank;
        }

        private int? EffectiveButtonBank()
        {
            if (buttonMap != null && buttonMap.Bank.HasValue)
                return buttonMap.Bank.Value;
            int? chosen = SelectedBankArg();
            if (chosen.HasValue)
                return chosen.Value;
            return current == null ? (int?)null : current.Slot;
        }

        private void RefreshBankPicker()
        {
            var picker = Combo("ButtonBankPicker");
            var oldChoice = picker.SelectedItem as BankChoice;
            int? oldBank = oldChoice != null ? oldChoice.Bank : (lastBankChoice != null ? lastBankChoice.Bank : (int?)null);
            var items = new List<BankChoice>();
            items.Add(new BankChoice
            {
                Bank = null,
                Label = current != null ? "Selected slot (" + current.Slot + ")" : "Selected slot"
            });
            items.Add(new BankChoice { Bank = 0, Label = "Live bank 0" });
            foreach (Profile p in profiles)
                items.Add(new BankChoice { Bank = p.Id, Label = "Slot " + p.Id + (String.IsNullOrEmpty(p.Name) ? "" : " · " + p.Name) });

            updatingBankPicker = true;
            try
            {
                picker.ItemsSource = items;
                BankChoice match = items.FirstOrDefault(x => x.Bank == oldBank) ?? items[0];
                picker.SelectedItem = match;
                lastBankChoice = match;
            }
            finally
            {
                updatingBankPicker = false;
            }
        }

        private async Task HandleBankPickerChangedAsync()
        {
            if (updatingBankPicker)
                return;
            var chosen = Combo("ButtonBankPicker").SelectedItem as BankChoice;
            if (chosen == null || (lastBankChoice != null && chosen.Bank == lastBankChoice.Bank))
                return;
            if (pendingEdits.Count > 0)
            {
                MessageBoxResult answer = MessageBox.Show(
                    Window,
                    "Discard " + pendingEdits.Count + " pending edit(s) and load " + chosen.Label + "?",
                    "Naga Desk",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    updatingBankPicker = true;
                    Combo("ButtonBankPicker").SelectedItem = lastBankChoice;
                    updatingBankPicker = false;
                    return;
                }
                pendingEdits.Clear();
            }
            lastBankChoice = chosen;
            if (current != null && !refreshing && traceTask == null && !closed)
                await LoadButtonMapAsync();
            else
                RenderAllButtonUi();
        }

        private void UpdateButtonMapStaleState()
        {
            if (buttonMap == null)
            {
                buttonMapStale = false;
                return;
            }
            buttonMapStale = current == null ||
                buttonMapConnection != current.Connection ||
                buttonMapActiveSlot != current.Slot ||
                buttonMapMode != current.Mode;
        }

        private void SetActiveLayer(int layer)
        {
            if (activeButtonLayer == layer)
                return;
            activeButtonLayer = layer;
            StyleLayerButtons();
            RenderAllButtonUi();
        }

        private void SetActiveView(string view)
        {
            if (activeButtonView == view)
                return;
            activeButtonView = view;
            StyleViewButtons();
            RebuildButtonMapTiles();
            UpdateControls();
        }

        private void StyleLayerButtons()
        {
            StyleToggleButton(Button("LayerStandardButton"), activeButtonLayer == 0);
            StyleToggleButton(Button("LayerHypershiftButton"), activeButtonLayer == 1);
        }

        private void StyleViewButtons()
        {
            StyleToggleButton(Button("ViewAllButton"), activeButtonView == "all");
            StyleToggleButton(Button("ViewBodyButton"), activeButtonView == "Top / Body");
            StyleToggleButton(Button("View12PlateButton"), activeButtonView == "12-Button Plate");
            StyleToggleButton(Button("View6PlateButton"), activeButtonView == "6-Button Plate");
            StyleToggleButton(Button("View2PlateButton"), activeButtonView == "2-Button Plate");
        }

        private static void StyleToggleButton(Button btn, bool active)
        {
            btn.Background = active ? Pale : Brushes.White;
            btn.BorderBrush = active ? Accent : Frame;
            btn.Foreground = active ? DeepAccent : Ink;
        }

        private async Task LoadButtonMapAsync()
        {
            if (refreshing || traceTask != null || closed)
                return;
            string connection = current != null ? current.Connection : SelectedConnection;
            int? bankArg = SelectedBankArg();
            var arguments = BackendArguments("buttons", connection);
            if (bankArg.HasValue)
                arguments.AddRange(new[] { "--bank", Number(bankArg.Value) });
            arguments.AddRange(new[] { "--layers", "0,1", "--include-live" });

            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 45000));
                if (closed)
                    return;
                if (result.Usb != null)
                    ShowUsb(result.Usb);
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                if (result.ButtonMap == null || result.ButtonMap.Buttons == null)
                    throw new InvalidOperationException("Incomplete button map response from mouse.");

                buttonMap = result.ButtonMap;
                buttonMapConnection = String.IsNullOrEmpty(result.Connection) ? connection : result.Connection;
                buttonMapActiveSlot = buttonMap.ActiveSlot ?? (current != null ? current.Slot : (int?)null);
                buttonMapMode = buttonMap.Mode ?? (current != null ? current.Mode : (int?)null);
                buttonMapStale = false;
                buttonsAutoLoaded = true;
                pendingEdits.Clear();

                if (!selectedButtonId.HasValue || !buttonMap.Buttons.Any(b => b.ButtonId == selectedButtonId.Value))
                    selectedButtonId = buttonMap.Buttons.Length > 0 ? (int?)buttonMap.Buttons[0].ButtonId : null;

                string bankDesc = buttonMap.Bank == 0 ? "Live bank 0" : "Slot " + buttonMap.Bank;
                Log("Buttons", "Read " + buttonMap.Buttons.Length + " buttons from " + bankDesc + " (" + ConnectionName(buttonMapConnection) + ").");
                SetStatus("Read " + buttonMap.Buttons.Length + " buttons from " + bankDesc + ".", false);
                RenderAllButtonUi();
            }
            catch (Exception error)
            {
                if (closed)
                    return;
                Log("Error", error.Message);
                SetStatus(error.Message, true);
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task ApplyPendingButtonsAsync()
        {
            if (refreshing || traceTask != null || closed || current == null || buttonMap == null || buttonMapStale || pendingEdits.Count == 0)
                return;
            if (WouldRemoveSoleLeftClick(null, null))
            {
                SetStatus("Cannot apply: bank must retain at least one Standard Left Click.", true);
                return;
            }
            int bank = buttonMap.Bank ?? current.Slot;
            var payloadButtons = pendingEdits.OrderBy(kv => kv.Key.Layer).ThenBy(kv => kv.Key.ButtonId)
                .Select(kv => new { ButtonId = kv.Key.ButtonId, Layer = kv.Key.Layer, Raw = kv.Value })
                .ToArray();
            string payloadJson = new JavaScriptSerializer().Serialize(new { Buttons = payloadButtons });
            string tempPath = Path.Combine(Path.GetTempPath(), "nagadesk-apply-" + Guid.NewGuid().ToString("N") + ".json");

            var arguments = BackendArguments("apply-buttons", current.Connection);
            arguments.AddRange(new[]
            {
                "--expected-mode", Number(current.Mode),
                "--expected-slot", Number(current.Slot),
                "--bank", Number(bank),
                "--payload-file", tempPath
            });

            refreshing = true;
            UpdateControls();
            try
            {
                File.WriteAllText(tempPath, payloadJson, new UTF8Encoding(false));
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 90000));
                if (closed)
                    return;
                if (result.Usb != null)
                    ShowUsb(result.Usb);

                LogButtonReport(result.ButtonReport);
                if (!String.IsNullOrEmpty(result.Error))
                {
                    string rollbackNote = FormatRollbackNote(result.ButtonReport);
                    throw new InvalidOperationException(result.Error + rollbackNote);
                }
                if (result.ButtonMap != null && result.ButtonMap.Buttons != null)
                {
                    buttonMap = result.ButtonMap;
                    buttonMapConnection = String.IsNullOrEmpty(result.Connection) ? current.Connection : result.Connection;
                    buttonMapActiveSlot = buttonMap.ActiveSlot ?? current.Slot;
                    buttonMapMode = buttonMap.Mode ?? current.Mode;
                    buttonMapStale = false;
                }
                pendingEdits.Clear();

                int applied = result.ButtonReport != null && result.ButtonReport.AppliedCount.HasValue ? result.ButtonReport.AppliedCount.Value : payloadButtons.Length;
                int skipped = result.ButtonReport != null && result.ButtonReport.SkippedCount.HasValue ? result.ButtonReport.SkippedCount.Value : 0;
                int synced = result.ButtonReport != null && result.ButtonReport.LiveSyncedCount.HasValue ? result.ButtonReport.LiveSyncedCount.Value : 0;
                string summary = "Applied " + applied + " button change(s)" +
                    (synced > 0 ? ", synced " + synced + " to live bank 0" : "") +
                    (skipped > 0 ? ", " + skipped + " unchanged" : "") + " and verified.";
                Log("Buttons", summary);
                SetStatus(summary, false);
                RenderAllButtonUi();
            }
            catch (Exception error)
            {
                if (closed)
                    return;
                Log("Error", error.Message);
                SetStatus(error.Message, true);
                RenderAllButtonUi();
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private void LogButtonReport(ButtonApplyReport report)
        {
            if (report == null)
                return;
            if (report.Warnings != null)
                foreach (string w in report.Warnings)
                    if (!String.IsNullOrEmpty(w))
                        Log("Buttons", "Warning: " + w);
            if (report.RollbackErrors != null)
                foreach (object err in report.RollbackErrors)
                    if (err != null)
                        Log("Buttons", "Rollback error: " + err);
        }

        private static string FormatRollbackNote(ButtonApplyReport report)
        {
            if (report == null)
                return "";
            bool rolledBack = report.RolledBack is bool && (bool)report.RolledBack;
            if (rolledBack)
                return " Hardware changes were rolled back.";
            if (report.RollbackErrors != null && report.RollbackErrors.Length > 0)
                return " Rollback reported errors (see Activity log).";
            return "";
        }

        private void RenderAllButtonUi()
        {
            RenderButtonsSummaryBadges();
            RenderButtonsBanners();
            RenderPendingBar();
            RebuildButtonMapTiles();
            LoadSelectedButtonIntoEditor();
            UpdateControls();
        }

        private void RenderButtonsSummaryBadges()
        {
            if (buttonMap == null || buttonMap.Buttons == null)
            {
                Text("ButtonsSlotBadge").Text = current == null ? "Not connected" : "Slot " + current.Slot + " · Not read";
                Text("ButtonsCustomBadge").Text = "0 custom";
                Find<Border>("ButtonsMismatchPill").Visibility = Visibility.Collapsed;
                return;
            }
            string bankText = buttonMap.Bank == 0 ? "Live bank 0" : "Slot " + buttonMap.Bank;
            int modeVal = buttonMap.Mode ?? (current != null ? current.Mode : 0);
            Text("ButtonsSlotBadge").Text = bankText + " · " + DeviceMode(modeVal);

            int customCount = 0;
            int mismatchCount = 0;
            foreach (ButtonInfo b in buttonMap.Buttons)
            {
                foreach (int layer in new[] { 0, 1 })
                {
                    ButtonLayerState ls = b.Layer(layer);
                    if (ls == null) continue;
                    if (ls.IsDefault == false) customCount++;
                    if (ls.MatchesLive == false) mismatchCount++;
                }
            }
            Text("ButtonsCustomBadge").Text = customCount + " custom (both layers)";
            Find<Border>("ButtonsMismatchPill").Visibility = mismatchCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            Text("ButtonsMismatchBadge").Text = mismatchCount + (mismatchCount == 1 ? " live diff" : " live diffs");
        }

        private void RenderButtonsBanners()
        {
            bool driverMode = (current != null && current.Mode == 3) || (buttonMap != null && buttonMap.Mode == 3);
            Find<Border>("DriverModeBanner").Visibility = driverMode ? Visibility.Visible : Visibility.Collapsed;

            int layerMismatch = 0;
            int totalMismatch = 0;
            if (buttonMap != null && buttonMap.Buttons != null)
            {
                foreach (ButtonInfo b in buttonMap.Buttons)
                {
                    ButtonLayerState std = b.Standard;
                    ButtonLayerState hyp = b.Hypershift;
                    if (std != null && std.MatchesLive == false)
                    {
                        totalMismatch++;
                        if (activeButtonLayer == 0) layerMismatch++;
                    }
                    if (hyp != null && hyp.MatchesLive == false)
                    {
                        totalMismatch++;
                        if (activeButtonLayer == 1) layerMismatch++;
                    }
                }
            }
            if (totalMismatch > 0 && buttonMap != null && buttonMap.Bank != 0)
            {
                Find<Border>("MismatchBanner").Visibility = Visibility.Visible;
                Text("MismatchBannerText").Text = "Slot ≠ Live mismatch: " + totalMismatch + " binding(s) in bank " + buttonMap.Bank +
                    " differ from Live bank 0 (" + layerMismatch + " on current layer). Select any amber tile to compare Slot vs Live bank 0.";
            }
            else
                Find<Border>("MismatchBanner").Visibility = Visibility.Collapsed;

            Find<Border>("StaleButtonsBanner").Visibility = buttonMap != null && buttonMapStale ? Visibility.Visible : Visibility.Collapsed;
            if (buttonMap != null && buttonMapStale)
            {
                Text("StaleButtonsText").Text = current == null
                    ? "Mouse connection was lost or reset. Reconnect and reload buttons."
                    : "Active mouse state changed (" + ConnectionName(current.Connection) + ", Slot " + current.Slot + ", " + DeviceMode(current.Mode) + "). Reload before applying.";
            }

            if (buttonMap != null && buttonMap.Warnings != null)
            {
                var nonDriver = buttonMap.Warnings.Where(w => !String.IsNullOrEmpty(w) && !w.StartsWith("Driver mode:", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (nonDriver.Length > 0)
                {
                    Find<Border>("ButtonsWarningBanner").Visibility = Visibility.Visible;
                    Text("ButtonsWarningText").Text = String.Join(Environment.NewLine, nonDriver);
                }
                else
                    Find<Border>("ButtonsWarningBanner").Visibility = Visibility.Collapsed;
            }
            else
                Find<Border>("ButtonsWarningBanner").Visibility = Visibility.Collapsed;
        }

        private void RenderPendingBar()
        {
            pendingDiffLines.Clear();
            if (pendingEdits.Count == 0 || buttonMap == null || buttonMap.Buttons == null)
            {
                Find<Border>("PendingChangesBar").Visibility = Visibility.Collapsed;
                Find<TextBlock>("PendingLeftClickError").Visibility = Visibility.Collapsed;
                return;
            }
            Find<Border>("PendingChangesBar").Visibility = Visibility.Visible;
            Text("PendingSummaryText").Text = pendingEdits.Count + (pendingEdits.Count == 1 ? " pending edit" : " pending edits");

            int bank = buttonMap.Bank ?? 0;
            bool mirrorsLive = current != null && bank != 0 && bank == current.Slot;
            Text("PendingTargetHint").Text = bank == 0
                ? "Target: Live bank 0 only (unsaved onboard slot remains unchanged)."
                : (mirrorsLive
                    ? "Target: Slot " + bank + " (will also mirror to Live bank 0 and verify)."
                    : "Target: Slot " + bank + " (inactive slot; Live bank 0 remains unchanged).");

            var byId = buttonMap.Buttons.ToDictionary(b => b.ButtonId);
            foreach (KeyValuePair<ButtonLayerKey, string> kv in pendingEdits.OrderBy(e => e.Key.Layer).ThenBy(e => e.Key.ButtonId))
            {
                ButtonInfo info;
                string btnName = byId.TryGetValue(kv.Key.ButtonId, out info) ? info.Title : "Button 0x" + kv.Key.ButtonId.ToString("X2");
                string layerName = kv.Key.Layer == 1 ? "Hypershift" : "Standard";
                ButtonLayerState ls = info == null ? null : info.Layer(kv.Key.Layer);
                string beforeLabel = ls != null && !String.IsNullOrEmpty(ls.Label) ? ls.Label : "—";
                string afterLabel = ButtonCodec.Describe(kv.Value);
                pendingDiffLines.Add(btnName + " [" + layerName + "]: " + beforeLabel + "  ->  " + afterLabel + "  (" + kv.Value + ")");
            }

            bool noLeftClick = WouldRemoveSoleLeftClick(null, null);
            var errText = Find<TextBlock>("PendingLeftClickError");
            if (noLeftClick)
            {
                errText.Text = "Blocked by safeguard: at least one button on Standard layer must remain Left Click.";
                errText.Visibility = Visibility.Visible;
            }
            else
                errText.Visibility = Visibility.Collapsed;
        }

        private void RebuildButtonMapTiles()
        {
            var host = Find<StackPanel>("ButtonMapHost");
            host.Children.Clear();
            buttonTiles.Clear();
            if (buttonMap == null || buttonMap.Buttons == null || buttonMap.Buttons.Length == 0)
            {
                Text("ButtonMapHeading").Text = "Button map";
                Text("ButtonMapSubtitle").Text = current == null
                    ? "Connect the mouse and click Read from mouse."
                    : "Click Read from mouse to load all " + (activeButtonLayer == 1 ? "Hypershift" : "Standard") + " button bindings.";
                return;
            }

            string bankName = buttonMap.Bank == 0 ? "Live bank 0" : "Slot " + buttonMap.Bank;
            string layerName = activeButtonLayer == 1 ? "Hypershift" : "Standard";
            Text("ButtonMapHeading").Text = bankName + " · " + layerName + " layer";
            Text("ButtonMapSubtitle").Text = "Click any control to inspect hardware readback and stage changes.";

            var sections = new[] { "Top / Body", "12-Button Plate", "6-Button Plate", "2-Button Plate", "Other" };
            foreach (string section in sections)
            {
                if (activeButtonView != "all" && activeButtonView != section)
                    continue;
                List<ButtonInfo> items = buttonMap.Buttons
                    .Where(b => String.Equals(b.Group ?? "Other", section, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(b => b.PlateOrder ?? b.ButtonId)
                    .ThenBy(b => b.ButtonId)
                    .ToList();
                if (items.Count == 0)
                    continue;

                host.Children.Add(new TextBlock
                {
                    Text = section,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Muted,
                    Margin = new Thickness(4, host.Children.Count == 0 ? 2 : 12, 4, 4)
                });

                if (section == "Top / Body")
                    host.Children.Add(BuildBodyLayout(items));
                else if (section == "12-Button Plate")
                    host.Children.Add(BuildUniformPlate(items, 3));
                else
                    host.Children.Add(BuildUniformPlate(items, 2));
            }
        }

        private UIElement BuildUniformPlate(List<ButtonInfo> items, int columns)
        {
            var grid = new UniformGrid { Columns = columns };
            foreach (ButtonInfo item in items)
                grid.Children.Add(CreateButtonTile(item));
            return grid;
        }

        private UIElement BuildBodyLayout(List<ButtonInfo> items)
        {
            var container = new StackPanel();
            var byId = new Dictionary<int, ButtonInfo>();
            foreach (ButtonInfo b in items)
                byId[b.ButtonId] = b;
            var placed = new HashSet<int>();

            int[][] rows = new[]
            {
                new[] { 1, 2 },
                new[] { 0x34, 3, 0x35 },
                new[] { 9, 10 },
                new[] { 11, 12 },
                new[] { 0x6a, 0x80 },
                new[] { 0x39, 14 }
            };

            foreach (int[] rowIds in rows)
            {
                var rowItems = new List<ButtonInfo>();
                foreach (int bid in rowIds)
                {
                    ButtonInfo found;
                    if (byId.TryGetValue(bid, out found))
                    {
                        rowItems.Add(found);
                        placed.Add(bid);
                    }
                }
                if (rowItems.Count == 0)
                    continue;
                var rowGrid = new UniformGrid { Columns = rowItems.Count };
                foreach (ButtonInfo b in rowItems)
                    rowGrid.Children.Add(CreateButtonTile(b));
                container.Children.Add(rowGrid);
            }

            var extras = items.Where(b => !placed.Contains(b.ButtonId)).ToList();
            if (extras.Count > 0)
                container.Children.Add(BuildUniformPlate(extras, Math.Min(2, extras.Count)));
            return container;
        }

        private Border CreateButtonTile(ButtonInfo btn)
        {
            ButtonLayerState ls = btn.Layer(activeButtonLayer);
            string pendingHex;
            bool hasPending = pendingEdits.TryGetValue(new ButtonLayerKey(btn.ButtonId, activeButtonLayer), out pendingHex);
            bool isSelected = selectedButtonId.HasValue && selectedButtonId.Value == btn.ButtonId;
            bool isMismatch = !hasPending && ls != null && ls.MatchesLive == false;
            bool isCustom = !hasPending && ls != null && ls.IsDefault == false;

            string hwLabel = ls != null && !String.IsNullOrEmpty(ls.Label) ? ls.Label : "Unavailable";
            string mainLabel = hasPending ? ButtonCodec.Describe(pendingHex) : hwLabel;
            string shortTag = String.IsNullOrEmpty(btn.ShortLabel) ? btn.HexId : btn.ShortLabel;
            string headerText = shortTag == btn.Title ? btn.Title : shortTag + " · " + btn.Title;

            Brush bg = (hasPending || isCustom) ? Pale : (isMismatch ? AmberBg : Brushes.White);
            Brush borderBrush = isSelected ? DeepAccent : (isMismatch ? AmberBorder : (isCustom ? Accent : LineBrush));
            Thickness borderThickness = isSelected ? new Thickness(2) : (isMismatch ? new Thickness(1.5) : new Thickness(1));

            var outer = new Border
            {
                Background = bg,
                BorderBrush = borderBrush,
                BorderThickness = borderThickness,
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(4),
                MinHeight = 62,
                Cursor = Cursors.Hand,
                Focusable = true
            };

            var rootGrid = new Grid();
            if (hasPending)
            {
                rootGrid.Children.Add(new System.Windows.Shapes.Rectangle
                {
                    RadiusX = 8,
                    RadiusY = 8,
                    Stroke = Accent,
                    StrokeThickness = 1.5,
                    StrokeDashArray = new DoubleCollection(new[] { 4.0, 2.5 }),
                    Margin = new Thickness(1),
                    IsHitTestVisible = false
                });
            }

            var content = new StackPanel { Margin = new Thickness(10, 7, 10, 7) };
            var header = new DockPanel();
            string badge = hasPending ? "✎" : (isMismatch ? "≠" : (isCustom ? "●" : ""));
            if (!String.IsNullOrEmpty(badge))
            {
                var badgeText = new TextBlock
                {
                    Text = badge,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = hasPending ? DeepAccent : (isMismatch ? AmberInk : Accent),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                DockPanel.SetDock(badgeText, Dock.Right);
                header.Children.Add(badgeText);
            }
            header.Children.Add(new TextBlock
            {
                Text = headerText,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Muted,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            content.Children.Add(header);

            content.Children.Add(new TextBlock
            {
                Text = mainLabel,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = hasPending ? DeepAccent : Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            });

            if (hasPending)
            {
                content.Children.Add(new TextBlock
                {
                    Text = "was: " + hwLabel,
                    FontSize = 11,
                    Foreground = Muted,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            else if (isMismatch)
            {
                content.Children.Add(new TextBlock
                {
                    Text = "live: " + (ls.LiveLabel ?? "—"),
                    FontSize = 11,
                    Foreground = AmberInk,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            rootGrid.Children.Add(content);
            outer.Child = rootGrid;

            var tip = new StringBuilder();
            tip.Append(btn.Title).Append(" (").Append(btn.HexId).Append(")").AppendLine();
            tip.Append("Hardware: ").Append(hwLabel);
            if (ls != null && !String.IsNullOrEmpty(ls.Raw))
                tip.Append(" [").Append(ls.Raw).Append("]");
            if (ls != null && ls.MatchesLive == false)
                tip.AppendLine().Append("Live bank 0: ").Append(ls.LiveLabel ?? "?").Append(" [").Append(ls.LiveRaw ?? "").Append("]");
            if (hasPending)
                tip.AppendLine().Append("Pending: ").Append(mainLabel).Append(" [").Append(pendingHex).Append("]");
            outer.ToolTip = tip.ToString();

            int capturedId = btn.ButtonId;
            outer.MouseLeftButtonUp += delegate { SelectButton(capturedId); };
            outer.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.Key == Key.Enter || args.Key == Key.Space)
                {
                    SelectButton(capturedId);
                    args.Handled = true;
                }
            };
            buttonTiles[capturedId] = outer;
            return outer;
        }

        private ButtonInfo GetSelectedButton()
        {
            if (buttonMap == null || buttonMap.Buttons == null || !selectedButtonId.HasValue)
                return null;
            return buttonMap.Buttons.FirstOrDefault(b => b.ButtonId == selectedButtonId.Value);
        }

        private void SelectButton(int buttonId)
        {
            selectedButtonId = buttonId;
            RebuildButtonMapTiles();
            LoadSelectedButtonIntoEditor();
            UpdateControls();
        }

        private void LoadSelectedButtonIntoEditor()
        {
            ButtonInfo btn = GetSelectedButton();
            loadedCustomMediaUsage = null;
            Text("EditorMediaHint").Visibility = Visibility.Collapsed;
            Text("EditorValidationError").Visibility = Visibility.Collapsed;
            Find<Border>("LeftClickWarningBanner").Visibility = Visibility.Collapsed;

            if (btn == null)
            {
                Text("EditorButtonTitle").Text = "Select a button";
                Text("EditorButtonMeta").Text = "Click any button tile to inspect or edit its binding.";
                Text("TruthBankHeading").Text = "Hardware bank";
                Text("TruthBankLabel").Text = "—";
                Text("TruthBankRaw").Text = "—";
                Find<StackPanel>("TruthLivePanel").Visibility = Visibility.Collapsed;
                Find<StackPanel>("TruthPendingPanel").Visibility = Visibility.Collapsed;
                Text("EditorHexPreview").Text = "Block: —";
                Text("EditorDecodedPreview").Text = "";
                return;
            }

            string layerName = activeButtonLayer == 1 ? "Hypershift" : "Standard";
            Text("EditorButtonTitle").Text = btn.Title;
            Text("EditorButtonMeta").Text = (btn.Group ?? "Other") + "  ·  ID " + btn.HexId + " (" + btn.ButtonId + ")  ·  " + layerName + " layer";

            ButtonLayerState ls = btn.Layer(activeButtonLayer);
            int bankVal = buttonMap != null && buttonMap.Bank.HasValue ? buttonMap.Bank.Value : 0;
            Text("TruthBankHeading").Text = bankVal == 0 ? "Hardware (Live bank 0)" : "Hardware (Slot " + bankVal + ")";
            string hwRaw = ls != null && !String.IsNullOrEmpty(ls.Raw) ? ls.Raw : "";
            Text("TruthBankLabel").Text = ls != null && !String.IsNullOrEmpty(ls.Label) ? ls.Label : "Unavailable";
            Text("TruthBankRaw").Text = String.IsNullOrEmpty(hwRaw) ? "—" : FormatSpacedHex(hwRaw);

            var livePanel = Find<StackPanel>("TruthLivePanel");
            if (bankVal != 0 && ls != null && !String.IsNullOrEmpty(ls.LiveRaw))
            {
                livePanel.Visibility = Visibility.Visible;
                Text("TruthLiveLabel").Text = ls.LiveLabel ?? "—";
                Text("TruthLiveRaw").Text = FormatSpacedHex(ls.LiveRaw);
            }
            else
                livePanel.Visibility = Visibility.Collapsed;

            string pendingRaw;
            bool hasPending = pendingEdits.TryGetValue(new ButtonLayerKey(btn.ButtonId, activeButtonLayer), out pendingRaw);
            var pendingPanel = Find<StackPanel>("TruthPendingPanel");
            if (hasPending)
            {
                pendingPanel.Visibility = Visibility.Visible;
                Text("TruthPendingLabel").Text = ButtonCodec.Describe(pendingRaw);
                Text("TruthPendingRaw").Text = FormatSpacedHex(pendingRaw);
            }
            else
                pendingPanel.Visibility = Visibility.Collapsed;

            string effectiveRaw = hasPending ? pendingRaw : (!String.IsNullOrEmpty(hwRaw) ? hwRaw : (activeButtonLayer == 1 ? "00000000000000" : (btn.DefaultRaw ?? "00000000000000")));
            ButtonAction action = ButtonCodec.Decode(effectiveRaw);

            editingEditor = true;
            try
            {
                PopulateEditorFromAction(action);
                UpdateEditorActionPanels();
            }
            finally
            {
                editingEditor = false;
            }
            UpdateEditorPreview();
        }

        private void PopulateEditorFromAction(ButtonAction action)
        {
            ClearKeyboardEditorControls();
            string tag = "raw";
            switch (action.Kind)
            {
                case ButtonKind.Keyboard:
                    if (SelectKeyOption(action.Key))
                    {
                        tag = "keyboard";
                        SetModifierBoxes(action.Modifiers);
                        Find<TextBox>("EditorKeyCapture").Text = action.Label;
                    }
                    break;
                case ButtonKind.TurboKeyboard:
                    if (SelectKeyOption(action.Key))
                    {
                        tag = "turbo_keyboard";
                        SetModifierBoxes(action.Modifiers);
                        Find<TextBox>("EditorKeyCapture").Text = ButtonCodec.KeyboardLabel(action.Modifiers, action.Key);
                        SetEditorRate(action.Rate);
                    }
                    break;
                case ButtonKind.Mouse:
                    if (SelectChoice(Combo("EditorMouseCombo"), action.MouseButton))
                        tag = "mouse";
                    break;
                case ButtonKind.RepeatMouse:
                    if (SelectChoice(Combo("EditorMouseCombo"), action.MouseButton))
                    {
                        tag = "repeat_mouse";
                        SetEditorRate(action.Rate);
                    }
                    break;
                case ButtonKind.Media:
                    tag = "media";
                    if (!SelectChoice(Combo("EditorMediaCombo"), action.Usage))
                    {
                        Combo("EditorMediaCombo").SelectedIndex = -1;
                        loadedCustomMediaUsage = action.Usage;
                        Text("EditorMediaHint").Text = "Loaded media usage 0x" + action.Usage.ToString("X4") + " (keep or select from list).";
                        Text("EditorMediaHint").Visibility = Visibility.Visible;
                    }
                    break;
                case ButtonKind.Dpi:
                    if (SelectByTag(Combo("EditorDpiOpCombo"), Number(action.Op)))
                        tag = "dpi";
                    break;
                case ButtonKind.DpiClutch:
                    tag = "dpi_clutch";
                    Find<TextBox>("EditorClutchX").Text = Number(action.DpiX);
                    Find<TextBox>("EditorClutchY").Text = Number(action.DpiY);
                    break;
                case ButtonKind.Profile:
                    if (SelectByTag(Combo("EditorProfileOpCombo"), "op:" + Number(action.Op)))
                        tag = "profile";
                    break;
                case ButtonKind.ProfileSlot:
                    if (SelectByTag(Combo("EditorProfileOpCombo"), "slot") &&
                        SelectByTag(Combo("EditorProfileSlotCombo"), Number(action.Slot)))
                        tag = "profile";
                    break;
                case ButtonKind.DoubleClick:
                    tag = "double_click";
                    break;
                case ButtonKind.Hypershift:
                    if (SelectByTag(Combo("EditorHypershiftCombo"), Number(action.Op)))
                        tag = "hypershift";
                    break;
                case ButtonKind.WheelCycle:
                    if (action.Op == 1)
                        tag = "wheel_cycle";
                    break;
                case ButtonKind.Disabled:
                    tag = "disabled";
                    SelectByTag(Combo("EditorDisabledCombo"), action.Native ? "1" : "0");
                    break;
                case ButtonKind.Macro:
                case ButtonKind.Raw:
                    tag = "raw";
                    break;
            }

            SelectByTag(Combo("EditorActionType"), tag);
            UpdateProfileSlotVisibility();
            if (tag == "raw")
            {
                Text("EditorRawNote").Text = action.Kind == ButtonKind.Macro
                    ? "Macro binding (" + action.Label + "). Enter 7 bytes (14 hex digits) to edit raw block."
                    : "Enter 7 bytes (14 hex digits, spaces optional).";
                Find<TextBox>("EditorRawHexBox").Text = action.SpacedHex.ToUpperInvariant();
            }
            else if (tag == "double_click")
                Text("EditorSimpleInfo").Text = "Sends a hardware Double Left Click (0B 01 01).";
            else if (tag == "wheel_cycle")
                Text("EditorSimpleInfo").Text = "Cycles the Smart-Reel wheel mode through your wheel button cycle list (12 01 01).";
        }

        private void ClearKeyboardEditorControls()
        {
            SetModifierBoxes(0);
            Combo("EditorKeyCombo").SelectedIndex = 0;
            Find<TextBox>("EditorKeyCapture").Text = "Click here, then press any key or shortcut…";
            SetEditorRate(ButtonCodec.DefaultTurboRate);
        }

        private void SetModifierBoxes(int modifiers)
        {
            string[] names = ModifierBoxNames();
            for (int bit = 0; bit < names.Length; bit++)
                Check(names[bit]).IsChecked = (modifiers & (1 << bit)) != 0;
        }

        private int ReadModifierBoxes()
        {
            int mods = 0;
            string[] names = ModifierBoxNames();
            for (int bit = 0; bit < names.Length; bit++)
                if (Check(names[bit]).IsChecked == true)
                    mods |= 1 << bit;
            return mods;
        }

        private void SetEditorRate(int rate)
        {
            int validRate = Math.Max(1, Math.Min(0xFFFF, rate));
            Find<Slider>("EditorRateSlider").Value = Math.Max(1, Math.Min(255, validRate));
            Find<TextBox>("EditorRateBox").Text = Number(validRate);
        }

        private bool SelectKeyOption(int usage)
        {
            var combo = Combo("EditorKeyCombo");
            foreach (object obj in combo.Items)
            {
                var k = obj as HidKey;
                if (k != null && k.Usage == usage)
                {
                    combo.SelectedItem = k;
                    return true;
                }
            }
            return false;
        }

        private static bool SelectChoice(ComboBox combo, int value)
        {
            foreach (object obj in combo.Items)
            {
                var item = obj as ChoiceItem;
                if (item != null && item.Value == value)
                {
                    combo.SelectedItem = item;
                    return true;
                }
            }
            return false;
        }

        private static bool SelectByTag(ComboBox combo, string tag)
        {
            foreach (object obj in combo.Items)
            {
                var item = obj as ComboBoxItem;
                if (item != null && (item.Tag as string) == tag)
                {
                    combo.SelectedItem = item;
                    return true;
                }
            }
            return false;
        }

        private void UpdateEditorActionPanels()
        {
            string tag = Tag("EditorActionType");
            Find<StackPanel>("PanelKeyboard").Visibility = (tag == "keyboard" || tag == "turbo_keyboard") ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelMouse").Visibility = (tag == "mouse" || tag == "repeat_mouse") ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelRepeatRate").Visibility = (tag == "turbo_keyboard" || tag == "repeat_mouse") ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelMedia").Visibility = tag == "media" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelDpi").Visibility = tag == "dpi" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelDpiClutch").Visibility = tag == "dpi_clutch" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelProfile").Visibility = tag == "profile" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelHypershift").Visibility = tag == "hypershift" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelDisabled").Visibility = tag == "disabled" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelInfoOnly").Visibility = (tag == "double_click" || tag == "wheel_cycle") ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("PanelRawHex").Visibility = tag == "raw" ? Visibility.Visible : Visibility.Collapsed;

            if (tag == "double_click")
                Text("EditorSimpleInfo").Text = "Sends a hardware Double Left Click (0B 01 01).";
            else if (tag == "wheel_cycle")
                Text("EditorSimpleInfo").Text = "Cycles the Smart-Reel wheel mode through your wheel button cycle list (12 01 01).";
            if (tag == "mouse" || tag == "repeat_mouse")
                if (Combo("EditorMouseCombo").SelectedIndex < 0 && Combo("EditorMouseCombo").Items.Count > 0)
                    Combo("EditorMouseCombo").SelectedIndex = 0;
            if (tag == "media" && Combo("EditorMediaCombo").SelectedIndex < 0 && !loadedCustomMediaUsage.HasValue && Combo("EditorMediaCombo").Items.Count > 0)
                Combo("EditorMediaCombo").SelectedIndex = 0;
            UpdateProfileSlotVisibility();
        }

        private void UpdateProfileSlotVisibility()
        {
            Find<StackPanel>("EditorProfileSlotPanel").Visibility = Tag("EditorProfileOpCombo") == "slot" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void HandleKeyCapture(KeyEventArgs args)
        {
            Key key = ButtonCodec.EffectiveKey(args);
            int usage = ButtonCodec.KeyToHid(key);
            if (usage == 0)
            {
                Text("EditorValidationError").Text = "Key '" + key + "' has no USB HID mapping; pick a key from the list.";
                Text("EditorValidationError").Visibility = Visibility.Visible;
                args.Handled = true;
                return;
            }
            int mods = 0;
            if (Keyboard.IsKeyDown(Key.LeftCtrl)) mods |= 1 << 0;
            if (Keyboard.IsKeyDown(Key.LeftShift)) mods |= 1 << 1;
            if (Keyboard.IsKeyDown(Key.LeftAlt)) mods |= 1 << 2;
            if (Keyboard.IsKeyDown(Key.LWin)) mods |= 1 << 3;
            if (Keyboard.IsKeyDown(Key.RightCtrl)) mods |= 1 << 4;
            if (Keyboard.IsKeyDown(Key.RightShift)) mods |= 1 << 5;
            if (Keyboard.IsKeyDown(Key.RightAlt)) mods |= 1 << 6;
            if (Keyboard.IsKeyDown(Key.RWin)) mods |= 1 << 7;

            if (ButtonCodec.IsModifierUsage(usage))
            {
                mods |= ButtonCodec.ModifierBit(usage);
                usage = 0;
            }

            editingEditor = true;
            try
            {
                SetModifierBoxes(mods);
                SelectKeyOption(usage);
                Find<TextBox>("EditorKeyCapture").Text = ButtonCodec.KeyboardLabel(mods, usage);
            }
            finally
            {
                editingEditor = false;
            }
            args.Handled = true;
            UpdateEditorPreview();
        }

        private void SyncKeyCaptureLabel()
        {
            var keyOption = Combo("EditorKeyCombo").SelectedItem as HidKey;
            int usage = keyOption == null ? 0 : keyOption.Usage;
            int mods = ReadModifierBoxes();
            Find<TextBox>("EditorKeyCapture").Text = (mods == 0 && usage == 0)
                ? "Click here, then press any key or shortcut…"
                : ButtonCodec.KeyboardLabel(mods, usage);
        }

        private ButtonAction BuildEditorAction(out string error)
        {
            error = null;
            string tag = Tag("EditorActionType");
            switch (tag)
            {
                case "keyboard":
                case "turbo_keyboard":
                {
                    var keyOption = Combo("EditorKeyCombo").SelectedItem as HidKey;
                    int usage = keyOption == null ? 0 : keyOption.Usage;
                    int mods = ReadModifierBoxes();
                    if (mods == 0 && usage == 0)
                    {
                        error = "Choose a key or at least one modifier.";
                        return null;
                    }
                    if (tag == "keyboard")
                        return ButtonCodec.Keyboard(mods, usage);
                    int rate;
                    if (!Int32.TryParse(Find<TextBox>("EditorRateBox").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rate) || rate < 1 || rate > 0xFFFF)
                    {
                        error = "Enter a turbo repeat interval from 1 to 65535.";
                        return null;
                    }
                    return ButtonCodec.TurboKeyboard(mods, usage, rate);
                }
                case "mouse":
                case "repeat_mouse":
                {
                    var mouse = Combo("EditorMouseCombo").SelectedItem as ChoiceItem;
                    if (mouse == null)
                    {
                        error = "Select a mouse button action.";
                        return null;
                    }
                    if (tag == "mouse")
                        return ButtonCodec.Mouse(mouse.Value);
                    int rate;
                    if (!Int32.TryParse(Find<TextBox>("EditorRateBox").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rate) || rate < 1 || rate > 0xFFFF)
                    {
                        error = "Enter a repeat interval from 1 to 65535.";
                        return null;
                    }
                    return ButtonCodec.RepeatMouse(mouse.Value, rate);
                }
                case "media":
                {
                    var media = Combo("EditorMediaCombo").SelectedItem as ChoiceItem;
                    int usage = media != null ? media.Value : (loadedCustomMediaUsage ?? -1);
                    if (usage < 0)
                    {
                        error = "Select a media action.";
                        return null;
                    }
                    return ButtonCodec.MediaKey(usage);
                }
                case "dpi":
                {
                    int op;
                    if (!Int32.TryParse(Tag("EditorDpiOpCombo"), NumberStyles.Integer, CultureInfo.InvariantCulture, out op))
                    {
                        error = "Select a DPI action.";
                        return null;
                    }
                    return ButtonCodec.Dpi(op);
                }
                case "dpi_clutch":
                {
                    int x, y;
                    if (!Int32.TryParse(Find<TextBox>("EditorClutchX").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
                        !Int32.TryParse(Find<TextBox>("EditorClutchY").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                        x < 100 || x > 50000 || y < 100 || y > 50000)
                    {
                        error = "Enter Clutch DPI values between 100 and 50,000.";
                        return null;
                    }
                    return ButtonCodec.DpiClutch(x, y);
                }
                case "profile":
                {
                    string opTag = Tag("EditorProfileOpCombo");
                    if (opTag == "slot")
                    {
                        int slot;
                        if (!Int32.TryParse(Tag("EditorProfileSlotCombo"), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
                        {
                            error = "Select a target profile slot.";
                            return null;
                        }
                        return ButtonCodec.ProfileSlot(slot);
                    }
                    if (opTag.StartsWith("op:", StringComparison.Ordinal))
                    {
                        int op;
                        if (Int32.TryParse(opTag.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out op))
                            return ButtonCodec.ProfileOp(op);
                    }
                    error = "Select a profile operation.";
                    return null;
                }
                case "double_click":
                    return ButtonCodec.DoubleClick();
                case "hypershift":
                {
                    int code;
                    if (!Int32.TryParse(Tag("EditorHypershiftCombo"), NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                    {
                        error = "Select a Hypershift mode.";
                        return null;
                    }
                    return ButtonCodec.Hypershift(code);
                }
                case "wheel_cycle":
                    return ButtonCodec.WheelCycle(1);
                case "disabled":
                {
                    if (Tag("EditorDisabledCombo") == "1")
                        return ButtonCodec.Decode("00010000000000");
                    return ButtonCodec.Disabled();
                }
                case "raw":
                {
                    byte[] block;
                    string parseError;
                    if (!ButtonCodec.TryParseBlock(Find<TextBox>("EditorRawHexBox").Text, out block, out parseError))
                    {
                        error = parseError;
                        return null;
                    }
                    return ButtonCodec.Decode(block);
                }
            }
            error = "Unsupported action type.";
            return null;
        }

        private void UpdateEditorPreview()
        {
            string tag = Tag("EditorActionType");
            if (tag == "turbo_keyboard" || tag == "repeat_mouse")
            {
                int rate;
                if (Int32.TryParse(Find<TextBox>("EditorRateBox").Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rate) && rate >= 1)
                    Text("EditorRateHint").Text = rate <= 255
                        ? "Approx. " + ButtonCodec.TurboPressesPerSecond(rate) + " presses/sec (rate " + rate + ")"
                        : "Raw interval " + rate + " (slow repeat)";
                else
                    Text("EditorRateHint").Text = "";
            }

            string error;
            ButtonAction action = BuildEditorAction(out error);
            if (action == null)
            {
                Text("EditorHexPreview").Text = "Block: —";
                Text("EditorDecodedPreview").Text = "";
                Text("EditorValidationError").Text = error ?? "Invalid binding.";
                Text("EditorValidationError").Visibility = Visibility.Visible;
                Find<Border>("LeftClickWarningBanner").Visibility = Visibility.Collapsed;
            }
            else
            {
                Text("EditorValidationError").Visibility = Visibility.Collapsed;
                Text("EditorHexPreview").Text = "Block: " + action.SpacedHex.ToUpperInvariant();
                Text("EditorDecodedPreview").Text = "Decoded: " + action.Label;
                ButtonInfo selected = GetSelectedButton();
                bool removesLeftClick = selected != null && activeButtonLayer == 0 &&
                    WouldRemoveSoleLeftClick(selected.ButtonId, action.Hex);
                Find<Border>("LeftClickWarningBanner").Visibility = removesLeftClick ? Visibility.Visible : Visibility.Collapsed;
            }
            UpdateControls();
        }

        private bool WouldRemoveSoleLeftClick(int? candidateButtonId, string candidateRaw)
        {
            if (buttonMap == null || buttonMap.Buttons == null)
                return false;
            string normalizedCandidate = candidateButtonId.HasValue ? ButtonCodec.NormalizeRaw(candidateRaw) : null;
            foreach (ButtonInfo b in buttonMap.Buttons)
            {
                string raw;
                if (candidateButtonId.HasValue && b.ButtonId == candidateButtonId.Value && normalizedCandidate != null)
                    raw = normalizedCandidate;
                else
                {
                    string pending;
                    if (pendingEdits.TryGetValue(new ButtonLayerKey(b.ButtonId, 0), out pending))
                        raw = pending;
                    else
                        raw = b.Standard == null ? null : b.Standard.Raw;
                }
                if (ButtonCodec.RawEquals(raw, LeftClickRaw))
                    return false;
            }
            return true;
        }

        private void StageSelectedButtonEdit()
        {
            ButtonInfo btn = GetSelectedButton();
            if (btn == null)
                return;
            string error;
            ButtonAction action = BuildEditorAction(out error);
            if (action == null)
            {
                SetStatus(error ?? "Fix the binding parameters before staging.", true);
                return;
            }
            var key = new ButtonLayerKey(btn.ButtonId, activeButtonLayer);
            ButtonLayerState ls = btn.Layer(activeButtonLayer);
            string hwRaw = ls == null ? null : ls.Raw;
            if (ButtonCodec.RawEquals(action.Hex, hwRaw))
            {
                pendingEdits.Remove(key);
                SetStatus(btn.Title + " matches the current hardware binding; pending edit cleared.", false);
            }
            else
            {
                pendingEdits[key] = action.Hex;
                SetStatus("Staged " + btn.Title + " [" + (activeButtonLayer == 1 ? "Hypershift" : "Standard") + "] -> " + action.Label + ".", false);
            }
            RenderAllButtonUi();
        }

        private void StageSelectedButtonDefault()
        {
            ButtonInfo btn = GetSelectedButton();
            if (btn == null)
                return;
            string defRaw = GetDefaultRaw(btn, activeButtonLayer);
            if (String.IsNullOrEmpty(defRaw))
            {
                SetStatus("No factory default is defined for " + btn.Title + ".", true);
                return;
            }
            var key = new ButtonLayerKey(btn.ButtonId, activeButtonLayer);
            ButtonLayerState ls = btn.Layer(activeButtonLayer);
            if ((ls != null && ls.IsDefault == true) || ButtonCodec.RawEquals(defRaw, ls == null ? null : ls.Raw))
            {
                pendingEdits.Remove(key);
                SetStatus(btn.Title + " is already at its factory default.", false);
            }
            else
            {
                pendingEdits[key] = defRaw;
                SetStatus("Staged factory default for " + btn.Title + " [" + (activeButtonLayer == 1 ? "Hypershift" : "Standard") + "].", false);
            }
            RenderAllButtonUi();
        }

        private void RevertSelectedButtonPending()
        {
            ButtonInfo btn = GetSelectedButton();
            if (btn == null)
                return;
            pendingEdits.Remove(new ButtonLayerKey(btn.ButtonId, activeButtonLayer));
            SetStatus("Reverted pending edit for " + btn.Title + ".", false);
            RenderAllButtonUi();
        }

        private void StageViewDefaults()
        {
            if (buttonMap == null || buttonMap.Buttons == null)
                return;
            int staged = 0;
            foreach (ButtonInfo btn in buttonMap.Buttons)
            {
                if (activeButtonView != "all" && !String.Equals(btn.Group ?? "Other", activeButtonView, StringComparison.OrdinalIgnoreCase))
                    continue;
                string defRaw = GetDefaultRaw(btn, activeButtonLayer);
                if (String.IsNullOrEmpty(defRaw))
                    continue;
                var key = new ButtonLayerKey(btn.ButtonId, activeButtonLayer);
                ButtonLayerState ls = btn.Layer(activeButtonLayer);
                if ((ls != null && ls.IsDefault == true) || ButtonCodec.RawEquals(defRaw, ls == null ? null : ls.Raw))
                    pendingEdits.Remove(key);
                else
                {
                    pendingEdits[key] = defRaw;
                    staged++;
                }
            }
            SetStatus(staged > 0
                ? "Staged factory defaults for " + staged + " button(s) in the current view."
                : "All buttons in the current view already match factory defaults.", false);
            RenderAllButtonUi();
        }

        private void DiscardAllPending()
        {
            pendingEdits.Clear();
            SetStatus("Discarded all pending button edits.", false);
            RenderAllButtonUi();
        }

        private static string GetDefaultRaw(ButtonInfo btn, int layer)
        {
            if (layer == 1)
                return "00000000000000";
            ButtonLayerState ls = btn.Standard;
            string raw = (ls != null && !String.IsNullOrEmpty(ls.DefaultRaw)) ? ls.DefaultRaw : btn.DefaultRaw;
            return ButtonCodec.NormalizeRaw(raw);
        }

        private static string FormatSpacedHex(string raw)
        {
            byte[] block;
            string error;
            return ButtonCodec.TryParseBlock(raw, out block, out error)
                ? ButtonCodec.ToSpacedHex(block).ToUpperInvariant()
                : (raw ?? "");
        }

        private void UpdateButtonsTabControls(bool idle, bool ready)
        {
            bool hasMap = buttonMap != null && buttonMap.Buttons != null;
            bool hasSelection = GetSelectedButton() != null;
            Button("ReadButtonsButton").IsEnabled = idle && current != null;
            Button("ReloadStaleButtonsButton").IsEnabled = idle && current != null;
            Button("ResetViewDefaultsButton").IsEnabled = idle && hasMap;
            Combo("ButtonBankPicker").IsEnabled = idle && (current != null || profiles.Length > 0);
            Button("ApplyPendingButton").IsEnabled = ready && hasMap && !buttonMapStale && pendingEdits.Count > 0 && !WouldRemoveSoleLeftClick(null, null);
            Button("DiscardPendingButton").IsEnabled = idle && pendingEdits.Count > 0;

            string editorError;
            bool editorValid = hasSelection && BuildEditorAction(out editorError) != null;
            Button("StageChangeButton").IsEnabled = idle && hasSelection && editorValid;
            Button("RestoreDefaultButton").IsEnabled = idle && hasSelection && !String.IsNullOrEmpty(GetDefaultRaw(GetSelectedButton(), activeButtonLayer));
            bool hasPendingSelected = hasSelection && pendingEdits.ContainsKey(new ButtonLayerKey(selectedButtonId.Value, activeButtonLayer));
            Button("RevertPendingButton").IsEnabled = idle && hasPendingSelected;

            var selectedLocal = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            Button("SaveLocalProfileButton").IsEnabled = ready;
            Button("LoadLocalProfileButton").IsEnabled = idle && selectedLocal != null && hasMap && !buttonMapStale;
            Button("CompareLocalProfileButton").IsEnabled = idle && selectedLocal != null && hasMap;
            Button("DeleteLocalProfileButton").IsEnabled = idle && selectedLocal != null;
            Button("ImportProfileButton").IsEnabled = idle;
            Button("ExportProfileButton").IsEnabled = idle && (selectedLocal != null || hasMap);
        }

        // ------------------------------------------------------------------
        // Local profile library
        // ------------------------------------------------------------------

        private void RefreshLocalProfilesList(LocalProfileData[] items, string selectId)
        {
            var previous = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            string targetId = selectId ?? (previous == null ? null : previous.Id);
            localProfiles.Clear();
            if (items != null)
            {
                foreach (LocalProfileData p in items)
                    localProfiles.Add(new LocalProfileItem { Data = p });
            }
            if (!String.IsNullOrEmpty(targetId))
                List("LocalProfilesList").SelectedItem = localProfiles.FirstOrDefault(x => x.Id == targetId);
            localProfilesLoaded = true;
            UpdateControls();
        }

        private async Task LoadLocalProfilesAsync()
        {
            if (refreshing || traceTask != null || closed)
                return;
            var arguments = BackendArguments("local-profiles", null);
            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                if (closed)
                    return;
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                RefreshLocalProfilesList(result.LocalProfiles, null);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task SaveLocalProfileAsync()
        {
            if (refreshing || traceTask != null || closed || current == null)
                return;
            int? targetBank = EffectiveButtonBank();
            if (!targetBank.HasValue)
                return;
            string name = Find<TextBox>("ProfileNameBox").Text.Trim();
            if (String.IsNullOrEmpty(name))
                name = "Naga Profile";
            string profileId = BuildSafeProfileId(name);

            var arguments = BackendArguments("local-profile-save", current.Connection);
            arguments.AddRange(new[]
            {
                "--from-bank", Number(targetBank.Value),
                "--profile-id", profileId,
                "--profile-name", name
            });

            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 45000));
                if (closed)
                    return;
                if (result.Usb != null)
                    ShowUsb(result.Usb);
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                if (result.ButtonMap != null && result.ButtonMap.Buttons != null && SelectedBankArg() == result.ButtonMap.Bank)
                {
                    buttonMap = result.ButtonMap;
                    buttonMapConnection = String.IsNullOrEmpty(result.Connection) ? current.Connection : result.Connection;
                    buttonMapActiveSlot = buttonMap.ActiveSlot ?? current.Slot;
                    buttonMapMode = buttonMap.Mode ?? current.Mode;
                    buttonMapStale = false;
                    buttonsAutoLoaded = true;
                }
                string savedId = result.LocalProfile == null ? profileId : result.LocalProfile.Id;
                RefreshLocalProfilesList(result.LocalProfiles, savedId);
                RenderAllButtonUi();
                Log("Profiles", "Saved local profile '" + name + "' from " + (targetBank.Value == 0 ? "Live bank 0" : "Slot " + targetBank.Value) + ".");
                SetStatus("Saved local profile '" + name + "'.", false);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task LoadLocalProfileIntoPendingAsync()
        {
            var selected = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            if (selected == null || buttonMap == null || buttonMap.Buttons == null || buttonMapStale || refreshing || traceTask != null || closed)
                return;
            var arguments = BackendArguments("local-profile-read", null);
            arguments.AddRange(new[] { "--profile-id", selected.Id });

            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                if (closed)
                    return;
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                if (result.LocalProfile == null || result.LocalProfile.Buttons == null)
                    throw new InvalidOperationException("Local profile has no button entries.");

                var byId = buttonMap.Buttons.ToDictionary(b => b.ButtonId);
                pendingEdits.Clear();
                int stagedCount = 0;
                foreach (LocalProfileButton entry in result.LocalProfile.Buttons)
                {
                    ButtonInfo btn;
                    if (!byId.TryGetValue(entry.ButtonId, out btn) || (entry.Layer != 0 && entry.Layer != 1))
                        continue;
                    string norm = ButtonCodec.NormalizeRaw(entry.Raw);
                    if (norm == null)
                        continue;
                    ButtonLayerState ls = btn.Layer(entry.Layer);
                    string hwRaw = ls == null ? null : ls.Raw;
                    if (!ButtonCodec.RawEquals(norm, hwRaw))
                    {
                        pendingEdits[new ButtonLayerKey(entry.ButtonId, entry.Layer)] = norm;
                        stagedCount++;
                    }
                }
                RenderAllButtonUi();
                SetStatus(stagedCount > 0
                    ? "Loaded '" + result.LocalProfile.Name + "' into pending edits (" + stagedCount + " difference(s))."
                    : "'" + result.LocalProfile.Name + "' already matches the current hardware bank.", false);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task CompareLocalProfileAsync()
        {
            var selected = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            if (selected == null || buttonMap == null || buttonMap.Buttons == null || refreshing || traceTask != null || closed)
                return;
            var arguments = BackendArguments("local-profile-read", null);
            arguments.AddRange(new[] { "--profile-id", selected.Id });

            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                if (closed)
                    return;
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                LocalProfileData profile = result.LocalProfile;
                if (profile == null || profile.Buttons == null)
                    throw new InvalidOperationException("Local profile has no button entries.");

                var byId = buttonMap.Buttons.ToDictionary(b => b.ButtonId);
                var diffs = new List<string>();
                int matching = 0;
                foreach (LocalProfileButton entry in profile.Buttons.OrderBy(e => e.Layer).ThenBy(e => e.ButtonId))
                {
                    ButtonInfo btn;
                    if (!byId.TryGetValue(entry.ButtonId, out btn) || (entry.Layer != 0 && entry.Layer != 1))
                        continue;
                    ButtonLayerState ls = btn.Layer(entry.Layer);
                    string hwRaw = ls == null ? null : ls.Raw;
                    if (ButtonCodec.RawEquals(entry.Raw, hwRaw))
                    {
                        matching++;
                        continue;
                    }
                    string layerName = entry.Layer == 1 ? "Hypershift" : "Standard";
                    string hwLabel = ls != null && !String.IsNullOrEmpty(ls.Label) ? ls.Label : "Unavailable";
                    string profLabel = !String.IsNullOrEmpty(entry.Label) ? entry.Label : ButtonCodec.Describe(entry.Raw);
                    diffs.Add(btn.Title + " [" + layerName + "]: Hardware '" + hwLabel + "' (" + (hwRaw ?? "—") + ")  vs  Profile '" + profLabel + "' (" + entry.Raw + ")");
                }

                string bankLabel = buttonMap.Bank == 0 ? "Live bank 0" : "Slot " + buttonMap.Bank;
                Text("ProfileCompareHeading").Text = "Compare '" + profile.Name + "' vs " + bankLabel + "  (" + diffs.Count + " diff(s), " + matching + " matching)";
                Find<TextBox>("ProfileCompareText").Text = diffs.Count == 0
                    ? "No differences — every button matches " + bankLabel + "."
                    : String.Join(Environment.NewLine, diffs);
                Find<Border>("ProfileCompareBox").Visibility = Visibility.Visible;
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task DeleteLocalProfileAsync()
        {
            var selected = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            if (selected == null || refreshing || traceTask != null || closed)
                return;
            if (MessageBox.Show(Window, "Delete saved profile '" + selected.Data.Name + "'?", "Naga Desk",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            var arguments = BackendArguments("local-profile-delete", null);
            arguments.AddRange(new[] { "--profile-id", selected.Id });

            refreshing = true;
            UpdateControls();
            try
            {
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                if (closed)
                    return;
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                RefreshLocalProfilesList(result.LocalProfiles, null);
                Find<Border>("ProfileCompareBox").Visibility = Visibility.Collapsed;
                Log("Profiles", "Deleted local profile '" + selected.Data.Name + "'.");
                SetStatus("Deleted local profile '" + selected.Data.Name + "'.", false);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task ImportLocalProfileAsync()
        {
            if (refreshing || traceTask != null || closed)
                return;
            var dialog = new OpenFileDialog
            {
                Filter = "JSON profile files (*.json)|*.json|All files (*.*)|*.*",
                Title = "Import Naga button profile JSON"
            };
            if (dialog.ShowDialog(Window) != true)
                return;

            string rawJson;
            try { rawJson = File.ReadAllText(dialog.FileName, Encoding.UTF8); }
            catch (Exception error) { SetStatus(error.Message, true); return; }

            string profileName = Path.GetFileNameWithoutExtension(dialog.FileName);
            try
            {
                var parsed = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.DeserializeObject(rawJson) as IDictionary<string, object>;
                if (parsed != null && parsed.ContainsKey("Name") && parsed["Name"] is string && !String.IsNullOrWhiteSpace((string)parsed["Name"]))
                    profileName = ((string)parsed["Name"]).Trim();
            }
            catch (Exception error)
            {
                SetStatus("Invalid JSON file: " + error.Message, true);
                return;
            }

            string profileId = BuildSafeProfileId(profileName);
            string tempPath = Path.Combine(Path.GetTempPath(), "nagadesk-import-" + Guid.NewGuid().ToString("N") + ".json");
            var arguments = BackendArguments("local-profile-save", null);
            arguments.AddRange(new[]
            {
                "--profile-id", profileId,
                "--profile-name", profileName,
                "--payload-file", tempPath
            });

            refreshing = true;
            UpdateControls();
            try
            {
                File.WriteAllText(tempPath, rawJson, new UTF8Encoding(false));
                DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                if (closed)
                    return;
                if (!String.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException(result.Error);
                string savedId = result.LocalProfile == null ? profileId : result.LocalProfile.Id;
                RefreshLocalProfilesList(result.LocalProfiles, savedId);
                Log("Profiles", "Imported local profile '" + profileName + "'.");
                SetStatus("Imported profile '" + profileName + "'.", false);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    Log("Error", error.Message);
                    SetStatus(error.Message, true);
                }
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                refreshing = false;
                if (!closed)
                    UpdateControls();
            }
        }

        private async Task ExportLocalProfileAsync()
        {
            if (refreshing || traceTask != null || closed)
                return;
            var selected = List("LocalProfilesList").SelectedItem as LocalProfileItem;
            LocalProfileData exportData = null;

            if (selected != null)
            {
                var arguments = BackendArguments("local-profile-read", null);
                arguments.AddRange(new[] { "--profile-id", selected.Id });
                refreshing = true;
                UpdateControls();
                try
                {
                    DeviceReply result = await Task.Run(() => CallBackend(arguments, 16000));
                    if (closed)
                        return;
                    if (!String.IsNullOrEmpty(result.Error))
                        throw new InvalidOperationException(result.Error);
                    exportData = result.LocalProfile;
                }
                catch (Exception error)
                {
                    if (!closed)
                    {
                        Log("Error", error.Message);
                        SetStatus(error.Message, true);
                    }
                    return;
                }
                finally
                {
                    refreshing = false;
                    if (!closed)
                        UpdateControls();
                }
            }
            else if (buttonMap != null && buttonMap.Buttons != null)
            {
                string boxName = Find<TextBox>("ProfileNameBox").Text.Trim();
                string name = String.IsNullOrEmpty(boxName) ? "Naga Profile" : boxName;
                string nowIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                var rows = new List<LocalProfileButton>();
                foreach (ButtonInfo b in buttonMap.Buttons)
                {
                    foreach (int layer in new[] { 0, 1 })
                    {
                        ButtonLayerState ls = b.Layer(layer);
                        if (ls != null && !String.IsNullOrEmpty(ls.Raw))
                            rows.Add(new LocalProfileButton { ButtonId = b.ButtonId, Layer = layer, Raw = ls.Raw, Label = ls.Label ?? ButtonCodec.Describe(ls.Raw) });
                    }
                }
                exportData = new LocalProfileData
                {
                    SchemaVersion = 1,
                    Id = BuildSafeProfileId(name),
                    Name = name,
                    Notes = "",
                    DeviceModel = "Naga V3 Pro",
                    CreatedAt = nowIso,
                    UpdatedAt = nowIso,
                    SourceBank = buttonMap.Bank,
                    Buttons = rows.ToArray()
                };
            }
            if (exportData == null)
                return;

            var dialog = new SaveFileDialog
            {
                Filter = "JSON profile files (*.json)|*.json",
                FileName = BuildSafeProfileId(exportData.Name ?? "naga-profile") + ".json"
            };
            if (dialog.ShowDialog(Window) != true)
                return;
            try
            {
                string compact = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(exportData);
                File.WriteAllText(dialog.FileName, ButtonCodec.PrettyJson(compact), Encoding.UTF8);
                Log("Profiles", "Exported profile '" + exportData.Name + "' to " + dialog.FileName);
                SetStatus("Exported profile JSON.", false);
            }
            catch (Exception error)
            {
                SetStatus(error.Message, true);
            }
        }

        private static string BuildSafeProfileId(string name)
        {
            var sb = new StringBuilder();
            bool lastDash = false;
            foreach (char ch in (name ?? "").ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }
                if (sb.Length >= 40)
                    break;
            }
            string slug = sb.ToString().Trim('-');
            if (String.IsNullOrEmpty(slug))
                slug = "profile";
            return slug + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        // ------------------------------------------------------------------
        // Staged scroll tab: initialization, wiring, live curve & HUD
        // ------------------------------------------------------------------

        private void InitializeStagedScrollTab()
        {
            Combo("ScrollPresetPicker").ItemsSource = ScrollPresetNames;
            Grid("ScrollStagesGrid").ItemsSource = scrollStages;
            Find<TextBox>("ScrollTestPad").Text = BuildScrollTestPadContent();
            SyncScrollConfigToUi();
            RenderScrollCurvePreview();
            RefreshScrollHud();
        }

        private void WireStagedScrollEvents()
        {
            Check("StagedScrollToggle").Click += delegate { HandleStagedScrollToggleChanged(); };
            Button("LoadScrollPresetButton").Click += delegate
            {
                string preset = Combo("ScrollPresetPicker").SelectedItem as string;
                if (String.IsNullOrEmpty(preset))
                    return;
                bool keepEnabled = scrollConfig.Enabled;
                bool keepTray = scrollConfig.MinimizeToTray;
                scrollConfig = ScrollConfig.CreatePreset(preset);
                scrollConfig.Enabled = keepEnabled;
                scrollConfig.MinimizeToTray = keepTray;
                scrollConfig.Normalize();
                SyncScrollConfigToUi();
                scrollHost.UpdateConfig(scrollConfig.Clone());
                RenderScrollCurvePreview();
                RefreshScrollHud();
                SetStatus("Loaded scroll preset '" + preset + "'.", false);
            };
            Button("SaveScrollConfigButton").Click += delegate
            {
                CommitScrollStagesGrid();
                ReadUiIntoScrollConfig();
                scrollConfig.Normalize();
                try
                {
                    scrollConfig.Save(ScrollConfig.DefaultConfigPath());
                    scrollHost.UpdateConfig(scrollConfig.Clone());
                    SyncScrollConfigToUi();
                    RenderScrollCurvePreview();
                    RefreshScrollHud();
                    SetStatus("Staged scroll settings saved.", false);
                }
                catch (Exception error)
                {
                    Log("Error", error.Message);
                    SetStatus("Could not save scroll settings: " + error.Message, true);
                }
            };
            Button("MinimizeToTrayButton").Click += delegate
            {
                if (smoke)
                    return;
                bool active = scrollHost != null && scrollHost.IsRunning;
                Window.WindowState = WindowState.Minimized;
                Window.Hide();
                trayHelper.Show(active
                    ? "Naga Desk \u2014 Staged Scroll Active"
                    : "Naga Desk \u2014 Staged Scroll Paused", active, true);
            };
            Button("ResetScrollHudButton").Click += delegate
            {
                if (scrollHost != null)
                    scrollHost.ResetTelemetry();
                RefreshScrollHud();
            };
            Button("AddScrollStageButton").Click += delegate
            {
                CommitScrollStagesGrid();
                int nextMin = 1;
                double nextLines = 1.0;
                if (scrollStages.Count > 0)
                {
                    ScrollStage last = scrollStages[scrollStages.Count - 1];
                    if (last.MaxTick == 0)
                        last.MaxTick = Math.Max(last.MinTick, last.MinTick + 3);
                    nextMin = last.MaxTick + 1;
                    nextLines = last.Lines + 1.0;
                }
                var stage = new ScrollStage { MinTick = nextMin, MaxTick = 0, Lines = nextLines };
                if (scrollConfig.ProgressiveRampEnabled && nextMin >= scrollConfig.RampStartTick)
                {
                    stage.MaxTick = nextMin + 7;
                    scrollConfig.RampStartTick = stage.MaxTick + 1;
                    syncingScrollUi = true;
                    try { Find<TextBox>("RampStartTickBox").Text = scrollConfig.RampStartTick.ToString(CultureInfo.InvariantCulture); }
                    finally { syncingScrollUi = false; }
                }
                scrollStages.Add(stage);
                Grid("ScrollStagesGrid").SelectedItem = stage;
                Grid("ScrollStagesGrid").Items.Refresh();
                ApplyLiveScrollConfigChange();
            };
            Button("RemoveScrollStageButton").Click += delegate
            {
                if (scrollStages.Count <= 1)
                    return;
                var selected = Grid("ScrollStagesGrid").SelectedItem as ScrollStage;
                if (selected == null)
                    selected = scrollStages[scrollStages.Count - 1];
                scrollStages.Remove(selected);
                Grid("ScrollStagesGrid").SelectedIndex = Math.Max(0, scrollStages.Count - 1);
                ApplyLiveScrollConfigChange();
            };
            Grid("ScrollStagesGrid").CellEditEnding += delegate
            {
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!closed && !syncingScrollUi)
                        ApplyLiveScrollConfigChange();
                }));
            };
            Grid("ScrollStagesGrid").SelectionChanged += delegate
            {
                Button("RemoveScrollStageButton").IsEnabled = scrollStages.Count > 1;
            };

            Check("ScrollRampToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ResetOnDirectionToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("VelocityBoostToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("AutoWinLinesToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ScrollNagaOnlyToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ScrollModePrecisionToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ScrollModeTactileToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ScrollModeFreeSpinToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ScrollModeUnknownToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ReverseVerticalToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ShiftHorizontalToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("BypassCtrlZoomToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("PauseRemoteKvmToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("ReverseHorizontalToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Check("MinimizeToTrayToggle").Click += delegate { ApplyLiveScrollConfigChange(); };
            Combo("ScrollInjectionModePicker").SelectionChanged += delegate { if (!syncingScrollUi) ApplyLiveScrollConfigChange(); };

            string[] liveTextBoxes = {
                "RampStartTickBox", "RampEveryTicksBox", "RampStepLinesBox", "MaxLinesPerTickBox",
                "VelocityThresholdBox", "VelocityBonusBox", "ExcludedProcessesBox"
            };
            foreach (string boxName in liveTextBoxes)
            {
                Find<TextBox>(boxName).TextChanged += delegate
                {
                    if (!syncingScrollUi)
                        ApplyLiveScrollConfigChange();
                };
            }

            Find<Slider>("ResetTimeoutSlider").ValueChanged += delegate
            {
                int ms = (int)Math.Round(Find<Slider>("ResetTimeoutSlider").Value);
                Text("ResetTimeoutValue").Text = ms.ToString(CultureInfo.InvariantCulture) + " ms";
                if (!syncingScrollUi)
                    ApplyLiveScrollConfigChange();
            };
            Find<Slider>("AntiBounceSlider").ValueChanged += delegate
            {
                int ms = (int)Math.Round(Find<Slider>("AntiBounceSlider").Value);
                Text("AntiBounceValue").Text = ms.ToString(CultureInfo.InvariantCulture) + " ms";
                if (!syncingScrollUi)
                    ApplyLiveScrollConfigChange();
            };
            Find<Slider>("HorizontalMultSlider").ValueChanged += delegate
            {
                double mult = Math.Round(Find<Slider>("HorizontalMultSlider").Value, 2);
                Text("HorizontalMultValue").Text = mult.ToString("0.00", CultureInfo.InvariantCulture) + "\u00D7";
                if (!syncingScrollUi)
                    ApplyLiveScrollConfigChange();
            };
        }

        private void HandleStagedScrollToggleChanged()
        {
            if (syncingScrollUi)
                return;
            bool enable = Check("StagedScrollToggle").IsChecked == true;
            CommitScrollStagesGrid();
            ReadUiIntoScrollConfig();
            scrollConfig.Enabled = enable;
            scrollConfig.Normalize();
            scrollHost.UpdateConfig(scrollConfig.Clone());
            if (!smoke)
            {
                if (enable)
                    StartScrollHost();
                else
                    StopScrollHost();
            }
            if (trayHelper != null)
                trayHelper.UpdateStatus(scrollHost.IsRunning);
            RefreshScrollHud();
        }

        private void StartScrollHost()
        {
            if (scrollHost == null || scrollHost.IsRunning || closed)
                return;
            bool hadRawMouse = input != null;
            if (inputTestActive && input != null)
            {
                try { input.Dispose(); }
                catch (Win32Exception) { }
                input = null;
            }
            if (inputTestActive)
                scrollHost.SetRawInputObserver(OnHookRawNagaInput);
            try
            {
                scrollHost.UpdateConfig(scrollConfig.Clone());
                scrollHost.Start();
                if (current != null && current.Live != null && current.Live.Length > 0)
                    scrollHost.SetCurrentWheelMode(current.Live[0]);
                Log("Scroll", "Staged scroll engine started.");
                SetStatus("Staged scroll engine active.", false);
            }
            catch (Exception error)
            {
                scrollHost.SetRawInputObserver(null);
                scrollConfig.Enabled = false;
                syncingScrollUi = true;
                try { Check("StagedScrollToggle").IsChecked = false; }
                finally { syncingScrollUi = false; }
                if (inputTestActive && hadRawMouse && input == null && !closed)
                {
                    try
                    {
                        var source = (HwndSource)PresentationSource.FromVisual(Window);
                        input = new RawMouse(source, RecordInput, RecordVerticalWheel);
                    }
                    catch (Exception) { }
                }
                Log("Error", "Could not start staged scroll engine: " + error.Message);
                SetStatus("Could not start staged scroll engine: " + error.Message, true);
            }
            if (trayHelper != null)
                trayHelper.UpdateStatus(scrollHost.IsRunning);
            RefreshScrollHud();
        }

        private void StopScrollHost()
        {
            if (scrollHost == null)
                return;
            scrollHost.SetRawInputObserver(null);
            try { scrollHost.Stop(); }
            catch (Exception error) { Log("Error", "Error stopping staged scroll engine: " + error.Message); }
            if (inputTestActive && input == null && !closed)
            {
                try
                {
                    var source = (HwndSource)PresentationSource.FromVisual(Window);
                    input = new RawMouse(source, RecordInput, RecordVerticalWheel);
                }
                catch (Exception error)
                {
                    inputTestActive = false;
                    Button("InputButton").Content = "Start input test";
                    SetStatus("Could not restart raw mouse test: " + error.Message, true);
                }
            }
            Log("Scroll", "Staged scroll engine paused.");
            SetStatus("Staged scroll engine paused.", false);
            if (trayHelper != null)
                trayHelper.UpdateStatus(false);
            RefreshScrollHud();
        }

        private void RestoreFromTray()
        {
            if (closed)
                return;
            trayHelper.Hide();
            Window.Show();
            if (Window.WindowState == WindowState.Minimized)
                Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        private void CommitScrollStagesGrid()
        {
            var grid = Grid("ScrollStagesGrid");
            if (grid != null)
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
        }

        private void SyncScrollConfigToUi()
        {
            syncingScrollUi = true;
            try
            {
                Check("StagedScrollToggle").IsChecked = scrollConfig.Enabled;
                string presetMatch = ScrollPresetNames.FirstOrDefault(p => String.Equals(p, scrollConfig.PresetName, StringComparison.OrdinalIgnoreCase));
                Combo("ScrollPresetPicker").SelectedItem = presetMatch ?? ScrollPresetNames[0];

                scrollStages.Clear();
                if (scrollConfig.Stages != null)
                {
                    foreach (ScrollStage st in scrollConfig.Stages)
                        scrollStages.Add(new ScrollStage { MinTick = st.MinTick, MaxTick = st.MaxTick, Lines = st.Lines });
                }
                Button("RemoveScrollStageButton").IsEnabled = scrollStages.Count > 1;

                Check("ScrollRampToggle").IsChecked = scrollConfig.ProgressiveRampEnabled;
                Find<TextBox>("RampStartTickBox").Text = scrollConfig.RampStartTick.ToString(CultureInfo.InvariantCulture);
                Find<TextBox>("RampEveryTicksBox").Text = scrollConfig.RampEveryTicks.ToString(CultureInfo.InvariantCulture);
                Find<TextBox>("RampStepLinesBox").Text = scrollConfig.RampStepLines.ToString("0.##", CultureInfo.InvariantCulture);
                Find<TextBox>("MaxLinesPerTickBox").Text = scrollConfig.MaxLinesPerTick.ToString("0.##", CultureInfo.InvariantCulture);

                Find<Slider>("ResetTimeoutSlider").Value = Math.Max(100, Math.Min(1500, scrollConfig.ResetTimeoutMs));
                Text("ResetTimeoutValue").Text = scrollConfig.ResetTimeoutMs.ToString(CultureInfo.InvariantCulture) + " ms";
                Check("ResetOnDirectionToggle").IsChecked = scrollConfig.ResetOnDirectionChange;

                Find<Slider>("AntiBounceSlider").Value = Math.Max(0, Math.Min(150, scrollConfig.AntiBounceMs));
                Text("AntiBounceValue").Text = scrollConfig.AntiBounceMs.ToString(CultureInfo.InvariantCulture) + " ms";

                Check("VelocityBoostToggle").IsChecked = scrollConfig.VelocityBoostEnabled;
                Find<TextBox>("VelocityThresholdBox").Text = scrollConfig.VelocityBoostThresholdTps.ToString("0.##", CultureInfo.InvariantCulture);
                Find<TextBox>("VelocityBonusBox").Text = scrollConfig.VelocityBoostLines.ToString("0.##", CultureInfo.InvariantCulture);

                Check("AutoWinLinesToggle").IsChecked = scrollConfig.AutoSetWindowsLinesToOne;
                Check("ScrollNagaOnlyToggle").IsChecked = scrollConfig.NagaOnly;
                Check("ScrollModePrecisionToggle").IsChecked = scrollConfig.ActiveInPrecisionTactile;
                Check("ScrollModeTactileToggle").IsChecked = scrollConfig.ActiveInTactile;
                Check("ScrollModeFreeSpinToggle").IsChecked = scrollConfig.ActiveInFreeSpin;
                Check("ScrollModeUnknownToggle").IsChecked = scrollConfig.ActiveWhenModeUnknown;

                Check("ReverseVerticalToggle").IsChecked = scrollConfig.ReverseVertical;
                Check("ShiftHorizontalToggle").IsChecked = scrollConfig.ShiftVerticalToHorizontal;
                Check("BypassCtrlZoomToggle").IsChecked = scrollConfig.BypassWhenCtrlHeld;
                Check("PauseRemoteKvmToggle").IsChecked = scrollConfig.PauseWhenRemoteKvmActive;
                Check("ReverseHorizontalToggle").IsChecked = scrollConfig.ReverseHorizontal;

                double hMult = Math.Max(0.25, Math.Min(6.0, scrollConfig.HorizontalMultiplier));
                Find<Slider>("HorizontalMultSlider").Value = hMult;
                Text("HorizontalMultValue").Text = hMult.ToString("0.00", CultureInfo.InvariantCulture) + "\u00D7";

                Find<TextBox>("ExcludedProcessesBox").Text = scrollConfig.ExcludedProcesses ?? "";
                Check("MinimizeToTrayToggle").IsChecked = scrollConfig.MinimizeToTray;

                string injectionMode = String.IsNullOrEmpty(scrollConfig.InjectionMode) ? "auto" : scrollConfig.InjectionMode.Trim();
                ComboBox injectionPicker = Combo("ScrollInjectionModePicker");
                injectionPicker.SelectedIndex = 0;
                for (int i = 0; i < injectionPicker.Items.Count; i++)
                {
                    var injectionItem = injectionPicker.Items[i] as ComboBoxItem;
                    if (injectionItem != null && injectionItem.Tag != null
                        && String.Equals((string)injectionItem.Tag, injectionMode, StringComparison.OrdinalIgnoreCase))
                    {
                        injectionPicker.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                syncingScrollUi = false;
            }
        }

        private void ReadUiIntoScrollConfig()
        {
            var stagesList = new List<ScrollStage>();
            foreach (ScrollStage st in scrollStages)
            {
                if (st != null)
                    stagesList.Add(new ScrollStage { MinTick = st.MinTick, MaxTick = st.MaxTick, Lines = st.Lines });
            }
            if (stagesList.Count > 0)
                scrollConfig.Stages = stagesList.ToArray();

            string selectedPreset = Combo("ScrollPresetPicker").SelectedItem as string;
            if (!String.IsNullOrEmpty(selectedPreset))
                scrollConfig.PresetName = selectedPreset;

            scrollConfig.ProgressiveRampEnabled = Check("ScrollRampToggle").IsChecked == true;
            int intVal;
            double dblVal;
            if (TryParseInt(Find<TextBox>("RampStartTickBox").Text, out intVal))
                scrollConfig.RampStartTick = intVal;
            if (TryParseInt(Find<TextBox>("RampEveryTicksBox").Text, out intVal))
                scrollConfig.RampEveryTicks = intVal;
            if (TryParseDouble(Find<TextBox>("RampStepLinesBox").Text, out dblVal))
                scrollConfig.RampStepLines = dblVal;
            if (TryParseDouble(Find<TextBox>("MaxLinesPerTickBox").Text, out dblVal))
                scrollConfig.MaxLinesPerTick = dblVal;

            scrollConfig.ResetTimeoutMs = (int)Math.Round(Find<Slider>("ResetTimeoutSlider").Value);
            scrollConfig.ResetOnDirectionChange = Check("ResetOnDirectionToggle").IsChecked == true;
            scrollConfig.AntiBounceMs = (int)Math.Round(Find<Slider>("AntiBounceSlider").Value);

            scrollConfig.VelocityBoostEnabled = Check("VelocityBoostToggle").IsChecked == true;
            if (TryParseDouble(Find<TextBox>("VelocityThresholdBox").Text, out dblVal))
                scrollConfig.VelocityBoostThresholdTps = dblVal;
            if (TryParseDouble(Find<TextBox>("VelocityBonusBox").Text, out dblVal))
                scrollConfig.VelocityBoostLines = dblVal;

            scrollConfig.AutoSetWindowsLinesToOne = Check("AutoWinLinesToggle").IsChecked == true;
            scrollConfig.NagaOnly = Check("ScrollNagaOnlyToggle").IsChecked == true;
            scrollConfig.ActiveInPrecisionTactile = Check("ScrollModePrecisionToggle").IsChecked == true;
            scrollConfig.ActiveInTactile = Check("ScrollModeTactileToggle").IsChecked == true;
            scrollConfig.ActiveInFreeSpin = Check("ScrollModeFreeSpinToggle").IsChecked == true;
            scrollConfig.ActiveWhenModeUnknown = Check("ScrollModeUnknownToggle").IsChecked == true;

            scrollConfig.ReverseVertical = Check("ReverseVerticalToggle").IsChecked == true;
            scrollConfig.ShiftVerticalToHorizontal = Check("ShiftHorizontalToggle").IsChecked == true;
            scrollConfig.BypassWhenCtrlHeld = Check("BypassCtrlZoomToggle").IsChecked == true;
            scrollConfig.PauseWhenRemoteKvmActive = Check("PauseRemoteKvmToggle").IsChecked == true;
            scrollConfig.ReverseHorizontal = Check("ReverseHorizontalToggle").IsChecked == true;
            scrollConfig.HorizontalMultiplier = Math.Round(Find<Slider>("HorizontalMultSlider").Value, 2);
            scrollConfig.ExcludedProcesses = (Find<TextBox>("ExcludedProcessesBox").Text ?? "").Trim();
            scrollConfig.MinimizeToTray = Check("MinimizeToTrayToggle").IsChecked == true;
            string injectionMode = Tag("ScrollInjectionModePicker");
            scrollConfig.InjectionMode = String.IsNullOrEmpty(injectionMode) ? "auto" : injectionMode.Trim();
        }

        private void ApplyLiveScrollConfigChange()
        {
            ReadUiIntoScrollConfig();
            ScrollConfig snapshot = scrollConfig.Clone();
            snapshot.Normalize();
            if (scrollHost != null)
                scrollHost.UpdateConfig(snapshot);
            RenderScrollCurvePreview(snapshot);
        }

        private void RenderScrollCurvePreview()
        {
            ScrollConfig snapshot = scrollConfig.Clone();
            snapshot.Normalize();
            RenderScrollCurvePreview(snapshot);
        }

        private void RenderScrollCurvePreview(ScrollConfig config)
        {
            var grid = Find<Grid>("ScrollCurvePreview");
            if (grid == null)
                return;
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var values = new double[CurveSampleTicks.Length];
            double maxVal = 1.0;
            for (int i = 0; i < CurveSampleTicks.Length; i++)
            {
                string label;
                double lines = StagedScrollCalculator.EvaluateLinesForTick(CurveSampleTicks[i], 0.0, config, out label);
                values[i] = Math.Max(0.0, lines);
                if (values[i] > maxVal)
                    maxVal = values[i];
            }

            const double maxBarHeight = 84.0;
            for (int i = 0; i < CurveSampleTicks.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                double ratio = values[i] / maxVal;
                double barHeight = Math.Max(4.0, Math.Round(ratio * maxBarHeight));
                bool inRamp = config.ProgressiveRampEnabled && CurveSampleTicks[i] >= config.RampStartTick;

                var barStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(2, 0, 2, 0)
                };
                barStack.Children.Add(new TextBlock
                {
                    Text = values[i].ToString("0.#", CultureInfo.InvariantCulture),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = inRamp ? DeepAccent : Muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 2)
                });
                barStack.Children.Add(new Border
                {
                    Width = 22,
                    Height = barHeight,
                    CornerRadius = new CornerRadius(4, 4, 1, 1),
                    Background = inRamp ? DeepAccent : Accent,
                    ToolTip = "Tick " + CurveSampleTicks[i] + ": " + values[i].ToString("0.##", CultureInfo.InvariantCulture) + " lines"
                });
                System.Windows.Controls.Grid.SetRow(barStack, 0);
                System.Windows.Controls.Grid.SetColumn(barStack, i);
                grid.Children.Add(barStack);

                var tickLabel = new TextBlock
                {
                    Text = "T" + CurveSampleTicks[i].ToString(CultureInfo.InvariantCulture),
                    FontSize = 10.5,
                    Foreground = Muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0)
                };
                System.Windows.Controls.Grid.SetRow(tickLabel, 1);
                System.Windows.Controls.Grid.SetColumn(tickLabel, i);
                grid.Children.Add(tickLabel);
            }
        }

        private void RefreshScrollHud()
        {
            if (scrollHost == null)
                return;
            ScrollTelemetrySnapshot snap = scrollHost.GetTelemetry();
            if (snap == null)
                return;

            Text("HudStreakTick").Text = snap.StreakTicks.ToString(CultureInfo.InvariantCulture);
            Text("HudStageLabel").Text = String.IsNullOrEmpty(snap.StageLabel) ? "Idle" : snap.StageLabel;
            Text("HudLinesPerTick").Text = snap.EffectiveLines.ToString("0.0", CultureInfo.InvariantCulture);
            Text("HudTicksPerSec").Text = snap.TicksPerSecond.ToString("0.0", CultureInfo.InvariantCulture) + " t/s";
            Text("HudSessionLines").Text = snap.SessionLines.ToString("0.0", CultureInfo.InvariantCulture);
            Text("HudWinLines").Text = snap.WindowsScrollLines == -1
                ? "Page"
                : snap.WindowsScrollLines > 0
                    ? snap.WindowsScrollLines.ToString(CultureInfo.InvariantCulture)
                    : "\u2014";

            string dirTag = snap.LastWasHorizontal ? " H" : "";
            Text("HudDeltaFlow").Text = FormatSigned(snap.LastRawDelta) + " \u2192 " + FormatSigned(snap.LastInjectedDelta) + dirTag;

            string winDetail = snap.WindowsScrollLines == -1
                ? "Windows wheel setting: 1 screen/notch"
                : snap.WindowsScrollLines > 0
                    ? "Windows wheel setting: " + snap.WindowsScrollLines + " line(s)/notch"
                    : "Windows wheel setting: unavailable";
            if (snap.HookRunning && snap.OriginalWindowsScrollLines != 0 && snap.WindowsScrollLines != snap.OriginalWindowsScrollLines)
            {
                string origLabel = snap.OriginalWindowsScrollLines == -1
                    ? "1 screen"
                    : snap.OriginalWindowsScrollLines.ToString(CultureInfo.InvariantCulture);
                winDetail += " (restores to " + origLabel + " on stop)";
            }
            if (!String.IsNullOrEmpty(scrollHost.LastError))
                winDetail += "  \u00B7  " + scrollHost.LastError;
            Text("WindowsLinesInfo").Text = winDetail;

            var pill = Find<Border>("StagedScrollStatusPill");
            var pillText = Text("StagedScrollStatusText");
            string stateLabel = String.IsNullOrEmpty(snap.StateText) ? (snap.HookRunning ? "Active" : "Paused") : snap.StateText;
            if (!snap.HookRunning)
            {
                pill.Background = StoppedBg;
                pill.BorderBrush = LineBrush;
                pillText.Foreground = Muted;
            }
            else if (!String.IsNullOrEmpty(snap.ExcludedProcess))
            {
                pill.Background = AmberBg;
                pill.BorderBrush = AmberBorder;
                pillText.Foreground = AmberInk;
                stateLabel = "Bypassed (" + snap.ExcludedProcess + ")";
            }
            else if (stateLabel.StartsWith("Paused", StringComparison.OrdinalIgnoreCase)
                || stateLabel.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) >= 0
                || stateLabel.StartsWith("Pass-through", StringComparison.OrdinalIgnoreCase)
                || stateLabel.IndexOf("fallback", StringComparison.OrdinalIgnoreCase) >= 0
                || !String.IsNullOrEmpty(scrollHost.LastError))
            {
                pill.Background = AmberBg;
                pill.BorderBrush = AmberBorder;
                pillText.Foreground = AmberInk;
            }
            else
            {
                pill.Background = Pale;
                pill.BorderBrush = Accent;
                pillText.Foreground = DeepAccent;
            }
            pillText.Text = stateLabel;
        }

        private static string FormatSigned(int value)
        {
            if (value > 0) return "+" + value.ToString(CultureInfo.InvariantCulture);
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static bool TryParseInt(string text, out int value)
        {
            return Int32.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseDouble(string text, out double value)
        {
            return Double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static string BuildScrollTestPadContent()
        {
            var sb = new StringBuilder();
            string[] chapterTitles = {
                "Fine Positioning & Line Stepping",
                "Short Burst Control (2–4 Ticks)",
                "Mid-Range Reading Cadence (5–8 Ticks)",
                "Ramp Transition Threshold (9–12 Ticks)",
                "Sustained Scroll Momentum (13–20 Ticks)",
                "Long Document Navigation",
                "Codebase & Log Scanning",
                "Reverse Direction Reset Check",
                "Horizontal Shift+Wheel Check",
                "High-Speed Flick & Velocity Boost",
                "Final Stretch & Return to Top"
            };
            for (int line = 1; line <= 220; line++)
            {
                if ((line - 1) % 20 == 0)
                {
                    int chapter = (line - 1) / 20;
                    string title = chapter < chapterTitles.Length ? chapterTitles[chapter] : "Section " + (chapter + 1);
                    if (line > 1)
                        sb.AppendLine();
                    sb.AppendLine(String.Format(CultureInfo.InvariantCulture, "=== [Line {0:000}] CHAPTER {1}: {2} ===", line, chapter + 1, title));
                    continue;
                }
                string sample;
                switch (line % 5)
                {
                    case 0: sample = "Checkpoint marker — stop here on a single tick to verify 1-line precision."; break;
                    case 1: sample = "Watch the Streak Tick counter climb as consecutive detents stay within the timeout."; break;
                    case 2: sample = "Consistent wheel cadence keeps the curve predictable across editors and browsers."; break;
                    case 3: sample = "Try reversing direction mid-streak to confirm whether your streak resets immediately."; break;
                    default: sample = "Hold Ctrl while scrolling to verify zoom bypass stays unscaled by the engine."; break;
                }
                sb.AppendLine(String.Format(CultureInfo.InvariantCulture, "{0:000} | {1}", line, sample));
            }
            return sb.ToString();
        }
    }
}
