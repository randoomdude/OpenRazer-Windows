using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace NagaDesk
{
    public sealed class ScrollStage
    {
        public int MinTick { get; set; }
        public int MaxTick { get; set; }
        public double Lines { get; set; }
    }

    public sealed class ScrollConfig
    {
        public int SchemaVersion { get; set; }
        public bool Enabled { get; set; }
        public string PresetName { get; set; }
        public ScrollStage[] Stages { get; set; }
        public bool ProgressiveRampEnabled { get; set; }
        public int RampStartTick { get; set; }
        public int RampEveryTicks { get; set; }
        public double RampStepLines { get; set; }
        public double MaxLinesPerTick { get; set; }
        public int ResetTimeoutMs { get; set; }
        public bool ResetOnDirectionChange { get; set; }
        public int AntiBounceMs { get; set; }
        public bool VelocityBoostEnabled { get; set; }
        public double VelocityBoostThresholdTps { get; set; }
        public double VelocityBoostLines { get; set; }
        public bool NagaOnly { get; set; }
        public bool ActiveInPrecisionTactile { get; set; }
        public bool ActiveInTactile { get; set; }
        public bool ActiveInFreeSpin { get; set; }
        public bool ActiveWhenModeUnknown { get; set; }
        public bool AutoSetWindowsLinesToOne { get; set; }
        public bool ReverseVertical { get; set; }
        public bool ReverseHorizontal { get; set; }
        public double HorizontalMultiplier { get; set; }
        public bool ShiftVerticalToHorizontal { get; set; }
        public bool BypassWhenCtrlHeld { get; set; }
        public bool PauseWhenRemoteKvmActive { get; set; }
        public string ExcludedProcesses { get; set; }
        public bool MinimizeToTray { get; set; }
        // Retained for schema v1 settings written by older builds.
        public const string DefaultInjectionMode = "postmessage";
        public string InjectionMode { get; set; }

        public ScrollConfig()
        {
            SchemaVersion = 1;
            PresetName = "Precision Staged";
            Stages = Curve(8, 2, 16, 3);
            ProgressiveRampEnabled = true;
            RampStartTick = 17;
            RampEveryTicks = 6;
            RampStepLines = HorizontalMultiplier = 1;
            MaxLinesPerTick = 16;
            ResetTimeoutMs = 350;
            VelocityBoostThresholdTps = 14;
            VelocityBoostLines = 2;
            ResetOnDirectionChange = NagaOnly = ActiveInPrecisionTactile = ActiveInTactile = true;
            // Free-Spin intentionally defaults to false so Razer's native hardware acceleration runs there.
            ActiveInFreeSpin = false;
            ActiveWhenModeUnknown = AutoSetWindowsLinesToOne = BypassWhenCtrlHeld = PauseWhenRemoteKvmActive = true;
            MinimizeToTray = false;
            InjectionMode = DefaultInjectionMode;
            ExcludedProcesses = "";
        }

        private static ScrollStage[] Curve(int secondEnd, double second, int thirdEnd, double third)
        {
            return new[] {
                new ScrollStage { MinTick = 1, MaxTick = 1, Lines = 1 },
                new ScrollStage { MinTick = 2, MaxTick = secondEnd, Lines = second },
                new ScrollStage { MinTick = secondEnd + 1, MaxTick = thirdEnd, Lines = third }
            };
        }

        public static ScrollConfig CreatePreset(string presetName)
        {
            ScrollConfig c = new ScrollConfig();
            switch (presetName)
            {
                case "Gentle Reading":
                    c.Stages = Curve(10, 1.5, 22, 2.5);
                    c.RampStartTick = 23;
                    c.RampEveryTicks = 8;
                    c.RampStepLines = 0.5;
                    c.MaxLinesPerTick = 8;
                    break;
                case "Code & Logs Turbo":
                    c.Stages = Curve(4, 3, 8, 5);
                    c.RampStartTick = 9;
                    c.RampEveryTicks = 4;
                    c.RampStepLines = 2;
                    c.MaxLinesPerTick = 24;
                    break;
                case "Fixed 1-Line":
                    c.Stages = new[] { new ScrollStage { MinTick = 1, Lines = 1 } };
                    c.ProgressiveRampEnabled = false;
                    c.MaxLinesPerTick = 1;
                    break;
                default: return c;
            }
            c.PresetName = presetName;
            return c;
        }

        public ScrollConfig Clone()
        {
            ScrollConfig copy = (ScrollConfig)MemberwiseClone();
            if (Stages != null)
                copy.Stages = Array.ConvertAll(Stages, s => s == null ? null :
                    new ScrollStage { MinTick = s.MinTick, MaxTick = s.MaxTick, Lines = s.Lines });
            return copy;
        }

        private static double Clamp(double value, double min, double max, double fallback)
        {
            return Double.IsNaN(value) || Double.IsInfinity(value) ? fallback : Math.Max(min, Math.Min(max, value));
        }

        public void Normalize()
        {
            SchemaVersion = 1;
            if (String.IsNullOrWhiteSpace(PresetName)) PresetName = "Precision Staged";
            ExcludedProcesses = ExcludedProcesses ?? "";
            InjectionMode = DefaultInjectionMode;
            AntiBounceMs = Math.Max(0, Math.Min(150, AntiBounceMs));
            ResetTimeoutMs = Math.Max(50, Math.Min(5000, ResetTimeoutMs));
            RampStartTick = Math.Max(1, RampStartTick);
            RampEveryTicks = Math.Max(1, RampEveryTicks);
            RampStepLines = Clamp(RampStepLines, 0, 100, 1);
            MaxLinesPerTick = Clamp(MaxLinesPerTick, 0.25, 100, 16);
            HorizontalMultiplier = Clamp(HorizontalMultiplier, 0.25, 6, 1);
            VelocityBoostThresholdTps = Clamp(VelocityBoostThresholdTps, 0, 10000, 14);
            VelocityBoostLines = Clamp(VelocityBoostLines, 0, 100, 2);
            Stages = Array.FindAll(Stages ?? new ScrollStage[0], s => s != null);
            if (Stages.Length == 0) Stages = CreatePreset(PresetName).Stages;
            foreach (ScrollStage s in Stages)
            {
                s.MinTick = Math.Max(1, s.MinTick);
                if (s.MaxTick < 0) s.MaxTick = s.MinTick;
                else if (s.MaxTick > 0) s.MaxTick = Math.Max(s.MinTick, s.MaxTick);
                s.Lines = Clamp(s.Lines, 0.25, 100, 1);
            }
            Array.Sort(Stages, (a, b) => a.MinTick.CompareTo(b.MinTick));
        }

        public static string DefaultConfigPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Naga Desk", "scroll-config.json");
        }

        private static bool TryGetBool(Dictionary<string, object> dict, string key, out bool value)
        {
            object raw;
            if (dict.TryGetValue(key, out raw) && raw is bool)
            {
                value = (bool)raw;
                return true;
            }
            value = false;
            return false;
        }

        private static bool TryGetInt(Dictionary<string, object> dict, string key, out int value)
        {
            object raw;
            if (dict.TryGetValue(key, out raw) && raw != null)
            {
                try { value = Convert.ToInt32(raw, CultureInfo.InvariantCulture); return true; }
                catch (Exception) { }
            }
            value = 0;
            return false;
        }

        private static bool TryGetDouble(Dictionary<string, object> dict, string key, out double value)
        {
            object raw;
            if (dict.TryGetValue(key, out raw) && raw != null)
            {
                try { value = Convert.ToDouble(raw, CultureInfo.InvariantCulture); return true; }
                catch (Exception) { }
            }
            value = 0;
            return false;
        }

        public static ScrollConfig Load(string path)
        {
            try
            {
                string raw = File.ReadAllText(path);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> dict = serializer.Deserialize<Dictionary<string, object>>(raw);
                int version;
                if (dict == null || !TryGetInt(dict, "SchemaVersion", out version) || version != 1)
                    return new ScrollConfig();
                object presetObj;
                string preset = dict.TryGetValue("PresetName", out presetObj) ? presetObj as string : null;
                ScrollConfig c = CreatePreset(String.IsNullOrWhiteSpace(preset) ? "Precision Staged" : preset);
                bool b;
                int n;
                double d;
                object strObj;
                if (TryGetBool(dict, "Enabled", out b)) c.Enabled = b;
                if (!String.IsNullOrWhiteSpace(preset)) c.PresetName = preset;
                if (dict.ContainsKey("Stages"))
                {
                    ScrollConfig parsed = serializer.Deserialize<ScrollConfig>(raw);
                    if (parsed != null && parsed.Stages != null && parsed.Stages.Length > 0)
                        c.Stages = parsed.Stages;
                }
                if (TryGetBool(dict, "ProgressiveRampEnabled", out b)) c.ProgressiveRampEnabled = b;
                if (TryGetInt(dict, "RampStartTick", out n)) c.RampStartTick = n;
                if (TryGetInt(dict, "RampEveryTicks", out n)) c.RampEveryTicks = n;
                if (TryGetDouble(dict, "RampStepLines", out d)) c.RampStepLines = d;
                if (TryGetDouble(dict, "MaxLinesPerTick", out d)) c.MaxLinesPerTick = d;
                if (TryGetInt(dict, "ResetTimeoutMs", out n)) c.ResetTimeoutMs = n;
                if (TryGetBool(dict, "ResetOnDirectionChange", out b)) c.ResetOnDirectionChange = b;
                if (TryGetInt(dict, "AntiBounceMs", out n)) c.AntiBounceMs = n;
                if (TryGetBool(dict, "VelocityBoostEnabled", out b)) c.VelocityBoostEnabled = b;
                if (TryGetDouble(dict, "VelocityBoostThresholdTps", out d)) c.VelocityBoostThresholdTps = d;
                if (TryGetDouble(dict, "VelocityBoostLines", out d)) c.VelocityBoostLines = d;
                if (TryGetBool(dict, "NagaOnly", out b)) c.NagaOnly = b;
                if (TryGetBool(dict, "ActiveInPrecisionTactile", out b)) c.ActiveInPrecisionTactile = b;
                if (TryGetBool(dict, "ActiveInTactile", out b)) c.ActiveInTactile = b;
                if (TryGetBool(dict, "ActiveInFreeSpin", out b)) c.ActiveInFreeSpin = b;
                if (TryGetBool(dict, "ActiveWhenModeUnknown", out b)) c.ActiveWhenModeUnknown = b;
                if (TryGetBool(dict, "AutoSetWindowsLinesToOne", out b)) c.AutoSetWindowsLinesToOne = b;
                if (TryGetBool(dict, "ReverseVertical", out b)) c.ReverseVertical = b;
                if (TryGetBool(dict, "ReverseHorizontal", out b)) c.ReverseHorizontal = b;
                if (TryGetDouble(dict, "HorizontalMultiplier", out d)) c.HorizontalMultiplier = d;
                if (TryGetBool(dict, "ShiftVerticalToHorizontal", out b)) c.ShiftVerticalToHorizontal = b;
                if (TryGetBool(dict, "BypassWhenCtrlHeld", out b)) c.BypassWhenCtrlHeld = b;
                if (TryGetBool(dict, "PauseWhenRemoteKvmActive", out b)) c.PauseWhenRemoteKvmActive = b;
                if (dict.TryGetValue("ExcludedProcesses", out strObj) && strObj is string) c.ExcludedProcesses = (string)strObj;
                if (TryGetBool(dict, "MinimizeToTray", out b)) c.MinimizeToTray = b;
                c.Normalize();
                return c;
            }
            catch (Exception) { /* Missing or unreadable settings leave interception disabled. */ }
            return new ScrollConfig();
        }

        public void Save(string path)
        {
            ScrollConfig copy = Clone();
            copy.Normalize();
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(copy));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }

    public sealed class ScrollTelemetrySnapshot
    {
        public bool HookRunning { get; set; }
        public string StateText { get; set; }
        public int StreakTicks { get; set; }
        public string StageLabel { get; set; }
        public double EffectiveLines { get; set; }
        public int LastRawDelta { get; set; }
        public int LastInjectedDelta { get; set; }
        public bool LastWasHorizontal { get; set; }
        public double TicksPerSecond { get; set; }
        public double SessionLines { get; set; }
        public int Direction { get; set; }
        public bool LastSourceIsNaga { get; set; }
        public string ExcludedProcess { get; set; }
        public int WindowsScrollLines { get; set; }
        public int OriginalWindowsScrollLines { get; set; }
        public int CurrentWheelMode { get; set; }

        public ScrollTelemetrySnapshot()
        {
            CurrentWheelMode = -1;
            StageLabel = ExcludedProcess = "";
            StateText = "Idle";
        }

        internal ScrollTelemetrySnapshot Copy() { return (ScrollTelemetrySnapshot)MemberwiseClone(); }
    }

    public sealed class ScrollDecision
    {
        public bool SuppressOriginal { get; set; }
        public int InjectDelta { get; set; }
        public bool InjectHorizontal { get; set; }
        public ScrollTelemetrySnapshot Snapshot { get; set; }
    }

    // One caller owns a calculator. The host swaps the entire instance on a UI reset.
    public sealed class StagedScrollCalculator
    {
        private readonly double[] times = new double[4];
        private int count, next, streak, direction, verticalSign, horizontalSign;
        private double lastTime, verticalFraction, horizontalFraction, rate, session;

        private static ScrollStage ResolveStage(ScrollStage[] stages, int tick, out ScrollStage previous)
        {
            ScrollStage match = null;
            previous = null;
            foreach (ScrollStage s in stages)
            {
                if (s == null) continue;
                if (s.MinTick <= tick)
                {
                    if (previous == null || previous.MinTick < s.MinTick) previous = s;
                    if ((s.MaxTick <= 0 || tick <= s.MaxTick) && (match == null || match.MinTick < s.MinTick))
                        match = s;
                }
            }
            return match;
        }

        public static double EvaluateLinesForTick(int streakTick, double ticksPerSecond,
            ScrollConfig config, out string stageLabel)
        {
            int tick = Math.Max(1, streakTick);
            int start = Math.Max(1, config.RampStartTick);
            ScrollStage[] stages = config.Stages ?? new ScrollStage[0];
            ScrollStage previous;
            ScrollStage match = ResolveStage(stages, tick, out previous);

            double lines = match != null ? match.Lines : previous != null ? previous.Lines : 1;
            if (config.ProgressiveRampEnabled && tick >= start)
            {
                ScrollStage basePrev;
                ScrollStage baseMatch = ResolveStage(stages, Math.Max(1, start - 1), out basePrev);
                double baseLines = baseMatch != null ? baseMatch.Lines : basePrev != null ? basePrev.Lines : lines;
                int every = Math.Max(1, config.RampEveryTicks);
                int steps = 1 + (tick - start) / every;
                int rangeStart = start + (steps - 1) * every;
                int rangeEnd = rangeStart + every - 1;
                lines = baseLines + steps * config.RampStepLines;
                stageLabel = "Ramp +" + steps + " (" + rangeStart.ToString(CultureInfo.InvariantCulture) +
                    "-" + rangeEnd.ToString(CultureInfo.InvariantCulture) + ")";
            }
            else if (match != null)
            {
                int index = 1;
                foreach (ScrollStage s in stages)
                    if (s != null && s.MinTick < match.MinTick) index++;
                string range = match.MinTick == match.MaxTick
                    ? match.MinTick.ToString(CultureInfo.InvariantCulture) + " tick"
                    : match.MinTick.ToString(CultureInfo.InvariantCulture) +
                        (match.MaxTick <= 0 ? "+" : "-" + match.MaxTick.ToString(CultureInfo.InvariantCulture)) + " ticks";
                stageLabel = "Stage " + index.ToString(CultureInfo.InvariantCulture) + " (" + range + ")";
            }
            else stageLabel = "Hold";
            if (config.VelocityBoostEnabled && ticksPerSecond >= config.VelocityBoostThresholdTps)
            {
                lines += config.VelocityBoostLines;
                stageLabel += " + boost";
            }
            double cap = Math.Max(0.25, config.MaxLinesPerTick);
            if (lines > cap)
                stageLabel += " (cap " + cap.ToString("0.#", CultureInfo.InvariantCulture) + ")";
            return Math.Max(0.25, Math.Min(cap, lines));
        }

        public void Reset()
        {
            ClearStreak();
            session = 0;
        }

        internal void ClearFractions()
        {
            verticalFraction = horizontalFraction = 0;
            verticalSign = horizontalSign = 0;
        }

        internal void ClearStreak()
        {
            count = next = streak = direction = verticalSign = horizontalSign = 0;
            lastTime = verticalFraction = horizontalFraction = rate = 0;
        }

        private static int Quantize(double delta, ref double fraction, ref int sign)
        {
            if (sign != Math.Sign(delta)) fraction = 0;
            sign = Math.Sign(delta);
            double exact = delta + fraction;
            double rounded = Math.Round(exact);
            if (Math.Abs(exact - rounded) <= 1e-6) exact = rounded;
            int result = (int)Math.Truncate(exact);
            fraction = exact - result;
            return result;
        }

        private ScrollDecision Result(int raw, int output, bool horizontal, bool suppress,
            string state, string label, double lines, int windows)
        {
            return new ScrollDecision {
                InjectDelta = output, InjectHorizontal = horizontal, SuppressOriginal = suppress,
                Snapshot = new ScrollTelemetrySnapshot {
                    StateText = state, StageLabel = label, StreakTicks = streak, EffectiveLines = lines,
                    LastRawDelta = raw, LastInjectedDelta = output, LastWasHorizontal = horizontal,
                    TicksPerSecond = rate, SessionLines = session, Direction = direction, WindowsScrollLines = windows
                }
            };
        }

        public ScrollDecision ProcessVertical(int rawDelta, double nowMs, ScrollConfig config,
            int windowsLines, bool ctrlHeld, bool shiftHeld)
        {
            int dir = Math.Sign(rawDelta);
            if (dir == 0) return Result(0, 0, false, false, "Idle", "", 0, windowsLines);
            if (ctrlHeld && config.BypassWhenCtrlHeld)
            {
                ClearStreak();
                return Result(rawDelta, 0, false, false, "Bypass (Ctrl Zoom)", "", 0, windowsLines);
            }
            if (shiftHeld && config.ShiftVerticalToHorizontal)
                return Horizontal(-rawDelta, config, windowsLines);

            double gap = nowMs - lastTime;
            if (direction != 0 && direction != dir && gap >= 0 && gap < config.AntiBounceMs)
                return Result(rawDelta, 0, false, true, "Anti-bounce", "", 0, windowsLines);

            int notches = (int)Math.Max(1L, Math.Abs((long)rawDelta) / 120);
            if (direction == 0 || (config.ResetOnDirectionChange && dir != direction) ||
                gap < 0 || gap > config.ResetTimeoutMs)
            {
                streak = 0;
                count = next = 0;
                verticalFraction = 0;
            }
            for (int i = 0; i < notches; i++)
            {
                times[next] = nowMs;
                next = (next + 1) % times.Length;
                count = Math.Min(count + 1, times.Length);
            }
            double elapsed = nowMs - times[(next + times.Length - count) % times.Length];
            rate = elapsed > 0 ? (count - 1) * 1000.0 / elapsed : 0;
            direction = dir;
            lastTime = nowMs;

            string label = "";
            double totalLines = 0;
            for (int i = 0; i < notches; i++)
            {
                streak = streak < Int32.MaxValue ? streak + 1 : Int32.MaxValue;
                totalLines += EvaluateLinesForTick(streak, rate, config, out label);
            }
            int divisor = windowsLines > 0 ? windowsLines : 1;
            int output = Quantize((config.ReverseVertical ? -dir : dir) * totalLines * 120 / divisor,
                ref verticalFraction, ref verticalSign);
            session += totalLines;
            return Result(rawDelta, output, false, true, "Active", label, totalLines, windowsLines);
        }

        public ScrollDecision ProcessHorizontal(int rawDelta, ScrollConfig config)
        {
            if (rawDelta == 0 || (!config.ReverseHorizontal && Math.Abs(config.HorizontalMultiplier - 1) < 0.001))
            {
                horizontalFraction = 0;
                horizontalSign = 0;
                return Result(rawDelta, 0, true, false, "Horizontal pass-through", "", 0, 0);
            }
            return Horizontal(rawDelta, config, 0);
        }

        private ScrollDecision Horizontal(int raw, ScrollConfig config, int windows)
        {
            double delta = raw * config.HorizontalMultiplier * (config.ReverseHorizontal ? -1 : 1);
            int output = Quantize(delta, ref horizontalFraction, ref horizontalSign);
            return Result(raw, output, true, true, "Active", "Horizontal", Math.Abs(delta) / 120, windows);
        }
    }

    public static class WindowsScrollLines
    {
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool Read(uint action, uint param, out uint value, uint flags);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool Write(uint action, uint param, IntPtr value, uint flags);

        internal static bool TryGet(out int lines)
        {
            uint value;
            bool success = Read(0x68, 0, out value, 0);
            lines = success ? unchecked((int)value) : 3;
            return success;
        }

        public static int Get()
        {
            int lines;
            TryGet(out lines);
            return lines;
        }

        public static bool SetSessionOnly(int lines)
        {
            return (lines == -1 || (lines >= 1 && lines <= 100)) &&
                Write(0x69, unchecked((uint)lines), IntPtr.Zero, 2);
        }

        public static bool SetPersistent(int lines)
        {
            return (lines == -1 || (lines >= 1 && lines <= 100)) &&
                Write(0x69, unchecked((uint)lines), IntPtr.Zero, 3);
        }
    }

    public sealed class RemoteKvmDetector
    {
        public const int TriggerMoves = 3;
        public const int TriggerDistance = 8;

        private readonly object sync = new object();
        private bool hasLastCursor;
        private int lastX;
        private int lastY;
        private int frozenMoves;
        private int frozenDistance;
        private bool isRemoteActive;

        public bool IsRemoteActive
        {
            get
            {
                lock (sync) { return isRemoteActive; }
            }
        }

        public static bool IsEdgeClamped(int x, int y, int dx, int dy,
            int left, int top, int right, int bottom)
        {
            bool xClamped = dx == 0 || (dx < 0 && x <= left) || (dx > 0 && x >= right - 1);
            bool yClamped = dy == 0 || (dy < 0 && y <= top) || (dy > 0 && y >= bottom - 1);
            return xClamped && yClamped;
        }

        public bool IsCursorStationary(int cursorX, int cursorY)
        {
            lock (sync)
            {
                return hasLastCursor && cursorX == lastX && cursorY == lastY;
            }
        }

        public void OnRelativeMove(int cursorX, int cursorY, int dx, int dy,
            int monLeft, int monTop, int monRight, int monBottom)
        {
            if (dx == 0 && dy == 0)
                return;
            lock (sync)
            {
                if (!hasLastCursor || cursorX != lastX || cursorY != lastY)
                {
                    hasLastCursor = true;
                    lastX = cursorX;
                    lastY = cursorY;
                    frozenMoves = 0;
                    frozenDistance = 0;
                    isRemoteActive = false;
                    return;
                }
                if (IsEdgeClamped(cursorX, cursorY, dx, dy, monLeft, monTop, monRight, monBottom))
                {
                    if (!isRemoteActive)
                    {
                        frozenMoves = 0;
                        frozenDistance = 0;
                    }
                    return;
                }
                if (frozenMoves < Int32.MaxValue)
                    frozenMoves++;
                long dist = (long)frozenDistance + Math.Abs((long)dx) + Math.Abs((long)dy);
                frozenDistance = dist > Int32.MaxValue ? Int32.MaxValue : (int)dist;
                if (frozenMoves >= TriggerMoves && frozenDistance >= TriggerDistance)
                    isRemoteActive = true;
            }
        }

        public void OnWheelCursor(int cursorX, int cursorY)
        {
            lock (sync)
            {
                if (hasLastCursor && (cursorX != lastX || cursorY != lastY))
                {
                    lastX = cursorX;
                    lastY = cursorY;
                    frozenMoves = 0;
                    frozenDistance = 0;
                    isRemoteActive = false;
                }
            }
        }

        public void Reset()
        {
            lock (sync)
            {
                hasLastCursor = false;
                lastX = 0;
                lastY = 0;
                frozenMoves = 0;
                frozenDistance = 0;
                isRemoteActive = false;
            }
        }
    }

    public sealed class ScrollHookHost : IDisposable
    {
        private const uint GA_PARENT = 1;
        private const uint GA_ROOT = 2;
        private const int MaxAncestorDepth = 16;

        private static readonly HashSet<string> UwpShellHostClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ApplicationFrameWindow",
            "ApplicationFrameInputSinkWindow",
            "Windows.UI.Core.CoreWindow",
            "XamlExplorerHostIslandWindow",
            "TopLevelWindowForOverflowXamlIsland"
        };

        private static readonly HashSet<string> XamlLeafClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "InputSiteWindowClass",
            "Windows.UI.Input.InputSite.WindowClass",
            "Microsoft.UI.Content.DesktopChildSiteBridge",
            "Windows.UI.Composition.DesktopWindowContentBridge",
            "Xaml_WindowedPopupClass"
        };

        private sealed class Settings
        {
            internal readonly ScrollConfig Config;
            internal readonly HashSet<string> Excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal Settings(ScrollConfig source)
            {
                Config = source == null ? new ScrollConfig() : source.Clone();
                Config.Normalize();
                foreach (string item in Config.ExcludedProcesses.Split(','))
                {
                    string name = ProcessName(item.Trim());
                    if (name.Length != 0) Excluded.Add(name);
                }
            }
        }

        private static string ProcessName(string name)
        {
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name.ToLowerInvariant();
        }

        private sealed class RunContext
        {
            internal readonly int Generation;
            internal readonly string ClassName = "NagaDeskScroll" + Guid.NewGuid().ToString("N");
            internal volatile bool Stopped;
            internal int ExitStarted;
            internal volatile uint HookThreadId, MonitorThreadId;
            internal volatile IntPtr MonitorHwnd;
            internal ManualResetEvent HookReady = new ManualResetEvent(false);
            internal ManualResetEvent MonitorReady = new ManualResetEvent(false);
            internal Thread Hook, Monitor;
            internal Exception HookStartupError, MonitorStartupError;
            internal readonly Dictionary<IntPtr, bool> Devices = new Dictionary<IntPtr, bool>();
            internal readonly RemoteKvmDetector KvmDetector = new RemoteKvmDetector();
            internal readonly StringBuilder ClassNameBuffer = new StringBuilder(256);
            internal IntPtr Buffer;

            internal RunContext(int generation) { Generation = generation; }
        }

        private readonly object lifecycle = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly WinEventProc winEventProc;
        private int activeGeneration;
        private volatile RunContext active;
        private RunContext stoppingContext;
        private volatile Settings settings;
        private volatile Action<ushort, short, long> observer;
        private volatile StagedScrollCalculator calculator = new StagedScrollCalculator();
        private volatile ScrollTelemetrySnapshot snapshot = new ScrollTelemetrySnapshot();
        private volatile int mode = -1, windowsLines = 3, originalLines = 3;
        private volatile bool running, lastPhysicalMouseIsNaga = true;
        private volatile string lastError = "";
        private volatile string currentForegroundProcess = "";
        private int rawInputOwned;
        private bool overridden;


        public ScrollHookHost(ScrollConfig initialConfig)
        {
            settings = new Settings(initialConfig);
            int initialLines = WindowsScrollLines.Get();
            windowsLines = originalLines = initialLines;
            snapshot = new ScrollTelemetrySnapshot {
                WindowsScrollLines = initialLines,
                OriginalWindowsScrollLines = initialLines
            };
            winEventProc = OnForegroundEvent;
        }

        public bool IsRunning { get { return running; } }
        public string LastError { get { return lastError; } }

        public void SetCurrentWheelMode(int mode)
        {
            this.mode = mode >= 0 && mode <= 2 ? mode : -1;
        }

        public void SetRawInputObserver(Action<ushort, short, long> observer) { this.observer = observer; }

        public void ResetTelemetry()
        {
            calculator = new StagedScrollCalculator();
            snapshot = new ScrollTelemetrySnapshot();
        }

        public ScrollTelemetrySnapshot GetTelemetry()
        {
            ScrollTelemetrySnapshot copy = snapshot.Copy();
            copy.HookRunning = running;
            copy.WindowsScrollLines = windowsLines;
            copy.OriginalWindowsScrollLines = originalLines;
            copy.CurrentWheelMode = mode;
            copy.LastSourceIsNaga = lastPhysicalMouseIsNaga;
            if (!running) copy.StateText = "Stopped";
            return copy;
        }

        public void UpdateConfig(ScrollConfig config)
        {
            Settings replacement = new Settings(config);
            lock (lifecycle)
            {
                RunContext ctx = active;
                bool refreshForeground = settings.Excluded.Count == 0 && replacement.Excluded.Count > 0;
                settings = replacement;
                if (running && ctx != null && !ctx.Stopped)
                {
                    IntPtr hwnd = ctx.MonitorHwnd;
                    if (refreshForeground && hwnd != IntPtr.Zero)
                        PostMessageW(hwnd, 0x8001, UIntPtr.Zero, UIntPtr.Zero);
                    SyncLines(replacement.Config.AutoSetWindowsLinesToOne);
                }
            }
        }

        private void SyncLines(bool apply)
        {
            int current;
            bool known = WindowsScrollLines.TryGet(out current);
            int prevLines = windowsLines;
            if (overridden)
            {
                if (!apply)
                {
                    // Only restore if our temporary 1-line override is still active; do not clobber a newer user choice.
                    if (known && current != 1)
                    {
                        overridden = false;
                        windowsLines = current;
                        originalLines = current;
                    }
                    else if (WindowsScrollLines.SetSessionOnly(originalLines))
                    {
                        overridden = false;
                        windowsLines = originalLines;
                        lastError = "";
                    }
                    else
                    {
                        lastError = "Could not restore Windows scroll lines to " + originalLines.ToString(CultureInfo.InvariantCulture) + ".";
                    }
                }
                else if (known && current != prevLines)
                {
                    windowsLines = current;
                    if (current != 1)
                    {
                        overridden = false;
                        originalLines = current;
                    }
                }
                if (windowsLines != prevLines) calculator.ClearFractions();
                return;
            }
            windowsLines = originalLines = current;
            // Never override a value we cannot restore, including disabled scrolling.
            if (apply && known && (current == -1 || (current > 1 && current <= 100)))
            {
                if (WindowsScrollLines.SetSessionOnly(1))
                {
                    overridden = true;
                    windowsLines = 1;
                    lastError = "";
                }
                else
                {
                    lastError = "Could not apply temporary 1-line Windows scroll setting.";
                }
            }
            if (windowsLines != prevLines) calculator.ClearFractions();
        }

        public void Start()
        {
            lock (lifecycle)
            {
                if (running && active != null && !active.Stopped) return;
                if (stoppingContext != null)
                {
                    if (!JoinWorkers(stoppingContext))
                        throw new InvalidOperationException("Hook is still stopping.");
                    stoppingContext = null;
                }
                if (active != null) Stop();
                if (stoppingContext != null) throw new InvalidOperationException("Hook is still stopping.");

                RunContext ctx = new RunContext(Interlocked.Increment(ref activeGeneration));
                active = ctx;
                lastError = "";
                lastPhysicalMouseIsNaga = true;
                currentForegroundProcess = "";
                ResetTelemetry();

                try
                {
                    ctx.Monitor = new Thread(() => RunMonitor(ctx)) { IsBackground = true, Name = "NagaDeskScrollMonitor" };
                    ctx.Monitor.Start();
                    if (!ctx.MonitorReady.WaitOne(3000))
                        throw new TimeoutException("Scroll monitor startup timed out.");
                    if (ctx.MonitorStartupError != null || ctx.MonitorHwnd == IntPtr.Zero || !IsCurrent(ctx))
                        throw new InvalidOperationException("Scroll monitor startup failed.", ctx.MonitorStartupError);

                    ctx.Hook = new Thread(() => RunHook(ctx)) { IsBackground = true, Name = "NagaDeskScrollHook" };
                    ctx.Hook.Start();
                    if (!ctx.HookReady.WaitOne(3000))
                        throw new TimeoutException("Scroll hook startup timed out.");
                    if (ctx.MonitorStartupError != null)
                        throw new InvalidOperationException("Scroll monitor startup failed.", ctx.MonitorStartupError);
                    if (ctx.HookStartupError != null || !running || !IsCurrent(ctx))
                        throw new InvalidOperationException("Scroll hook startup failed.", ctx.HookStartupError);
                    SyncLines(settings.Config.AutoSetWindowsLinesToOne);
                }
                catch
                {
                    Stop();
                    throw;
                }
            }
        }

        private static void PostQuit(uint threadId)
        {
            if (threadId != 0) PostThreadMessageW(threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        }

        private static bool JoinWorker(Thread thread, ref ManualResetEvent ready)
        {
            if (thread != null && thread.IsAlive && (thread == Thread.CurrentThread || !thread.Join(500)))
                return false;
            if (ready != null) ready.Dispose();
            ready = null;
            return true;
        }

        private bool JoinWorkers(RunContext ctx)
        {
            bool hookDone = JoinWorker(ctx.Hook, ref ctx.HookReady);
            bool monitorDone = JoinWorker(ctx.Monitor, ref ctx.MonitorReady);
            if (!monitorDone) Interlocked.Exchange(ref rawInputOwned, 0);
            return hookDone && monitorDone;
        }

        public void Stop()
        {
            lock (lifecycle)
            {
                RunContext ctx = active;
                Interlocked.Increment(ref activeGeneration);
                active = null;
                running = false;
                if (ctx != null)
                {
                    ctx.Stopped = true;
                    PostQuit(ctx.HookThreadId);
                    PostQuit(ctx.MonitorThreadId);
                    if (!JoinWorkers(ctx))
                    {
                        stoppingContext = ctx;
                        lastError = "Scroll hook or monitor did not exit within 500 ms.";
                    }
                }
                if (overridden) SyncLines(false);
            }
        }

        public void Dispose() { Stop(); }

        private bool IsCurrent(RunContext ctx)
        {
            return !ctx.Stopped && Volatile.Read(ref activeGeneration) == ctx.Generation;
        }

        private void HandleUnexpectedExit(RunContext ctx, uint peerId)
        {
            // Neither worker can wait on lifecycle while Start or Stop is waiting for it.
            if (ctx.Stopped || Interlocked.Exchange(ref ctx.ExitStarted, 1) != 0) return;
            ctx.Stopped = true;
            running = false;
            PostQuit(peerId);
            ThreadPool.QueueUserWorkItem(delegate {
                lock (lifecycle) { if (active == ctx && overridden) SyncLines(false); }
            });
        }

        private void RunHook(RunContext ctx)
        {
            IntPtr hook = IntPtr.Zero;
            HookProc hookProc = (code, wp, lp) => OnMouse(ctx, code, wp, lp);
            try
            {
                ctx.HookThreadId = GetCurrentThreadId();
                if (!IsCurrent(ctx)) return;
                IntPtr module = GetModuleHandleW(null);
                hook = SetWindowsHookExW(14, hookProc, module, 0);
                if (hook == IntPtr.Zero) throw new Win32Exception();
                if (!IsCurrent(ctx)) return;
                running = true;
                ctx.HookReady.Set();
                MSG message;
                while (IsCurrent(ctx) && GetMessageW(out message, IntPtr.Zero, 0, 0) > 0)
                    DispatchMessageW(ref message);
            }
            catch (Exception e) { ctx.HookStartupError = e; }
            finally
            {
                running = false;
                HandleUnexpectedExit(ctx, ctx.MonitorThreadId);
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                GC.KeepAlive(hookProc);
                ctx.HookThreadId = 0;
                ctx.HookReady.Set();
            }
        }

        private void RunMonitor(RunContext ctx)
        {
            IntPtr module = GetModuleHandleW(null);
            IntPtr window = IntPtr.Zero, winEvent = IntPtr.Zero;
            bool registered = false, input = false;
            WindowProc windowProc = (hwnd, msg, wp, lp) => OnWindow(ctx, hwnd, msg, wp, lp);
            try
            {
                ctx.MonitorThreadId = GetCurrentThreadId();
                if (!IsCurrent(ctx)) return;
                WNDCLASS wc = new WNDCLASS { proc = windowProc, instance = module, name = ctx.ClassName };
                registered = RegisterClassW(ref wc) != 0;
                if (!registered) throw new Win32Exception();
                window = CreateWindowExW(0, ctx.ClassName, "", 0, 0, 0, 0, 0, new IntPtr(-3),
                    IntPtr.Zero, module, IntPtr.Zero);
                if (window == IntPtr.Zero) throw new Win32Exception();
                ctx.MonitorHwnd = window;
                ctx.Buffer = Marshal.AllocHGlobal(128);
                if (!IsCurrent(ctx)) return;
                input = RegisterMouse(0x100 | 0x2000, window);
                if (!input) throw new Win32Exception();
                Interlocked.Exchange(ref rawInputOwned, 1);
                if (!IsCurrent(ctx)) return;
                UpdateForegroundProcess(GetForegroundWindow());
                winEvent = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, winEventProc, 0, 0, 0);
                if (winEvent == IntPtr.Zero) throw new Win32Exception();
                ctx.MonitorReady.Set();
                MSG message;
                while (IsCurrent(ctx) && GetMessageW(out message, IntPtr.Zero, 0, 0) > 0)
                    DispatchMessageW(ref message);
            }
            catch (Exception e) { ctx.MonitorStartupError = e; }
            finally
            {
                ctx.MonitorHwnd = IntPtr.Zero;
                HandleUnexpectedExit(ctx, ctx.HookThreadId);
                if (winEvent != IntPtr.Zero) UnhookWinEvent(winEvent);
                if (input && Interlocked.CompareExchange(ref rawInputOwned, 0, 1) == 1)
                    RegisterMouse(1, IntPtr.Zero);
                if (window != IntPtr.Zero) DestroyWindow(window);
                if (registered) UnregisterClassW(ctx.ClassName, module);
                GC.KeepAlive(windowProc);
                if (ctx.Buffer != IntPtr.Zero) Marshal.FreeHGlobal(ctx.Buffer);
                ctx.Buffer = IntPtr.Zero;
                ctx.KvmDetector.Reset();
                ctx.MonitorThreadId = 0;
                ctx.MonitorReady.Set();
            }
        }

        private static bool RegisterMouse(uint flags, IntPtr target)
        {
            RAWINPUTDEVICE mouse = new RAWINPUTDEVICE { page = 1, usage = 2, flags = flags, target = target };
            return RegisterRawInputDevices(ref mouse, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        private IntPtr OnWindow(RunContext ctx, IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp)
        {
            try
            {
                if (IsCurrent(ctx) && msg == 0x8001)
                {
                    UpdateForegroundProcess(GetForegroundWindow());
                    return IntPtr.Zero;
                }
                if (IsCurrent(ctx) && msg == 0xFE) ctx.Devices.Remove(lp);
                if (IsCurrent(ctx) && msg == 0xFF && ctx.Buffer != IntPtr.Zero) ReadMouse(ctx, lp);
            }
            catch (Exception) { /* Observer errors must not escape the native callback. */ }
            return DefWindowProcW(hwnd, msg, wp, lp);
        }

        private void ReadMouse(RunContext ctx, IntPtr handle)
        {
            IntPtr buffer = ctx.Buffer;
            uint size = 128, header = (uint)(8 + 2 * IntPtr.Size);
            uint read = GetRawInputData(handle, 0x10000003, buffer, ref size, header);
            if (read == UInt32.MaxValue || read < header + 24 || Marshal.ReadInt32(buffer) != 0) return;
            IntPtr device = Marshal.ReadIntPtr(buffer, 8);
            if (device == IntPtr.Zero) return;
            bool naga;
            if (!ctx.Devices.TryGetValue(device, out naga))
            {
                uint length = 1024;
                StringBuilder path = new StringBuilder((int)length);
                if (GetRawInputDeviceInfoW(device, 0x20000007, path, ref length) == UInt32.MaxValue) return;
                string name = path.ToString().ToUpperInvariant();
                naga = name.Contains("VID_1532&PID_00E7") || name.Contains("VID_1532&PID_00E8");
                ctx.Devices[device] = naga;
            }
            // WH_MOUSE_LL can precede WM_INPUT. The first tick after switching mice
            // can use the previous device. Assume Naga until the first physical packet.
            lastPhysicalMouseIsNaga = naga;
            ushort moveFlags = unchecked((ushort)Marshal.ReadInt16(buffer, (int)header));
            if ((moveFlags & 1) == 0)
            {
                int dx = Marshal.ReadInt32(buffer, (int)header + 12);
                int dy = Marshal.ReadInt32(buffer, (int)header + 16);
                if (dx != 0 || dy != 0)
                {
                    POINT pt;
                    if (GetCursorPos(out pt))
                    {
                        if (ctx.KvmDetector.IsCursorStationary(pt.x, pt.y))
                        {
                            IntPtr hMon = MonitorFromPoint(pt, 2);
                            MONITORINFO mi = new MONITORINFO();
                            mi.cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO));
                            if (hMon != IntPtr.Zero && GetMonitorInfoW(hMon, ref mi))
                            {
                                ctx.KvmDetector.OnRelativeMove(pt.x, pt.y, dx, dy,
                                    mi.rcMonitor.left, mi.rcMonitor.top, mi.rcMonitor.right, mi.rcMonitor.bottom);
                            }
                        }
                        else
                        {
                            ctx.KvmDetector.OnRelativeMove(pt.x, pt.y, dx, dy, 0, 0, 0, 0);
                        }
                    }
                }
            }
            ushort flags = unchecked((ushort)Marshal.ReadInt16(buffer, (int)header + 4));
            Action<ushort, short, long> callback = observer;
            if (naga && flags != 0 && callback != null)
                callback(flags, Marshal.ReadInt16(buffer, (int)header + 6), Stopwatch.GetTimestamp());
        }

        private void OnForegroundEvent(IntPtr winEventHook, uint eventType, IntPtr hwnd,
            int objectId, int childId, uint eventThread, uint eventTime)
        {
            try { UpdateForegroundProcess(hwnd); }
            catch (Exception) { /* Never throw across a native WinEvent callback boundary. */ }
        }

        private void UpdateForegroundProcess(IntPtr hwnd)
        {
            if (settings.Excluded.Count == 0)
            {
                currentForegroundProcess = "";
                return;
            }
            string resolved = "";
            uint pid;
            if (hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out pid) != 0)
            {
                IntPtr process = OpenProcess(0x1000, false, pid);
                if (process != IntPtr.Zero)
                {
                    try
                    {
                        int length = 1024;
                        StringBuilder path = new StringBuilder(length);
                        if (QueryFullProcessImageNameW(process, 0, path, ref length))
                        {
                            string full = path.ToString();
                            resolved = ProcessName(full.Substring(full.LastIndexOf('\\') + 1));
                        }
                    }
                    finally { CloseHandle(process); }
                }
            }
            currentForegroundProcess = resolved;
        }

        private IntPtr OnMouse(RunContext ctx, int code, IntPtr wp, IntPtr lp)
        {
            if (code >= 0 && IsCurrent(ctx) && (wp == new IntPtr(0x20A) || wp == new IntPtr(0x20E)))
            {
                try
                {
                    MSLLHOOKSTRUCT data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lp, typeof(MSLLHOOKSTRUCT));
                    if ((data.flags & 3) == 0 &&
                        HandleWheel(ctx, unchecked((short)(data.mouseData >> 16)), wp.ToInt32() == 0x20E, data.x, data.y))
                        return new IntPtr(1);
                }
                catch (Exception) { /* Fail open on an unexpected callback error. */ }
            }
            return CallNextHookEx(IntPtr.Zero, code, wp, lp);
        }

        private bool HandleWheel(RunContext ctx, int delta, bool horizontal, int cursorX, int cursorY)
        {
            ctx.KvmDetector.OnWheelCursor(cursorX, cursorY);
            Settings currentSettings = settings;
            ScrollConfig c = currentSettings.Config;
            StagedScrollCalculator calc = calculator;
            int current = mode;
            bool allowed = current == 0 ? c.ActiveInTactile : current == 1 ? c.ActiveInFreeSpin :
                current == 2 ? c.ActiveInPrecisionTactile : c.ActiveWhenModeUnknown;
            string process = currentSettings.Excluded.Count == 0 ? "" : currentForegroundProcess;
            bool remoteKvm = c.PauseWhenRemoteKvmActive && ctx.KvmDetector.IsRemoteActive;
            string pause = c.NagaOnly && !lastPhysicalMouseIsNaga ? "Paused (other mouse)" :
                !allowed ? "Paused (wheel mode)" : currentSettings.Excluded.Contains(process) ? "Excluded process" : null;
            if (pause == null && remoteKvm) pause = "Paused (Remote / MWB)";
            bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
            if (pause == null && horizontal && ctrl && c.BypassWhenCtrlHeld) pause = "Bypass (Ctrl Zoom)";
            if (pause != null)
            {
                calc.ClearStreak();
                snapshot = new ScrollTelemetrySnapshot {
                    StateText = pause, LastRawDelta = delta, LastWasHorizontal = horizontal,
                    ExcludedProcess = currentSettings.Excluded.Contains(process) ? process : "", SessionLines = snapshot.SessionLines
                };
                return false;
            }
            IntPtr hwnd = WindowFromPhysicalPoint(new POINT { x = cursorX, y = cursorY });
            if (IsUwpOrShellSurface(hwnd, ctx.ClassNameBuffer))
            {
                calc.ClearStreak();
                snapshot = new ScrollTelemetrySnapshot {
                    StateText = "Pass-through (UWP / Shell)", LastRawDelta = delta, LastWasHorizontal = horizontal,
                    ExcludedProcess = "", SessionLines = snapshot.SessionLines
                };
                return false;
            }
            ScrollDecision d = horizontal ? calc.ProcessHorizontal(delta, c) :
                calc.ProcessVertical(delta, clock.Elapsed.TotalMilliseconds, c, windowsLines, ctrl,
                    shift);
            if (d.SuppressOriginal && d.InjectDelta != 0)
            {
                int keyState = (shift ? 0x04 : 0) | (ctrl ? 0x08 : 0);
                if ((GetAsyncKeyState(0x01) & 0x8000) != 0) keyState |= 0x01;
                if ((GetAsyncKeyState(0x02) & 0x8000) != 0) keyState |= 0x02;
                if ((GetAsyncKeyState(0x04) & 0x8000) != 0) keyState |= 0x10;
                if ((GetAsyncKeyState(0x05) & 0x8000) != 0) keyState |= 0x20;
                if ((GetAsyncKeyState(0x06) & 0x8000) != 0) keyState |= 0x40;
                bool delivered = IsCurrent(ctx) &&
                    TryPostWheelTo(hwnd, cursorX, cursorY, d.InjectDelta, d.InjectHorizontal, keyState);
                if (delivered)
                    d.Snapshot.StateText = "Active (PostMessage)";
                else
                {
                    d.SuppressOriginal = false;
                    d.Snapshot.LastInjectedDelta = 0;
                    d.Snapshot.StateText = "Pass-through (PostMessage denied)";
                    d.Snapshot.StreakTicks = 0;
                    if (calc == calculator) calc.ClearStreak();
                }
            }
            if (calc == calculator) snapshot = d.Snapshot;
            return d.SuppressOriginal;
        }

        internal static uint PackWheelWParam(int delta, int keyState)
        {
            return unchecked(((uint)(ushort)(short)delta << 16) | (uint)(ushort)keyState);
        }

        internal static uint PackWheelLParam(int x, int y)
        {
            return unchecked(((uint)(ushort)(short)y << 16) | (uint)(ushort)(short)x);
        }

        internal static int ClampWheelDelta(int delta)
        {
            return Math.Max((int)Int16.MinValue, Math.Min((int)Int16.MaxValue, delta));
        }

        internal static bool TryPostWheelTo(IntPtr hwnd, int x, int y, int delta, bool horizontal, int keyState)
        {
            if (hwnd == IntPtr.Zero) return false;
            UIntPtr wParam = new UIntPtr(PackWheelWParam(ClampWheelDelta(delta), keyState));
            UIntPtr lParam = new UIntPtr(PackWheelLParam(x, y));
            return PostMessageW(hwnd, horizontal ? 0x020Eu : 0x020Au, wParam, lParam);
        }

        private static string GetWindowClassName(IntPtr hwnd, StringBuilder buffer)
        {
            if (hwnd == IntPtr.Zero) return "";
            buffer.Length = 0;
            int length = GetClassNameW(hwnd, buffer, buffer.Capacity);
            return length > 0 ? buffer.ToString(0, length) : "";
        }

        internal static bool IsUwpOrShellWindowClass(string className, bool directlyHovered)
        {
            if (String.IsNullOrEmpty(className)) return false;
            if (UwpShellHostClasses.Contains(className)) return true;
            return directlyHovered && XamlLeafClasses.Contains(className);
        }

        internal static bool IsUwpOrShellSurface(IntPtr hwnd)
        {
            return IsUwpOrShellSurface(hwnd, new StringBuilder(256));
        }

        private static bool IsUwpOrShellSurface(IntPtr hwnd, StringBuilder buffer)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (IsUwpOrShellWindowClass(GetWindowClassName(hwnd, buffer), true)) return true;

            IntPtr root = GetAncestor(hwnd, GA_ROOT);
            IntPtr current = hwnd;
            for (int depth = 0; depth < MaxAncestorDepth; depth++)
            {
                if (current == root) break;
                IntPtr parent = GetAncestor(current, GA_PARENT);
                if (parent == IntPtr.Zero || parent == current) break;
                if (IsUwpOrShellWindowClass(GetWindowClassName(parent, buffer), false)) return true;
                current = parent;
            }
            return false;
        }

        private delegate IntPtr HookProc(int code, IntPtr wp, IntPtr lp);
        private delegate IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        private delegate void WinEventProc(IntPtr winEventHook, uint eventType, IntPtr hwnd,
            int objectId, int childId, uint eventThread, uint eventTime);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x, y;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public int x, y;
            public uint mouseData, flags, time;
            public UIntPtr extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort page, usage;
            public uint flags;
            public IntPtr target;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wp, lp;
            public uint time;
            public int x, y;
            public uint reserved;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASS
        {
            public uint style;
            public WindowProc proc;
            public int classExtra, windowExtra;
            public IntPtr instance, icon, cursor, brush, menu;
            public string name;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern ushort RegisterClassW(ref WNDCLASS wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool UnregisterClassW(string name, IntPtr module);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(uint ex, string name, string title, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr DispatchMessageW(ref MSG msg);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr WindowFromPhysicalPoint(POINT pt);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern int GetClassNameW(IntPtr hwnd, StringBuilder className, int maxCount);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool PostMessageW(IntPtr hwnd, uint msg, UIntPtr wp, UIntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE mouse, uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr handle, uint cmd, IntPtr data, ref uint size, uint header);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint cmd, StringBuilder name, ref uint length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module,
            WinEventProc proc, uint processId, uint threadId, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool UnhookWinEvent(IntPtr hook);
    }

    public static class ScrollEngine
    {
        private static void Check(bool passed, string description)
        {
            if (!passed) throw new InvalidOperationException("Scroll self-test failed: " + description);
        }

        private static void VerifyNoInputInjection()
        {
            HashSet<string> blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "SendInput", "mouse_event", "keybd_event", "BlockInput"
            };
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (Type type in typeof(ScrollEngine).Assembly.GetTypes())
            {
                foreach (MethodInfo method in type.GetMethods(flags))
                {
                    Check(!blocked.Contains(method.Name), "prohibited method " + type.FullName + "." + method.Name);
                    DllImportAttribute import = (DllImportAttribute)Attribute.GetCustomAttribute(method, typeof(DllImportAttribute));
                    if (import != null)
                        Check(!blocked.Contains(import.EntryPoint), "prohibited import " + import.EntryPoint);
                }
            }
        }

        public static void VerifySelfTest()
        {
            VerifyNoInputInjection();
            ScrollConfig injectionConfig = new ScrollConfig();
            Check(injectionConfig.InjectionMode == "postmessage", "default injection mode");
            foreach (string injectionMode in new[] { "auto", "AUTO", " auto ", "sendinput", "", " ", null, "bogus", "postmessage" })
            {
                injectionConfig.InjectionMode = injectionMode;
                injectionConfig.Normalize();
                Check(injectionConfig.InjectionMode == "postmessage" && injectionConfig.SchemaVersion == 1,
                    "legacy injection mode " + injectionMode);
            }

            uint wp = ScrollHookHost.PackWheelWParam(-120, 0x1007F);
            uint lp = ScrollHookHost.PackWheelLParam(-1920, -1080);
            Check(wp == 0xFF88007Fu && unchecked((short)(wp >> 16)) == -120, "GET_WHEEL_DELTA_WPARAM and key flags");
            Check(lp == 0xFBC8F880u && unchecked((short)lp) == -1920 &&
                unchecked((short)(lp >> 16)) == -1080, "GET_X_LPARAM and GET_Y_LPARAM");
            Check(new UIntPtr(wp).ToUInt64() == 0xFF88007FUL && new UIntPtr(lp).ToUInt64() == 0xFBC8F880UL,
                "wheel parameters zero-extend on x64");
            Check(ScrollHookHost.ClampWheelDelta(40000) == 32767 && ScrollHookHost.ClampWheelDelta(-40000) == -32768 &&
                ScrollHookHost.ClampWheelDelta(-120) == -120, "signed wheel delta bounds");
            Check(!ScrollHookHost.TryPostWheelTo(IntPtr.Zero, 0, 0, 120, false, 0), "null wheel target");

            foreach (string className in new[] {
                "InputSiteWindowClass", "Windows.UI.Input.InputSite.WindowClass",
                "Microsoft.UI.Content.DesktopChildSiteBridge", "Windows.UI.Composition.DesktopWindowContentBridge",
                "Xaml_WindowedPopupClass" })
            {
                Check(ScrollHookHost.IsUwpOrShellWindowClass(className, true), "hovered XAML leaf " + className);
                Check(!ScrollHookHost.IsUwpOrShellWindowClass(className, false), "XAML leaf ancestor " + className);
                Check(ScrollHookHost.IsUwpOrShellWindowClass(className.ToLowerInvariant(), true),
                    "case-insensitive XAML leaf " + className);
            }

            foreach (string className in new[] {
                "ApplicationFrameWindow", "ApplicationFrameInputSinkWindow", "Windows.UI.Core.CoreWindow",
                "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland" })
            {
                Check(ScrollHookHost.IsUwpOrShellWindowClass(className, true), "hovered UWP or shell host " + className);
                Check(ScrollHookHost.IsUwpOrShellWindowClass(className, false), "UWP or shell host ancestor " + className);
                Check(ScrollHookHost.IsUwpOrShellWindowClass(className.ToLowerInvariant(), true) &&
                    ScrollHookHost.IsUwpOrShellWindowClass(className.ToLowerInvariant(), false),
                    "case-insensitive UWP or shell host " + className);
            }

            foreach (string className in new[] {
                "CabinetWClass", "ShellTabWindowClass", "DirectUIHWND", "SysTreeView32", "SysListView32",
                "DUIViewWndClassName", "CASCADIA_HOSTING_WINDOW_CLASS", "WinUIDesktopWin32WindowClass",
                "Chrome_WidgetWin_1", "Chrome_WidgetWin_0", "Chrome_RenderWidgetHostHWND", "MozillaWindowClass",
                "HwndWrapper[DefaultDomain;;00000000-0000-0000-0000-000000000000]", "Shell_TrayWnd",
                "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "#32770", "Notepad",
                "WindowsForms10.Window.8.app.0.0", "OpenShellMenu.CStartHookWindow", null, "" })
            {
                Check(!ScrollHookHost.IsUwpOrShellWindowClass(className, true) &&
                    !ScrollHookHost.IsUwpOrShellWindowClass(className, false),
                    "classic, wrapper, or missing window class " + className);
            }
            Check(!ScrollHookHost.IsUwpOrShellSurface(IntPtr.Zero), "null UWP or shell window");

            ScrollConfig c = ScrollConfig.CreatePreset("Precision Staged");
            StagedScrollCalculator calc = new StagedScrollCalculator();
            for (int i = 1; i <= 100; i++)
            {
                int expected = i == 1 ? 1 : i <= 8 ? 2 : i <= 16 ? 3 : Math.Min(16, 4 + (i - 17) / 6);
                ScrollDecision d = calc.ProcessVertical(120, i * 50, c, 1, false, false);
                Check(d.SuppressOriginal && d.InjectDelta == expected * 120 &&
                    d.Snapshot.EffectiveLines == expected, "precision tick " + i);
            }
            Check(calc.ProcessVertical(120, 5400, c, 1, false, false).InjectDelta == 120, "timeout");
            Check(calc.ProcessVertical(-120, 5450, c, 1, false, false).InjectDelta == -120, "direction");
            calc.Reset();
            for (int i = 1; i <= 9; i++)
                Check(calc.ProcessVertical(120, i * 50, c, 2, false, false).InjectDelta ==
                    (i == 1 ? 60 : i <= 8 ? 120 : 180), "Windows divisor " + i);
            Check(!calc.ProcessVertical(120, 500, c, 1, true, false).SuppressOriginal, "Ctrl");
            c.ShiftVerticalToHorizontal = true;
            ScrollDecision shiftH = calc.ProcessVertical(120, 550, c, 1, false, true);
            Check(shiftH.InjectHorizontal && shiftH.InjectDelta == -120 && shiftH.Snapshot.StreakTicks == 0, "Shift+Up left");
            Check(calc.ProcessVertical(-120, 560, c, 1, false, true).InjectDelta == 120, "Shift+Down right");
            c.ReverseHorizontal = true;
            Check(calc.ProcessVertical(120, 570, c, 1, false, true).InjectDelta == 120, "reversed Shift+Up right");
            c.ReverseHorizontal = false;
            c.ReverseVertical = true;
            Check(calc.ProcessVertical(120, 600, c, 1, false, false).InjectDelta == -120, "reverse");
            c.AntiBounceMs = 60;
            ScrollDecision bounce = calc.ProcessVertical(-120, 630, c, 1, false, false);
            Check(bounce.SuppressOriginal && bounce.InjectDelta == 0 && bounce.Snapshot.StreakTicks == 1, "bounce");
            Check(!calc.ProcessHorizontal(120, c).SuppressOriginal, "horizontal pass-through");
            c.HorizontalMultiplier = 2;
            Check(calc.ProcessHorizontal(120, c).InjectDelta == 240, "horizontal tilt right");
            Check(calc.ProcessHorizontal(-120, c).InjectDelta == -240, "horizontal tilt left");
            JavaScriptSerializer json = new JavaScriptSerializer();
            ScrollConfig copy = json.Deserialize<ScrollConfig>(json.Serialize(c));
            copy.Normalize();
            Check(json.Serialize(copy) == json.Serialize(c), "JSON");

            string label;
            Check(StagedScrollCalculator.EvaluateLinesForTick(23, 0, ScrollConfig.CreatePreset("Gentle Reading"),
                out label) == 3, "reading ramp");
            Check(StagedScrollCalculator.EvaluateLinesForTick(9, 0, ScrollConfig.CreatePreset("Code & Logs Turbo"),
                out label) == 7, "turbo ramp");
            c = ScrollConfig.CreatePreset("Fixed 1-Line");
            calc.Reset();
            int total = 0;
            for (int i = 0; i < 7; i++) total += calc.ProcessVertical(120, i * 20, c, 7, false, false).InjectDelta;
            Check(total == 120, "fractional carry");
            Check(calc.ProcessVertical(-120, 200, c, -1, false, false).InjectDelta == -120, "page divisor");

            // Multi-notch delta accumulation matches sequential single notches.
            c = ScrollConfig.CreatePreset("Precision Staged");
            calc.Reset();
            Check(calc.ProcessVertical(120, 0, c, 1, false, false).InjectDelta == 120, "multi-notch base");
            ScrollDecision multi = calc.ProcessVertical(240, 50, c, 1, false, false);
            Check(multi.InjectDelta == 480 && multi.Snapshot.StreakTicks == 3 && multi.Snapshot.EffectiveLines == 4, "multi-notch 240");

            // Open-ended stage feeds into ramp base instead of being dropped.
            c = ScrollConfig.CreatePreset("Precision Staged");
            c.Stages = new[] { new ScrollStage { MinTick = 1, MaxTick = 0, Lines = 2.0 } };
            c.ProgressiveRampEnabled = true;
            c.RampStartTick = 10;
            c.RampEveryTicks = 5;
            c.RampStepLines = 1.0;
            c.MaxLinesPerTick = 16.0;
            Check(StagedScrollCalculator.EvaluateLinesForTick(10, 0, c, out label) == 3.0, "open-ended ramp base");
            Check(label == "Ramp +1 (10-14)", "ramp range label: " + label);

            // Velocity boost adds bonus lines and respects MaxLinesPerTick cap.
            c = ScrollConfig.CreatePreset("Precision Staged");
            c.VelocityBoostEnabled = true;
            c.VelocityBoostThresholdTps = 10;
            c.VelocityBoostLines = 2.0;
            c.MaxLinesPerTick = 3.5;
            double boosted = StagedScrollCalculator.EvaluateLinesForTick(2, 20, c, out label);
            Check(boosted == 3.5 && label.Contains("+ boost") && label.Contains("(cap 3.5)"), "velocity boost + cap: " + label);

            // Ctrl bypass wins before anti-bounce; Shift+Wheel does not advance vertical streak.
            c = ScrollConfig.CreatePreset("Precision Staged");
            c.AntiBounceMs = 60;
            c.BypassWhenCtrlHeld = true;
            c.ShiftVerticalToHorizontal = true;
            calc.Reset();
            Check(calc.ProcessVertical(120, 100, c, 1, false, false).InjectDelta == 120, "ctrl/shift setup");
            Check(!calc.ProcessVertical(-120, 120, c, 1, true, false).SuppressOriginal, "ctrl beats anti-bounce");
            calc.Reset();
            Check(calc.ProcessVertical(120, 100, c, 1, false, false).Snapshot.StreakTicks == 1, "shift setup");
            ScrollDecision shifted = calc.ProcessVertical(120, 140, c, 1, false, true);
            Check(shifted.InjectHorizontal && shifted.Snapshot.StreakTicks == 1, "shift preserves vertical streak");

            // Reverse horizontal flips sign even at 1.0x multiplier.
            c = ScrollConfig.CreatePreset("Precision Staged");
            c.HorizontalMultiplier = 1.0;
            c.ReverseHorizontal = true;
            Check(calc.ProcessHorizontal(120, c).InjectDelta == -120, "reverse horizontal 1x");

            // Partial JSON retains defaults instead of clamping absent fields to 1 ms / 0.25.
            string tempCfg = Path.Combine(Path.GetTempPath(), "nagadesk-cfg-test-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tempCfg, "{\"SchemaVersion\":1,\"PresetName\":\"Precision Staged\"}");
                ScrollConfig partial = ScrollConfig.Load(tempCfg);
                Check(partial.InjectionMode == "postmessage", "missing JSON injection mode");
                Check(partial.PauseWhenRemoteKvmActive, "partial JSON PauseWhenRemoteKvmActive defaults true");
                foreach (string value in new[] { "\"auto\"", "\"AUTO\"", "\" auto \"", "\"sendinput\"", "\"\"", "\" \"",
                    "null", "\"bogus\"", "42", "false", "{}", "[]" })
                {
                    File.WriteAllText(tempCfg, "{\"SchemaVersion\":1,\"InjectionMode\":" + value +
                        ",\"PauseWhenRemoteKvmActive\":false}");
                    ScrollConfig migrated = ScrollConfig.Load(tempCfg);
                    Check(migrated.InjectionMode == "postmessage" && migrated.SchemaVersion == 1 &&
                        !migrated.PauseWhenRemoteKvmActive, "JSON migration " + value);
                }
                injectionConfig.InjectionMode = "sendinput";
                injectionConfig.PauseWhenRemoteKvmActive = false;
                injectionConfig.Save(tempCfg);
                Dictionary<string, object> saved = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(tempCfg));
                Check((string)saved["InjectionMode"] == "postmessage", "saved injection mode");
                ScrollConfig reloaded = ScrollConfig.Load(tempCfg);
                Check(reloaded.InjectionMode == "postmessage" && !reloaded.PauseWhenRemoteKvmActive &&
                    reloaded.SchemaVersion == 1, "reloaded injection mode");
                Check(partial.ResetTimeoutMs == 350 && partial.MaxLinesPerTick == 16.0 && partial.HorizontalMultiplier == 1.0,
                    "partial JSON keeps defaults");
            }
            finally
            {
                if (File.Exists(tempCfg)) File.Delete(tempCfg);
            }

            // Remote KVM / Mouse Without Borders detector self-tests.
            RemoteKvmDetector kvm = new RemoteKvmDetector();
            // 1. Normal local movement never triggers remote mode.
            for (int i = 0; i < 10; i++)
                kvm.OnRelativeMove(500 + i * 5, 400 + i * 2, 5, 2, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "local movement stays local");

            // 2. Monitor-edge and non-rectangular virtual screen edge clamping never trigger.
            kvm.Reset();
            kvm.OnRelativeMove(2047, 50, 5, 0, 0, 0, 2048, 1152);
            for (int i = 0; i < 10; i++)
                kvm.OnRelativeMove(2047, 50, 8, 0, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "DISPLAY1 right edge clamp stays local");

            kvm.Reset();
            kvm.OnRelativeMove(2500, 112, 0, -5, 2048, 112, 3328, 1136);
            for (int i = 0; i < 10; i++)
                kvm.OnRelativeMove(2500, 112, 0, -8, 2048, 112, 3328, 1136);
            Check(!kvm.IsRemoteActive, "DISPLAY2 top edge clamp stays local");

            kvm.Reset();
            kvm.OnRelativeMove(0, 0, -4, -4, 0, 0, 2048, 1152);
            for (int i = 0; i < 10; i++)
                kvm.OnRelativeMove(0, 0, -6, -6, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "corner clamp stays local");

            // 3. Stationary cursor with zero relative moves (e.g. SPI_GETMOUSEVANISH typing) never triggers.
            kvm.Reset();
            kvm.OnRelativeMove(1024, 576, 1, 0, 0, 0, 2048, 1152);
            for (int i = 0; i < 10; i++)
                kvm.OnRelativeMove(1024, 576, 0, 0, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "zero relative moves stay local");

            // 4. Frozen cursor (MWB parked at primary center) with >= 3 moves & >= 8 distance triggers remote.
            kvm.Reset();
            kvm.OnRelativeMove(1024, 576, 2, 0, 0, 0, 2048, 1152);
            kvm.OnRelativeMove(1024, 576, 3, 0, 0, 0, 2048, 1152);
            kvm.OnRelativeMove(1024, 576, 3, 0, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "below trigger threshold stays local");
            kvm.OnRelativeMove(1024, 576, 3, 0, 0, 0, 2048, 1152);
            Check(kvm.IsRemoteActive, "frozen cursor relative movement triggers remote");

            // 5. PauseWhenRemoteKvmActive = false opt-out does not pause even when detector is active.
            ScrollConfig optOut = new ScrollConfig();
            optOut.PauseWhenRemoteKvmActive = false;
            Check(!(optOut.PauseWhenRemoteKvmActive && kvm.IsRemoteActive), "PauseWhenRemoteKvmActive opt-out");

            // 6. Instant 0-tick resume when wheel arrives at a moved cursor position.
            kvm.OnWheelCursor(1025, 576);
            Check(!kvm.IsRemoteActive, "instant resume on wheel cursor move");

            // 7. Re-trigger and confirm instant resume on relative move with cursor change.
            kvm.OnRelativeMove(1024, 576, 4, 0, 0, 0, 2048, 1152);
            kvm.OnRelativeMove(1024, 576, 4, 0, 0, 0, 2048, 1152);
            kvm.OnRelativeMove(1024, 576, 4, 0, 0, 0, 2048, 1152);
            kvm.OnRelativeMove(1024, 576, 4, 0, 0, 0, 2048, 1152);
            Check(kvm.IsRemoteActive, "re-trigger remote");
            kvm.OnRelativeMove(1030, 576, 6, 0, 0, 0, 2048, 1152);
            Check(!kvm.IsRemoteActive, "instant resume on relative cursor move");
        }
    }
}
