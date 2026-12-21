using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Input;

namespace NagaDesk
{
    // ------------------------------------------------------------------
    // JSON contract objects returned by naga_gui_backend.py.
    // All numeric/boolean members are nullable so a missing or null JSON
    // value can never make JavaScriptSerializer throw.
    // ------------------------------------------------------------------

    public sealed class ButtonLayerState
    {
        public string Kind { get; set; }
        public string Label { get; set; }
        public string Raw { get; set; }
        public bool? IsDefault { get; set; }
        public bool? MatchesLive { get; set; }
        public string LiveRaw { get; set; }
        public string LiveLabel { get; set; }
        public int? StoredFlag { get; set; }
        public string Error { get; set; }
        // Optional extension: a backend may report the layer's own factory block.
        public string DefaultRaw { get; set; }
    }

    public sealed class ButtonInfo
    {
        public int ButtonId { get; set; }
        public string HexId { get; set; }
        public string Name { get; set; }
        public string ShortLabel { get; set; }
        public string Group { get; set; }
        public int? PlateOrder { get; set; }
        public string DefaultRaw { get; set; }
        public ButtonLayerState Standard { get; set; }
        public ButtonLayerState Hypershift { get; set; }

        public ButtonLayerState Layer(int layer) { return layer == 1 ? Hypershift : Standard; }
        public string Title { get { return String.IsNullOrEmpty(Name) ? (String.IsNullOrEmpty(ShortLabel) ? "Button " + HexId : ShortLabel) : Name; } }
    }

    public sealed class ButtonMapData
    {
        public int? Bank { get; set; }
        public int? ActiveSlot { get; set; }
        public int? Mode { get; set; }
        public int[] Layers { get; set; }
        public int[] Inventory { get; set; }
        public string[] Warnings { get; set; }
        public ButtonInfo[] Buttons { get; set; }
    }

    public sealed class ButtonReport
    {
        public int? Bank { get; set; }
        public int? AppliedCount { get; set; }
        public int? SkippedCount { get; set; }
        public int? LiveSyncedCount { get; set; }
        public string[] Warnings { get; set; }
        public object Failed { get; set; }
        public object[] RolledBack { get; set; }
        public object[] RollbackErrors { get; set; }
    }

    public sealed class LocalProfileSummary
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Notes { get; set; }
        public string UpdatedAt { get; set; }
        public int? SourceBank { get; set; }
        public int? ButtonCount { get; set; }
    }

    public sealed class LocalProfileCorrupt
    {
        public string File { get; set; }
        public string Error { get; set; }
    }

    public sealed class LocalProfilesData
    {
        public string Directory { get; set; }
        public LocalProfileSummary[] Profiles { get; set; }
        public LocalProfileCorrupt[] Corrupt { get; set; }
    }

    public sealed class LocalProfileButton
    {
        public int ButtonId { get; set; }
        public int Layer { get; set; }
        public string Raw { get; set; }
        public string Label { get; set; }
    }

    public sealed class LocalProfileData
    {
        public int? SchemaVersion { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Notes { get; set; }
        public string DeviceModel { get; set; }
        public string CreatedAt { get; set; }
        public string UpdatedAt { get; set; }
        public int? SourceBank { get; set; }
        public LocalProfileButton[] Buttons { get; set; }
    }

    // ------------------------------------------------------------------
    // 7-byte Razer function block model.
    // ------------------------------------------------------------------

    public enum ButtonKind
    {
        Disabled,
        Mouse,
        Keyboard,
        TurboKeyboard,
        Macro,
        Dpi,
        DpiClutch,
        Profile,
        ProfileSlot,
        Media,
        DoubleClick,
        Hypershift,
        RepeatMouse,
        WheelCycle,
        Raw
    }

    public sealed class HidKey
    {
        public int Usage { get; set; }
        public string Name { get; set; }
        public override string ToString() { return Name; }
    }

    public sealed class ChoiceItem
    {
        public int Value { get; set; }
        public string Name { get; set; }
        public override string ToString() { return Name; }
    }

    public sealed class ButtonAction
    {
        public ButtonKind Kind { get; internal set; }
        public byte[] Block { get; internal set; }
        public string Label { get; internal set; }
        public int Modifiers { get; internal set; }
        public int Key { get; internal set; }
        public int Rate { get; internal set; }
        public int MouseButton { get; internal set; }
        public int Op { get; internal set; }
        public int Slot { get; internal set; }
        public int Usage { get; internal set; }
        public int DpiX { get; internal set; }
        public int DpiY { get; internal set; }
        public bool Native { get; internal set; }
        public string Hex { get { return ButtonCodec.ToHex(Block); } }
        public string SpacedHex { get { return ButtonCodec.ToSpacedHex(Block); } }
    }

    public static class ButtonCodec
    {
        public const int BlockLength = 7;
        public const int DefaultTurboRate = 0x8E;
        public const int DefaultTiltRate = 0x14;
        public const int MaxTurboRate = 255;

        private static readonly Dictionary<int, string> HidNames = new Dictionary<int, string>();
        private static readonly Dictionary<Key, int> KeyMap = new Dictionary<Key, int>();
        private static readonly List<HidKey> KeyList = new List<HidKey>();
        private static readonly Dictionary<int, string> MouseNames = new Dictionary<int, string>();
        private static readonly List<ChoiceItem> MouseList = new List<ChoiceItem>();
        private static readonly Dictionary<int, string> MediaNames = new Dictionary<int, string>();
        private static readonly List<ChoiceItem> MediaList = new List<ChoiceItem>();
        private static readonly string[] ModifierNames = { "Ctrl", "Shift", "Alt", "Win", "Right Ctrl", "Right Shift", "Right Alt", "Right Win" };

        static ButtonCodec()
        {
            for (int i = 0; i < 26; i++)
                HidNames[0x04 + i] = ((char)('A' + i)).ToString();
            string digits = "1234567890";
            for (int i = 0; i < digits.Length; i++)
                HidNames[0x1E + i] = digits[i].ToString();
            Name(0x28, "Enter"); Name(0x29, "Esc"); Name(0x2A, "Backspace"); Name(0x2B, "Tab"); Name(0x2C, "Space");
            Name(0x2D, "-"); Name(0x2E, "="); Name(0x2F, "["); Name(0x30, "]"); Name(0x31, "\\"); Name(0x32, "# (Non-US)");
            Name(0x33, ";"); Name(0x34, "'"); Name(0x35, "`"); Name(0x36, ","); Name(0x37, "."); Name(0x38, "/");
            Name(0x39, "Caps Lock");
            for (int i = 0; i < 12; i++)
                HidNames[0x3A + i] = "F" + (i + 1);
            Name(0x46, "Print Screen"); Name(0x47, "Scroll Lock"); Name(0x48, "Pause"); Name(0x49, "Insert"); Name(0x4A, "Home");
            Name(0x4B, "Page Up"); Name(0x4C, "Delete"); Name(0x4D, "End"); Name(0x4E, "Page Down");
            Name(0x4F, "Right Arrow"); Name(0x50, "Left Arrow"); Name(0x51, "Down Arrow"); Name(0x52, "Up Arrow");
            Name(0x53, "Num Lock"); Name(0x54, "Numpad /"); Name(0x55, "Numpad *"); Name(0x56, "Numpad -"); Name(0x57, "Numpad +");
            Name(0x58, "Numpad Enter");
            for (int i = 0; i < 9; i++)
                HidNames[0x59 + i] = "Numpad " + (i + 1);
            Name(0x62, "Numpad 0"); Name(0x63, "Numpad ."); Name(0x64, "\\ (Non-US)"); Name(0x65, "Menu");
            for (int i = 0; i < 12; i++)
                HidNames[0x68 + i] = "F" + (13 + i);
            string[] modifierKeys = { "Left Ctrl", "Left Shift", "Left Alt", "Left Win", "Right Ctrl", "Right Shift", "Right Alt", "Right Win" };
            for (int i = 0; i < modifierKeys.Length; i++)
                HidNames[0xE0 + i] = modifierKeys[i];

            KeyList.Add(new HidKey { Usage = 0, Name = "(modifier only)" });
            foreach (KeyValuePair<int, string> pair in HidNames.OrderBy(p => p.Key))
                if (pair.Key < 0xE0)
                    KeyList.Add(new HidKey { Usage = pair.Key, Name = pair.Value });

            // WPF Key -> USB HID usage page 0x07. Several WPF names alias the same value, so the
            // indexer is used instead of Add.
            for (int i = 0; i < 26; i++)
                KeyMap[(Key)((int)Key.A + i)] = 0x04 + i;
            for (int i = 1; i <= 9; i++)
                KeyMap[(Key)((int)Key.D0 + i)] = 0x1E + i - 1;
            KeyMap[Key.D0] = 0x27;
            KeyMap[Key.Enter] = 0x28; KeyMap[Key.Escape] = 0x29; KeyMap[Key.Back] = 0x2A; KeyMap[Key.Tab] = 0x2B; KeyMap[Key.Space] = 0x2C;
            KeyMap[Key.OemMinus] = 0x2D; KeyMap[Key.OemPlus] = 0x2E; KeyMap[Key.OemOpenBrackets] = 0x2F; KeyMap[Key.OemCloseBrackets] = 0x30;
            KeyMap[Key.OemPipe] = 0x31; KeyMap[Key.OemSemicolon] = 0x33; KeyMap[Key.OemQuotes] = 0x34; KeyMap[Key.OemTilde] = 0x35;
            KeyMap[Key.OemComma] = 0x36; KeyMap[Key.OemPeriod] = 0x37; KeyMap[Key.OemQuestion] = 0x38; KeyMap[Key.CapsLock] = 0x39;
            for (int i = 0; i < 12; i++)
                KeyMap[(Key)((int)Key.F1 + i)] = 0x3A + i;
            KeyMap[Key.PrintScreen] = 0x46; KeyMap[Key.Scroll] = 0x47; KeyMap[Key.Pause] = 0x48; KeyMap[Key.Insert] = 0x49;
            KeyMap[Key.Home] = 0x4A; KeyMap[Key.PageUp] = 0x4B; KeyMap[Key.Delete] = 0x4C; KeyMap[Key.End] = 0x4D; KeyMap[Key.PageDown] = 0x4E;
            KeyMap[Key.Right] = 0x4F; KeyMap[Key.Left] = 0x50; KeyMap[Key.Down] = 0x51; KeyMap[Key.Up] = 0x52;
            KeyMap[Key.NumLock] = 0x53; KeyMap[Key.Divide] = 0x54; KeyMap[Key.Multiply] = 0x55; KeyMap[Key.Subtract] = 0x56; KeyMap[Key.Add] = 0x57;
            for (int i = 1; i <= 9; i++)
                KeyMap[(Key)((int)Key.NumPad0 + i)] = 0x59 + i - 1;
            KeyMap[Key.NumPad0] = 0x62; KeyMap[Key.Decimal] = 0x63; KeyMap[Key.OemBackslash] = 0x64; KeyMap[Key.Apps] = 0x65;
            for (int i = 0; i < 12; i++)
                KeyMap[(Key)((int)Key.F13 + i)] = 0x68 + i;
            KeyMap[Key.LeftCtrl] = 0xE0; KeyMap[Key.LeftShift] = 0xE1; KeyMap[Key.LeftAlt] = 0xE2; KeyMap[Key.LWin] = 0xE3;
            KeyMap[Key.RightCtrl] = 0xE4; KeyMap[Key.RightShift] = 0xE5; KeyMap[Key.RightAlt] = 0xE6; KeyMap[Key.RWin] = 0xE7;

            Mouse(0x01, "Left Click", true); Mouse(0x02, "Right Click", true); Mouse(0x03, "Middle Click", true);
            Mouse(0x04, "Mouse Back", true); Mouse(0x05, "Mouse Forward", true);
            Mouse(0x09, "Scroll Up", true); Mouse(0x0A, "Scroll Down", true);
            Mouse(0x68, "Scroll Left", true); Mouse(0x69, "Scroll Right", true);

            Media(0xE9, "Volume Up"); Media(0xEA, "Volume Down"); Media(0xE2, "Mute"); Media(0xCD, "Play / Pause");
            Media(0xB5, "Next Track"); Media(0xB6, "Previous Track"); Media(0xB7, "Stop"); Media(0xB8, "Eject");
            Media(0xB3, "Fast Forward"); Media(0xB4, "Rewind");
            Media(0x6F, "Brightness Up"); Media(0x70, "Brightness Down");
            Media(0x183, "Media Player"); Media(0x18A, "Email"); Media(0x192, "Calculator"); Media(0x194, "My Computer");
            Media(0x221, "Browser Search"); Media(0x223, "Browser Home"); Media(0x224, "Browser Back");
            Media(0x225, "Browser Forward"); Media(0x226, "Browser Stop"); Media(0x227, "Browser Refresh");
            Media(0x22A, "Browser Favorites");
        }

        private static void Name(int usage, string name) { HidNames[usage] = name; }

        private static void Mouse(int id, string name, bool choice)
        {
            MouseNames[id] = name;
            if (choice)
                MouseList.Add(new ChoiceItem { Value = id, Name = name });
        }

        private static void Media(int usage, string name)
        {
            MediaNames[usage] = name;
            MediaList.Add(new ChoiceItem { Value = usage, Name = name });
        }

        // ---------------------------------------------------------- lookups

        public static IList<HidKey> KeyOptions { get { return KeyList; } }
        public static IList<ChoiceItem> MouseChoices { get { return MouseList; } }
        public static IList<ChoiceItem> MediaChoices { get { return MediaList; } }

        public static string KeyName(int usage)
        {
            string name;
            return HidNames.TryGetValue(usage, out name) ? name : "Key 0x" + usage.ToString("X2", CultureInfo.InvariantCulture);
        }

        public static string MouseName(int id)
        {
            string name;
            return MouseNames.TryGetValue(id, out name) ? name : "Mouse button 0x" + id.ToString("X2", CultureInfo.InvariantCulture);
        }

        public static string MediaName(int usage)
        {
            string name;
            return MediaNames.TryGetValue(usage, out name) ? name : "Media 0x" + usage.ToString("X4", CultureInfo.InvariantCulture);
        }

        /// <summary>WPF Key to USB HID usage (page 0x07). Returns 0 when the key has no HID equivalent.</summary>
        public static int KeyToHid(Key key)
        {
            int usage;
            return KeyMap.TryGetValue(key, out usage) ? usage : 0;
        }

        /// <summary>Resolves the real key behind Alt-combinations and IME/dead-key processing.</summary>
        public static Key EffectiveKey(KeyEventArgs args)
        {
            Key key = args.Key;
            if (key == Key.System)
                return args.SystemKey;
            if (key == Key.ImeProcessed)
                return args.ImeProcessedKey;
            if (key == Key.DeadCharProcessed)
                return args.DeadCharProcessedKey;
            return key;
        }

        public static bool IsModifierUsage(int usage) { return usage >= 0xE0 && usage <= 0xE7; }
        public static int ModifierBit(int usage) { return IsModifierUsage(usage) ? 1 << (usage - 0xE0) : 0; }

        /// <summary>Approximate presses per second for a turbo rate value (1 = fastest, 255 = slowest).</summary>
        public static int TurboPressesPerSecond(int rate)
        {
            int clamped = Math.Max(1, Math.Min(MaxTurboRate, rate));
            double scaled = 20.0 - (clamped - 1) * 19.0 / 254.0;
            return Math.Max(1, Math.Min(20, (int)Math.Round(scaled)));
        }

        // ------------------------------------------------------------- hex

        public static string ToHex(byte[] block)
        {
            if (block == null)
                return "";
            var text = new StringBuilder(block.Length * 2);
            foreach (byte value in block)
                text.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        public static string ToSpacedHex(byte[] block)
        {
            if (block == null)
                return "";
            return String.Join(" ", block.Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>Parses exactly seven bytes written as 14 hex digits (spaces, dashes and colons are ignored).</summary>
        public static bool TryParseBlock(string text, out byte[] block, out string error)
        {
            block = null;
            error = null;
            if (text == null)
                text = "";
            var digits = new StringBuilder();
            foreach (char character in text)
            {
                if (character == ' ' || character == '-' || character == ':' || character == '\t')
                    continue;
                if (!Uri.IsHexDigit(character))
                {
                    error = "Only hex digits (0-9, a-f) are allowed.";
                    return false;
                }
                digits.Append(character);
            }
            string compact = digits.ToString();
            if (compact.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                compact = compact.Substring(2);
            if (compact.Length != BlockLength * 2)
            {
                error = "Enter exactly 7 bytes (14 hex digits); " + (compact.Length / 2) + (compact.Length % 2 == 0 ? "" : ".5") + " entered.";
                return false;
            }
            var bytes = new byte[BlockLength];
            for (int i = 0; i < BlockLength; i++)
                bytes[i] = Byte.Parse(compact.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            block = bytes;
            return true;
        }

        public static bool IsValidRaw(string raw)
        {
            byte[] block;
            string error;
            return TryParseBlock(raw, out block, out error);
        }

        public static string NormalizeRaw(string raw)
        {
            byte[] block;
            string error;
            return TryParseBlock(raw, out block, out error) ? ToHex(block) : null;
        }

        public static bool RawEquals(string left, string right)
        {
            string a = NormalizeRaw(left);
            string b = NormalizeRaw(right);
            return a != null && b != null && a == b;
        }

        // --------------------------------------------------------- builders

        public static ButtonAction Disabled() { return Decode(new byte[BlockLength]); }

        /// <summary>Plain mouse function. Wheel tilt is stored as a class 0x0E block on this mouse family.</summary>
        public static ButtonAction Mouse(int id)
        {
            id &= 0xFF;
            if (id == 0x68 || id == 0x69)
                return Decode(Block(0x0E, 0x03, id, 0x00, DefaultTiltRate));
            return Decode(Block(0x01, 0x01, id));
        }

        /// <summary>Keyboard shortcut. Returns null when neither a key nor a modifier is present.</summary>
        public static ButtonAction Keyboard(int modifiers, int key)
        {
            FixModifierKey(ref modifiers, ref key);
            if (modifiers == 0 && key == 0)
                return null;
            return Decode(Block(0x02, 0x02, modifiers, key));
        }

        public static ButtonAction TurboKeyboard(int modifiers, int key, int rate)
        {
            FixModifierKey(ref modifiers, ref key);
            if (modifiers == 0 && key == 0)
                return null;
            rate = Math.Max(1, Math.Min(0xFFFF, rate));
            return Decode(Block(0x0D, 0x04, modifiers, key, rate >> 8, rate & 0xFF));
        }

        public static ButtonAction RepeatMouse(int id, int rate)
        {
            rate = Math.Max(1, Math.Min(0xFFFF, rate));
            return Decode(Block(0x0E, 0x03, id & 0xFF, rate >> 8, rate & 0xFF));
        }

        public static ButtonAction MediaKey(int usage)
        {
            usage &= 0xFFFF;
            return Decode(Block(0x0A, 0x02, usage >> 8, usage & 0xFF));
        }

        public static ButtonAction Dpi(int op) { return Decode(Block(0x06, 0x01, op & 0xFF)); }

        public static ButtonAction DpiClutch(int x, int y)
        {
            x = Math.Max(0, Math.Min(0xFFFF, x));
            y = Math.Max(0, Math.Min(0xFFFF, y));
            return Decode(Block(0x06, 0x05, 0x05, x >> 8, x & 0xFF, y >> 8, y & 0xFF));
        }

        public static ButtonAction ProfileOp(int op) { return Decode(Block(0x07, 0x01, op & 0xFF)); }
        public static ButtonAction ProfileSlot(int slot) { return Decode(Block(0x07, 0x02, 0x03, slot & 0xFF)); }
        public static ButtonAction DoubleClick() { return Decode(Block(0x0B, 0x01, 0x01)); }
        public static ButtonAction Hypershift(int code) { return Decode(Block(0x0C, 0x01, code & 0xFF)); }
        public static ButtonAction WheelCycle(int op) { return Decode(Block(0x12, 0x01, op & 0xFF)); }

        private static byte[] Block(params int[] values)
        {
            var block = new byte[BlockLength];
            for (int i = 0; i < values.Length && i < BlockLength; i++)
                block[i] = (byte)(values[i] & 0xFF);
            return block;
        }

        // A bare modifier usage in the key byte is written as its modifier bit with an empty key.
        private static void FixModifierKey(ref int modifiers, ref int key)
        {
            if (IsModifierUsage(key))
            {
                modifiers |= ModifierBit(key);
                key = 0;
            }
            modifiers &= 0xFF;
            key &= 0xFF;
        }

        /// <summary>Rebuilds a decoded action through its builder (Raw, Macro and native forms keep their bytes).</summary>
        public static ButtonAction Rebuild(ButtonAction action)
        {
            if (action == null || action.Native)
                return action;
            ButtonAction rebuilt = null;
            switch (action.Kind)
            {
                case ButtonKind.Disabled: rebuilt = Disabled(); break;
                case ButtonKind.Mouse: rebuilt = Mouse(action.MouseButton); break;
                case ButtonKind.Keyboard: rebuilt = Keyboard(action.Modifiers, action.Key); break;
                case ButtonKind.TurboKeyboard: rebuilt = TurboKeyboard(action.Modifiers, action.Key, action.Rate); break;
                case ButtonKind.RepeatMouse: rebuilt = RepeatMouse(action.MouseButton, action.Rate); break;
                case ButtonKind.Media: rebuilt = MediaKey(action.Usage); break;
                case ButtonKind.Dpi: rebuilt = Dpi(action.Op); break;
                case ButtonKind.DpiClutch: rebuilt = DpiClutch(action.DpiX, action.DpiY); break;
                case ButtonKind.Profile: rebuilt = ProfileOp(action.Op); break;
                case ButtonKind.ProfileSlot: rebuilt = ProfileSlot(action.Slot); break;
                case ButtonKind.DoubleClick: rebuilt = DoubleClick(); break;
                case ButtonKind.Hypershift: rebuilt = Hypershift(action.Op); break;
                case ButtonKind.WheelCycle: rebuilt = WheelCycle(action.Op); break;
            }
            return rebuilt ?? action;
        }

        // ---------------------------------------------------------- decoder

        public static ButtonAction Decode(string hex)
        {
            byte[] block;
            string error;
            if (!TryParseBlock(hex, out block, out error))
                return new ButtonAction { Kind = ButtonKind.Raw, Block = new byte[BlockLength], Label = "Unreadable block" };
            return Decode(block);
        }

        public static string Describe(string hex)
        {
            return Decode(hex).Label;
        }

        public static ButtonAction Decode(byte[] block)
        {
            if (block == null || block.Length != BlockLength)
                return new ButtonAction { Kind = ButtonKind.Raw, Block = new byte[BlockLength], Label = "Unreadable block" };
            var action = new ButtonAction { Kind = ButtonKind.Raw, Block = (byte[])block.Clone() };
            int function = block[0];
            int length = block[1];
            action.Label = "Raw " + ToSpacedHex(block);
            switch (function)
            {
                case 0x00:
                    if (AllZero(block, 1))
                    {
                        action.Kind = ButtonKind.Disabled;
                        action.Label = "Disabled";
                    }
                    else if (length == 1 && AllZero(block, 2))
                    {
                        action.Kind = ButtonKind.Disabled;
                        action.Native = true;
                        action.Label = "No action (host-managed)";
                    }
                    break;
                case 0x01:
                    if (length == 1 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.Mouse;
                        action.MouseButton = block[2];
                        action.Label = MouseName(block[2]);
                    }
                    break;
                case 0x02:
                    if ((length == 1 || length == 2) && AllZero(block, 4))
                    {
                        action.Kind = ButtonKind.Keyboard;
                        action.Native = length == 1;
                        action.Modifiers = block[2];
                        action.Key = block[3];
                        action.Label = KeyboardLabel(block[2], block[3]);
                    }
                    break;
                case 0x03:
                case 0x04:
                case 0x05:
                case 0x0F:
                    action.Kind = ButtonKind.Macro;
                    action.Label = "Macro (" + ToSpacedHex(block) + ")";
                    break;
                case 0x06:
                    if (length == 1 && block[2] == 0x05 && !AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.DpiClutch;
                        action.Native = true;
                        action.DpiX = (block[3] << 8) | block[4];
                        action.DpiY = (block[5] << 8) | block[6];
                        action.Label = ClutchLabel(action.DpiX, action.DpiY);
                    }
                    else if (length == 1 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.Dpi;
                        action.Op = block[2];
                        action.Label = DpiLabel(block[2]);
                    }
                    else if (length == 5 && block[2] == 0x05)
                    {
                        action.Kind = ButtonKind.DpiClutch;
                        action.DpiX = (block[3] << 8) | block[4];
                        action.DpiY = (block[5] << 8) | block[6];
                        action.Label = ClutchLabel(action.DpiX, action.DpiY);
                    }
                    break;
                case 0x07:
                    if (length == 1 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.Profile;
                        action.Op = block[2];
                        action.Label = block[2] == 0x04 ? "Cycle Onboard Profiles" : "Profile action 0x" + block[2].ToString("X2", CultureInfo.InvariantCulture);
                    }
                    else if (length == 2 && block[2] == 0x03 && AllZero(block, 4))
                    {
                        action.Kind = ButtonKind.ProfileSlot;
                        action.Slot = block[3];
                        action.Label = "Switch to Profile Slot " + block[3];
                    }
                    break;
                case 0x0A:
                    if (length == 2 && AllZero(block, 4))
                    {
                        action.Kind = ButtonKind.Media;
                        action.Usage = (block[2] << 8) | block[3];
                        action.Label = MediaName(action.Usage);
                    }
                    break;
                case 0x0B:
                    if (length == 1 && block[2] == 0x01 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.DoubleClick;
                        action.Label = "Double Click";
                    }
                    break;
                case 0x0C:
                    if (length == 1 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.Hypershift;
                        action.Op = block[2];
                        action.Label = block[2] == 0x01 ? "Hypershift" : block[2] == 0x39 ? "Hypershift (factory)" : "Hypershift 0x" + block[2].ToString("X2", CultureInfo.InvariantCulture);
                    }
                    break;
                case 0x0D:
                    if (length == 4 && AllZero(block, 6))
                    {
                        action.Kind = ButtonKind.TurboKeyboard;
                        action.Modifiers = block[2];
                        action.Key = block[3];
                        action.Rate = (block[4] << 8) | block[5];
                        action.Label = KeyboardLabel(block[2], block[3]) + "  (turbo " + action.Rate + ")";
                    }
                    break;
                case 0x0E:
                    DecodeRepeat(block, length, action);
                    break;
                case 0x12:
                    if (length == 1 && AllZero(block, 3))
                    {
                        action.Kind = ButtonKind.WheelCycle;
                        action.Op = block[2];
                        action.Label = block[2] == 0x01 ? "Wheel Mode Cycle" : "Wheel Mode action 0x" + block[2].ToString("X2", CultureInfo.InvariantCulture);
                    }
                    break;
            }
            return action;
        }

        private static void DecodeRepeat(byte[] block, int length, ButtonAction action)
        {
            bool tilt = block[2] == 0x68 || block[2] == 0x69;
            if (length == 1 && block[5] == 0 && block[6] == 0)
            {
                // Firmware-native tilt / repeat form: 0E 01 <button> 00 <rate>.
                int rate = (block[3] << 8) | block[4];
                action.Native = true;
                action.MouseButton = block[2];
                action.Rate = rate;
                if (tilt)
                {
                    action.Kind = ButtonKind.Mouse;
                    action.Label = MouseName(block[2]);
                }
                else
                {
                    action.Kind = ButtonKind.RepeatMouse;
                    action.Label = MouseName(block[2]) + "  (repeat " + rate + ")";
                }
            }
            else if (length == 3 && block[5] == 0 && block[6] == 0)
            {
                int rate = (block[3] << 8) | block[4];
                action.MouseButton = block[2];
                action.Rate = rate;
                if (tilt && rate == DefaultTiltRate)
                {
                    action.Kind = ButtonKind.Mouse;
                    action.Label = MouseName(block[2]);
                }
                else
                {
                    action.Kind = ButtonKind.RepeatMouse;
                    action.Label = MouseName(block[2]) + "  (repeat " + rate + ")";
                }
            }
        }

        private static bool AllZero(byte[] block, int from)
        {
            for (int i = from; i < block.Length; i++)
                if (block[i] != 0)
                    return false;
            return true;
        }

        private static string DpiLabel(int op)
        {
            switch (op)
            {
                case 0x01: return "DPI Stage Up";
                case 0x02: return "DPI Stage Down";
                case 0x06: return "DPI Cycle";
                default: return "DPI action 0x" + op.ToString("X2", CultureInfo.InvariantCulture);
            }
        }

        private static string ClutchLabel(int x, int y)
        {
            return x == y ? "DPI Clutch " + x : "DPI Clutch " + x + " x " + y;
        }

        public static string KeyboardLabel(int modifiers, int key)
        {
            var parts = new List<string>();
            for (int bit = 0; bit < 8; bit++)
                if ((modifiers & (1 << bit)) != 0)
                    parts.Add(ModifierNames[bit]);
            if (key != 0)
                parts.Add(KeyName(key));
            return parts.Count == 0 ? "No key" : String.Join("+", parts);
        }

        // ------------------------------------------------------------ JSON

        /// <summary>Indents compact JSON for exported profile files.</summary>
        public static string PrettyJson(string json)
        {
            var output = new StringBuilder();
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    output.Append(c);
                    if (c == '\\' && i + 1 < json.Length)
                        output.Append(json[++i]);
                    else if (c == '"')
                        inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"':
                        inString = true;
                        output.Append(c);
                        break;
                    case '{':
                    case '[':
                        output.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']'))
                        {
                            output.Append(json[++i]);
                            break;
                        }
                        depth++;
                        output.AppendLine().Append(' ', depth * 2);
                        break;
                    case '}':
                    case ']':
                        depth = Math.Max(0, depth - 1);
                        output.AppendLine().Append(' ', depth * 2).Append(c);
                        break;
                    case ',':
                        output.Append(c).AppendLine().Append(' ', depth * 2);
                        break;
                    case ':':
                        output.Append(": ");
                        break;
                    default:
                        if (!Char.IsWhiteSpace(c))
                            output.Append(c);
                        break;
                }
            }
            return output.ToString();
        }

        // -------------------------------------------------------- self-test

        private static void Expect(bool condition, string what)
        {
            if (!condition)
                throw new InvalidOperationException("ButtonCodec self-test failed: " + what);
        }

        private static void ExpectHex(ButtonAction action, string hex, string what)
        {
            Expect(action != null && action.Hex == hex, what + " expected " + hex + " but got " + (action == null ? "null" : action.Hex));
        }

        public static void VerifySelfTest()
        {
            // Encoders produce the documented 7-byte blocks.
            ExpectHex(Disabled(), "00000000000000", "disabled");
            ExpectHex(Mouse(0x01), "01010100000000", "left click");
            ExpectHex(Mouse(0x05), "01010500000000", "forward");
            ExpectHex(Mouse(0x68), "0e0368001400" + "00", "tilt left");
            ExpectHex(Keyboard(0x00, 0x4F), "0202004f000000", "right arrow");
            ExpectHex(Keyboard(0x01, 0x06), "02020106000000", "ctrl+c");
            ExpectHex(Keyboard(0x00, 0xE0), "02020100000000", "bare left ctrl is encoded as a modifier bit");
            Expect(Keyboard(0, 0) == null, "empty keyboard binding is rejected");
            ExpectHex(TurboKeyboard(0x02, 0x04, 0x8E), "0d040204008e00", "turbo keyboard");
            ExpectHex(RepeatMouse(0x01, 0x32), "0e0301003200" + "00", "repeat left click");
            ExpectHex(MediaKey(0xE9), "0a0200e9000000", "volume up");
            ExpectHex(MediaKey(0x183), "0a02018300" + "0000", "media player (two-byte usage)");
            ExpectHex(Dpi(0x06), "06010600000000", "dpi cycle");
            ExpectHex(DpiClutch(400, 400), "06050501900190", "dpi clutch");
            ExpectHex(ProfileOp(0x04), "07010400000000", "profile cycle");
            ExpectHex(ProfileSlot(3), "07020303000000", "profile slot");
            ExpectHex(DoubleClick(), "0b010100000000", "double click");
            ExpectHex(Hypershift(0x01), "0c010100000000", "hypershift");
            ExpectHex(Hypershift(0x39), "0c013900000000", "factory hypershift");
            ExpectHex(WheelCycle(0x01), "12010100000000", "wheel mode cycle");

            // Decoders recognise native and extended forms.
            ButtonAction native = Decode("0201001e000000");
            Expect(native.Kind == ButtonKind.Keyboard && native.Native && native.Key == 0x1E && native.Label == "1", "native keyboard key 1");
            ButtonAction arrow = Decode("0202004f000000");
            Expect(arrow.Kind == ButtonKind.Keyboard && !arrow.Native && arrow.Label == "Right Arrow", "keyboard arrow label");
            Expect(Decode("02020106000000").Label == "Ctrl+C", "ctrl+c label");
            Expect(Decode("02021005000000").Label == "Right Ctrl+B", "right ctrl label");
            Expect(Decode("0e0168001400000").Kind == ButtonKind.Raw, "short blocks are not decoded");
            ButtonAction tilt = Decode("0e016900140000");
            Expect(tilt.Kind == ButtonKind.Mouse && tilt.Native && tilt.Label == "Scroll Right", "native tilt decodes as scroll right");
            Expect(Decode("0e0368001400" + "00").Label == "Scroll Left", "turbo-form tilt decodes as scroll left");
            ButtonAction repeat = Decode("0e0301003200" + "00");
            Expect(repeat.Kind == ButtonKind.RepeatMouse && repeat.MouseButton == 1 && repeat.Rate == 0x32, "repeat left click decode");
            ButtonAction clutch = Decode("06010501900190");
            Expect(clutch.Kind == ButtonKind.DpiClutch && clutch.DpiX == 400 && clutch.DpiY == 400, "compact clutch form");
            Expect(Decode("0a0200cd000000").Label == "Play / Pause", "media label");
            Expect(Decode("0a0200b5000000").Label == "Next Track" && Decode("0a0200b6000000").Label == "Previous Track", "track labels");
            Expect(Decode("0a0200e2000000").Label == "Mute" && Decode("0a0200ea000000").Label == "Volume Down", "mute / volume down");
            Expect(Decode("0a0200b8000000").Label == "Eject" && Decode("0a02006f000000").Label == "Brightness Up", "eject / brightness");
            Expect(Decode("00010000000000").Kind == ButtonKind.Disabled, "host-managed no-action form");
            Expect(Decode("03010000000000").Kind == ButtonKind.Macro && Decode("04020f7b000000").Kind == ButtonKind.Macro, "macro classes");
            Expect(Decode("ff000000000000").Kind == ButtonKind.Raw, "unknown classes fall back to raw hex");
            Expect(Decode("070104").Kind == ButtonKind.Raw, "invalid hex is not decoded");

            // Round trip: decode -> rebuild -> identical bytes.
            string[] canonical =
            {
                "00000000000000", "01010100000000", "01010200000000", "01010300000000", "01010400000000", "01010900000000",
                "0202004f000000", "02020106000000", "02020204000000", "02020700000000", "0d040204008e00",
                "0e0301003200" + "00", "0e0368001400" + "00", "0a0200e9000000", "0a0201830000" + "00",
                "06010100000000", "06010600000000", "06050501900190", "07010400000000", "07020305000000",
                "0b010100000000", "0c010100000000", "0c013900000000", "12010100000000"
            };
            foreach (string hex in canonical)
            {
                ButtonAction decoded = Decode(hex);
                Expect(decoded.Kind != ButtonKind.Raw, hex + " decodes to a known action");
                ButtonAction rebuilt = Rebuild(decoded);
                Expect(rebuilt.Hex == hex, "round trip of " + hex + " produced " + rebuilt.Hex);
            }

            // Hex entry.
            byte[] parsed;
            string error;
            Expect(TryParseBlock("02 02 00 4f 00 00 00", out parsed, out error) && ToHex(parsed) == "0202004f000000", "spaced hex entry");
            Expect(!TryParseBlock("0202004f0000", out parsed, out error) && error != null, "short hex entry is rejected");
            Expect(!TryParseBlock("zz02004f000000", out parsed, out error), "non-hex entry is rejected");
            Expect(RawEquals("0202004F000000", "02 02 00 4f 00 00 00"), "raw comparison ignores case and spacing");

            // WPF Key -> USB HID usage page 0x07.
            Expect(KeyToHid(Key.A) == 0x04 && KeyToHid(Key.Z) == 0x1D, "letters");
            Expect(KeyToHid(Key.D1) == 0x1E && KeyToHid(Key.D9) == 0x26 && KeyToHid(Key.D0) == 0x27, "digit row");
            Expect(KeyToHid(Key.F1) == 0x3A && KeyToHid(Key.F12) == 0x45 && KeyToHid(Key.F13) == 0x68 && KeyToHid(Key.F24) == 0x73, "function keys");
            Expect(KeyToHid(Key.Right) == 0x4F && KeyToHid(Key.Left) == 0x50 && KeyToHid(Key.Down) == 0x51 && KeyToHid(Key.Up) == 0x52, "arrows");
            Expect(KeyToHid(Key.PrintScreen) == 0x46 && KeyToHid(Key.Insert) == 0x49 && KeyToHid(Key.Delete) == 0x4C, "print screen / insert / delete");
            Expect(KeyToHid(Key.Home) == 0x4A && KeyToHid(Key.End) == 0x4D && KeyToHid(Key.PageUp) == 0x4B && KeyToHid(Key.PageDown) == 0x4E, "navigation block");
            Expect(KeyToHid(Key.NumPad1) == 0x59 && KeyToHid(Key.NumPad9) == 0x61 && KeyToHid(Key.NumPad0) == 0x62, "numpad digits");
            Expect(KeyToHid(Key.Divide) == 0x54 && KeyToHid(Key.Multiply) == 0x55 && KeyToHid(Key.Subtract) == 0x56 && KeyToHid(Key.Add) == 0x57 && KeyToHid(Key.Decimal) == 0x63, "numpad operators");
            Expect(KeyToHid(Key.OemTilde) == 0x35 && KeyToHid(Key.OemMinus) == 0x2D && KeyToHid(Key.OemPlus) == 0x2E, "punctuation 1");
            Expect(KeyToHid(Key.OemOpenBrackets) == 0x2F && KeyToHid(Key.OemCloseBrackets) == 0x30 && KeyToHid(Key.OemPipe) == 0x31, "punctuation 2");
            Expect(KeyToHid(Key.OemSemicolon) == 0x33 && KeyToHid(Key.OemQuotes) == 0x34 && KeyToHid(Key.OemComma) == 0x36 && KeyToHid(Key.OemPeriod) == 0x37 && KeyToHid(Key.OemQuestion) == 0x38, "punctuation 3");
            Expect(KeyToHid(Key.Enter) == 0x28 && KeyToHid(Key.Escape) == 0x29 && KeyToHid(Key.Back) == 0x2A && KeyToHid(Key.Tab) == 0x2B && KeyToHid(Key.Space) == 0x2C, "editing keys");
            Expect(KeyToHid(Key.LeftCtrl) == 0xE0 && KeyToHid(Key.LeftShift) == 0xE1 && KeyToHid(Key.LeftAlt) == 0xE2 && KeyToHid(Key.LWin) == 0xE3, "left modifiers");
            Expect(KeyToHid(Key.RightCtrl) == 0xE4 && KeyToHid(Key.RightShift) == 0xE5 && KeyToHid(Key.RightAlt) == 0xE6 && KeyToHid(Key.RWin) == 0xE7, "right modifiers");
            Expect(KeyToHid(Key.None) == 0 && KeyToHid(Key.System) == 0, "unmapped keys return zero");
            Expect(KeyName(0x04) == "A" && KeyName(0x27) == "0" && KeyName(0x73) == "F24" && KeyName(0xE4) == "Right Ctrl", "usage names");

            // Every key offered in the editor combo round-trips through the codec and has a name.
            foreach (HidKey option in KeyOptions)
            {
                if (option.Usage == 0)
                    continue;
                ButtonAction action = Decode(Keyboard(0, option.Usage).Hex);
                Expect(action.Kind == ButtonKind.Keyboard && action.Key == option.Usage && action.Label == option.Name, "editor key " + option.Name);
            }
            Expect(TurboPressesPerSecond(1) == 20 && TurboPressesPerSecond(255) == 1, "turbo rate scale");
        }
    }
}
